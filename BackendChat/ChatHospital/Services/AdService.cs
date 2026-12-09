using System.DirectoryServices.Protocols;
using System.Net.NetworkInformation;

namespace ChatHospital.Services;

public record ServicioDto(string Codigo, string Nombre);
public record UsuarioAdDto(string Usuario, string NombreCompleto);
public record PerfilUsuarioDto(string Usuario, string NombreCompleto, List<ServicioDto> Servicios);
public record UsuarioBusquedaDto(string Usuario, string NombreCompleto, string ServicioCodigo, string ServicioNombre);

public class AdService
{
    private readonly IConfiguration _config;

    private static readonly HashSet<string> GruposSistema = new(StringComparer.OrdinalIgnoreCase)
    {
        "Domain Users", "Usuarios del dominio", "Domain Computers", "Domain Controllers",
        "Domain Guests", "Domain Admins", "Enterprise Admins", "Schema Admins",
        "Group Policy Creator Owners", "Read-only Domain Controllers", "DnsAdmins", "DnsUpdateProxy"
    };

    public AdService(IConfiguration config)
    {
        _config = config;
    }

    private LdapConnection CrearConexion(out string baseDn)
    {
        string dominio = IPGlobalProperties.GetIPGlobalProperties().DomainName;
        if (string.IsNullOrEmpty(dominio)) dominio = Environment.UserDomainName;

        var ldap = new LdapConnection(dominio);
        ldap.AuthType = AuthType.Negotiate;
        ldap.SessionOptions.ProtocolVersion = 3;
        ldap.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
        ldap.Bind();

        var rootReq = new SearchRequest(null, "(objectClass=*)", SearchScope.Base, "defaultNamingContext");
        var rootRes = (SearchResponse)ldap.SendRequest(rootReq);
        baseDn = rootRes.Entries[0].Attributes["defaultNamingContext"][0].ToString()!;

        return ldap;
    }

    private static string EscaparLdap(string valor) => valor
        .Replace("\\", "\\5c").Replace("*", "\\2a")
        .Replace("(", "\\28").Replace(")", "\\29").Replace("\0", "\\00");

    // 1. Lista todos los grupos del AD que representan Servicios del Hospital
    public List<ServicioDto> ObtenerServiciosHospital()
    {
        var servicios = new List<ServicioDto>();
        using var ldap = CrearConexion(out string baseDn);

        string? rutaOu = _config["ActiveDirectory:RutaOUGrupos"];
        string? prefijo = _config["ActiveDirectory:PrefijoGrupos"];
        var explicitos = _config.GetSection("ActiveDirectory:GruposExplicitos").Get<List<string>>() ?? new();

        string raizBusqueda = !string.IsNullOrWhiteSpace(rutaOu) ? rutaOu : baseDn;
        string filtro = "(&(objectClass=group)(!(groupType:1.2.840.113556.1.4.803:=1)))";

        if (!string.IsNullOrWhiteSpace(prefijo))
            filtro = $"(&(objectClass=group)(cn={EscaparLdap(prefijo)}*))";

        var req = new SearchRequest(raizBusqueda, filtro, SearchScope.Subtree, "cn", "sAMAccountName");
        req.Controls.Add(new PageResultRequestControl(300));

        var res = (SearchResponse)ldap.SendRequest(req);
        foreach (SearchResultEntry entry in res.Entries)
        {
            string cn = entry.Attributes["cn"]?[0]?.ToString() ?? "";
            string sam = entry.Attributes["sAMAccountName"]?[0]?.ToString() ?? cn;

            if (string.IsNullOrEmpty(cn) || GruposSistema.Contains(cn)) continue;

            if (explicitos.Count > 0 && !explicitos.Contains(cn, StringComparer.OrdinalIgnoreCase)
                                     && !explicitos.Contains(sam, StringComparer.OrdinalIgnoreCase))
                continue;

            // Si tiene prefijo (ej: "SRV_Guardia"), mostramos el nombre limpio ("Guardia")
            string nombreLimpio = (!string.IsNullOrWhiteSpace(prefijo) && cn.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase))
                ? cn.Substring(prefijo.Length).Replace("_", " ").Trim()
                : cn;

            servicios.Add(new ServicioDto(sam, nombreLimpio));
        }

