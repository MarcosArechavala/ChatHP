using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using ChatHospital.Services;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class MensajesController : ControllerBase
{
    private readonly string _connectionString;
    private readonly AdService _ad;

    public MensajesController(IConfiguration configuration, AdService ad)
    {
        _connectionString = configuration.GetConnectionString("ConexionSQL")!;
        _ad = ad;
    }

    [HttpGet("historial")]
    public async Task<IActionResult> ObtenerHistorial()
    {
        var perfil = _ad.ObtenerPerfilUsuario(User.Identity!.Name!);
        var lista = new List<object>();

        using (SqlConnection conn = new SqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            using SqlCommand cmd = new SqlCommand();
            cmd.Connection = conn;

            // Armamos el filtro seguro para los servicios del usuario en AD
            var condicionesServicio = new List<string>();
            for (int i = 0; i < perfil.Servicios.Count; i++)
            {
                string param = $"@srv{i}";
                condicionesServicio.Add($"(UsuarioDestino IS NULL AND (ServicioOrigen = {param} OR ServicioDestino = {param}))");
                cmd.Parameters.AddWithValue(param, perfil.Servicios[i].Codigo);
            }

            string filtroServicios = condicionesServicio.Count > 0
                ? string.Join(" OR ", condicionesServicio) + " OR "
                : "";

            cmd.CommandText = $@"
                SELECT TOP 200 Id, ServicioOrigen, ServicioDestino, Usuario, UsuarioDestino, Texto, EsUrgente, Fecha, Confirmado, ConfirmadoPor, FechaConfirmacion
                FROM Mensajes
                WHERE {filtroServicios}
                   (UsuarioDestino = @MiUsuario)
                   OR (Usuario = @MiUsuario AND UsuarioDestino IS NOT NULL)
                ORDER BY Fecha ASC";

            cmd.Parameters.AddWithValue("@MiUsuario", perfil.Usuario);

            using (SqlDataReader reader = await cmd.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    lista.Add(new
                    {
                        Id = reader.GetInt64(0),
                        ServicioOrigen = reader.GetString(1),
                        ServicioDestino = reader.GetString(2),
                        Usuario = reader.GetString(3),
                        UsuarioDestino = reader.IsDBNull(4) ? null : reader.GetString(4),
                        Texto = reader.GetString(5),
                        EsUrgente = reader.GetBoolean(6),
                        Fecha = reader.GetDateTime(7),
                        Confirmado = reader.GetBoolean(8),
                        ConfirmadoPor = reader.IsDBNull(9) ? null : reader.GetString(9),
                        FechaConfirmacion = reader.IsDBNull(10) ? (DateTime?)null : reader.GetDateTime(10)
                    });
                }
            }
        }

        return Ok(lista);
    }
}