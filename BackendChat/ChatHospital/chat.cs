using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using ChatHospital.Services;

[Authorize]
public class ChatHub : Hub
{
    private readonly string _connectionString;
    private readonly AdService _ad;

    public ChatHub(IConfiguration configuration, AdService ad)
    {
        _connectionString = configuration.GetConnectionString("ConexionSQL")!;
        _ad = ad;
    }

    // Apenas se conecta la PC, lo metemos automáticamente en SUS grupos de AD y su canal personal
    public override async Task OnConnectedAsync()
    {
        var perfil = _ad.ObtenerPerfilUsuario(Context.User!.Identity!.Name!);

        await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{perfil.Usuario}");

        foreach (var srv in perfil.Servicios)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"srv:{srv.Codigo}");
        }

        await base.OnConnectedAsync();
    }

    public async Task EnviarMensaje(string servicioOrigen, string servicioDestino, string? usuarioDestino, string texto, bool esUrgente)
    {
        var perfil = _ad.ObtenerPerfilUsuario(Context.User!.Identity!.Name!);

        // Seguridad: verificamos que el usuario realmente pertenezca al servicio desde el que dice enviar
        string origenReal = perfil.Servicios.Any(s => s.Codigo == servicioOrigen)
            ? servicioOrigen
            : (perfil.Servicios.FirstOrDefault()?.Codigo ?? "GENERAL");

        string? destPrivado = string.IsNullOrWhiteSpace(usuarioDestino) ? null : usuarioDestino.ToLower();
        var fechaActual = DateTime.Now;
        long nuevoId = 0;

        using (SqlConnection conn = new SqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            string sql = @"
                INSERT INTO Mensajes (ServicioOrigen, ServicioDestino, Usuario, UsuarioDestino, Texto, EsUrgente, Fecha)
                OUTPUT INSERTED.Id
                VALUES (@Origen, @Destino, @Usuario, @UsuarioDest, @Texto, @EsUrgente, @Fecha)";

            using (SqlCommand cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@Origen", origenReal);
                cmd.Parameters.AddWithValue("@Destino", servicioDestino);
                cmd.Parameters.AddWithValue("@Usuario", perfil.Usuario);
                cmd.Parameters.AddWithValue("@UsuarioDest", (object?)destPrivado ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@Texto", texto);
                cmd.Parameters.AddWithValue("@EsUrgente", esUrgente);
                cmd.Parameters.AddWithValue("@Fecha", fechaActual);

                nuevoId = (long)(await cmd.ExecuteScalarAsync())!;
            }
        }

        var mensajeDto = new
        {
            Id = nuevoId,
            ServicioOrigen = origenReal,
            ServicioDestino = servicioDestino,
            Usuario = perfil.Usuario,
            NombreUsuario = perfil.NombreCompleto,
            UsuarioDestino = destPrivado,
            Texto = texto,
            EsUrgente = esUrgente,
            Fecha = fechaActual,
            Confirmado = false
        };

        if (destPrivado != null)
        {
            // Mensaje individual: solo al destinatario y al remitente
            await Clients.Groups($"user:{destPrivado}", $"user:{perfil.Usuario}").SendAsync("RecibirMensaje", mensajeDto);
        }
        else if (origenReal == servicioDestino)
        {
            // Chat interno dentro del mismo servicio
            await Clients.Group($"srv:{servicioDestino}").SendAsync("RecibirMensaje", mensajeDto);
        }
        else
        {
            // Chat de un servicio hacia otro servicio
            await Clients.Groups($"srv:{servicioDestino}", $"srv:{origenReal}").SendAsync("RecibirMensaje", mensajeDto);
        }
    }

    public async Task ConfirmarMensajeUrgente(long idMensaje)
    {
        var perfil = _ad.ObtenerPerfilUsuario(Context.User!.Identity!.Name!);
        var fechaConfirmacion = DateTime.Now;

        string origen = "", destino = "", remitente = "";
        string? usuarioDest = null;

        using (SqlConnection conn = new SqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            string sql = @"
                UPDATE Mensajes 
                SET Confirmado = 1, ConfirmadoPor = @Usuario, FechaConfirmacion = @Fecha
                OUTPUT INSERTED.ServicioOrigen, INSERTED.ServicioDestino, INSERTED.Usuario, INSERTED.UsuarioDestino
                WHERE Id = @Id";

            using (SqlCommand cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@Usuario", perfil.NombreCompleto);
                cmd.Parameters.AddWithValue("@Fecha", fechaConfirmacion);
                cmd.Parameters.AddWithValue("@Id", idMensaje);

                using var reader = await cmd.ExecuteReaderAsync();
                if (await reader.ReadAsync())
                {
                    origen = reader.GetString(0);
                    destino = reader.GetString(1);
                    remitente = reader.GetString(2);
                    usuarioDest = reader.IsDBNull(3) ? null : reader.GetString(3);
                }
            }
        }

        var confirmDto = new
        {
            Id = idMensaje,
            Confirmado = true,
            ConfirmadoPor = perfil.NombreCompleto,
            FechaConfirmacion = fechaConfirmacion
        };

        if (usuarioDest != null)
            await Clients.Groups($"user:{usuarioDest}", $"user:{remitente}").SendAsync("MensajeConfirmado", confirmDto);
        else if (origen == destino)
            await Clients.Group($"srv:{destino}").SendAsync("MensajeConfirmado", confirmDto);
        else
            await Clients.Groups($"srv:{origen}", $"srv:{destino}").SendAsync("MensajeConfirmado", confirmDto);
    }
}