        return servicios.OrderBy(s => s.Nombre).ToList();
    }

    // 2. Obtiene los datos del usuario conectado y a qué servicios (grupos AD) pertenece
    public PerfilUsuarioDto ObtenerPerfilUsuario(string identityName)
    {
        string sam = identityName.Split('\\').Last().ToLower();
        using var ldap = CrearConexion(out string baseDn);

        var req = new SearchRequest(baseDn, $"(&(objectClass=user)(sAMAccountName={EscaparLdap(sam)}))",
            SearchScope.Subtree, "sAMAccountName", "displayName", "memberOf");
        var res = (SearchResponse)ldap.SendRequest(req);

        string nombreCompleto = sam;
        var gruposUsuario = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (res.Entries.Count > 0)
        {
            var entry = res.Entries[0];
            nombreCompleto = entry.Attributes["displayName"]?[0]?.ToString() ?? sam;

            if (entry.Attributes.Contains("memberOf"))
            {
                var attr = entry.Attributes["memberOf"];
                for (int i = 0; i < attr.Count; i++)
                {
                    // De "CN=Guardia,OU=Servicios,DC=..." extraemos "Guardia"
                    string dn = attr[i]?.ToString() ?? "";
                    string cn = dn.Split(',').FirstOrDefault()?.Replace("CN=", "", StringComparison.OrdinalIgnoreCase) ?? "";
                    if (!string.IsNullOrEmpty(cn)) gruposUsuario.Add(cn);
                }
            }
        }

        // Filtramos los grupos del usuario para quedarnos solo con los que son Servicios del hospital
        var todosServicios = ObtenerServiciosHospital();
        var misServicios = todosServicios
            .Where(s => gruposUsuario.Contains(s.Codigo) || gruposUsuario.Contains(s.Nombre))
            .ToList();

        return new PerfilUsuarioDto(sam, nombreCompleto, misServicios);
    }

    // 3. Lista los usuarios activos que están dentro de un grupo/servicio específico del AD
    public List<UsuarioAdDto> ObtenerUsuariosDeServicio(string codigoServicio)
    {
        var usuarios = new List<UsuarioAdDto>();
        using var ldap = CrearConexion(out string baseDn);

        // Buscamos primero el DistinguishedName exacto del grupo
        var grpReq = new SearchRequest(baseDn,
            $"(&(objectClass=group)(|(sAMAccountName={EscaparLdap(codigoServicio)})(cn={EscaparLdap(codigoServicio)})))",
            SearchScope.Subtree, "distinguishedName");
        var grpRes = (SearchResponse)ldap.SendRequest(grpReq);

        if (grpRes.Entries.Count == 0) return usuarios;
        string groupDn = grpRes.Entries[0].DistinguishedName;

        // Buscamos usuarios habilitados miembros de ese grupo
        string filtroUsuarios = $"(&(objectClass=user)(objectCategory=person)(!(userAccountControl:1.2.840.113556.1.4.803:=2))(memberOf={EscaparLdap(groupDn)}))";
        var usrReq = new SearchRequest(baseDn, filtroUsuarios, SearchScope.Subtree, "sAMAccountName", "displayName");
        usrReq.Controls.Add(new PageResultRequestControl(300));

        var usrRes = (SearchResponse)ldap.SendRequest(usrReq);
        foreach (SearchResultEntry entry in usrRes.Entries)
        {
            string sam = entry.Attributes["sAMAccountName"]?[0]?.ToString()?.ToLower() ?? "";
            string nombre = entry.Attributes["displayName"]?[0]?.ToString() ?? sam;
            if (!string.IsNullOrEmpty(sam))
                usuarios.Add(new UsuarioAdDto(sam, nombre));
        }

        return usuarios.OrderBy(u => u.NombreCompleto).ToList();
    }

// 4. Busca personas activas en AD que pertenezcan a los servicios habilitados del hospital
public List<UsuarioBusquedaDto> BuscarUsuarios(string texto)
{
    if (string.IsNullOrWhiteSpace(texto) || texto.Trim().Length < 2)
        return new List<UsuarioBusquedaDto>();

    // Mapa rápido de los servicios permitidos (GruposExplicitos)
    var servicios = ObtenerServiciosHospital();
    var mapaServicios = new Dictionary<string, ServicioDto>(StringComparer.OrdinalIgnoreCase);
    foreach (var s in servicios)
    {
        mapaServicios[s.Codigo] = s;
        mapaServicios[s.Nombre] = s;
    }

    var resultados = new List<UsuarioBusquedaDto>();
    using var ldap = CrearConexion(out string baseDn);

    string q = EscaparLdap(texto.Trim());
    string filtro = $"(&(objectClass=user)(objectCategory=person)(!(userAccountControl:1.2.840.113556.1.4.803:=2))(|(displayName=*{q}*)(sAMAccountName=*{q}*)(cn=*{q}*)))";

    var req = new SearchRequest(baseDn, filtro, SearchScope.Subtree, "sAMAccountName", "displayName", "memberOf");
    req.Controls.Add(new PageResultRequestControl(50));

    var res = (SearchResponse)ldap.SendRequest(req);
    foreach (SearchResultEntry entry in res.Entries)
    {
        string sam = entry.Attributes["sAMAccountName"]?[0]?.ToString()?.ToLower() ?? "";
        string nombre = entry.Attributes["displayName"]?[0]?.ToString() ?? sam;
        if (string.IsNullOrEmpty(sam)) continue;

        ServicioDto? servicioEncontrado = null;
        if (entry.Attributes.Contains("memberOf"))
        {
            var attr = entry.Attributes["memberOf"];
            for (int i = 0; i < attr.Count; i++)
            {
                string dn = attr[i]?.ToString() ?? "";
                string cn = dn.Split(',').FirstOrDefault()?.Replace("CN=", "", StringComparison.OrdinalIgnoreCase) ?? "";
                if (mapaServicios.TryGetValue(cn, out var srv))
                {
                    servicioEncontrado = srv;
                    break;
                }
            }
        }

        // Solo mostramos personas que pertenezcan a alguno de los servicios del chat
        if (servicioEncontrado != null)
        {
            resultados.Add(new UsuarioBusquedaDto(sam, nombre, servicioEncontrado.Codigo, servicioEncontrado.Nombre));
        }
    }

    return resultados.OrderBy(u => u.NombreCompleto).ToList();
}
    
}