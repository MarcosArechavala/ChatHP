using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Authorization;

[Authorize] // <-- Exigimos que tenga un usuario de Windows logueado
public class ChatHub : Hub
{
    private readonly string _connectionString;

    public ChatHub(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("ConexionSQL")!;
    }

    public async Task UnirseAServicio(string codigoServicio)
    {
        // 1. Obtenemos el nombre real de Windows (ej: "HOSPITAL\jperez")
        string miUsuarioWindows = Context.User?.Identity?.Name ?? "Desconocido";

        // 2. Lo unimos al grupo del servicio (ej. "GUARDIA")
        await Groups.AddToGroupAsync(Context.ConnectionId, codigoServicio);

        // 3. Lo unimos a un grupo PRIVADO con su propio nombre (para recibir DMs)
        await Groups.AddToGroupAsync(Context.ConnectionId, miUsuarioWindows);
    }

    // Actualizamos el método para recibir el UsuarioDestino
    public async Task EnviarMensaje(string servicioOrigen, string servicioDestino, string? usuarioDestino, string texto, bool esUrgente)
    {
        string miUsuarioWindows = Context.User?.Identity?.Name ?? "Desconocido";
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
                cmd.Parameters.AddWithValue("@Origen", servicioOrigen);
                cmd.Parameters.AddWithValue("@Destino", servicioDestino);
                cmd.Parameters.AddWithValue("@Usuario", miUsuarioWindows); // Lo pone el servidor, no Angular (súper seguro)
                cmd.Parameters.AddWithValue("@UsuarioDest", (object?)usuarioDestino ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@Texto", texto);
                cmd.Parameters.AddWithValue("@EsUrgente", esUrgente);
                cmd.Parameters.AddWithValue("@Fecha", fechaActual);

                nuevoId = (long)(await cmd.ExecuteScalarAsync())!;
            }
        }

        var mensajeDto = new
        {
            Id = nuevoId,
            ServicioOrigen = servicioOrigen,
            ServicioDestino = servicioDestino,
            Usuario = miUsuarioWindows,
            UsuarioDestino = usuarioDestino,
            Texto = texto,
            EsUrgente = esUrgente,
            Fecha = fechaActual
        };

        // Si usuarioDestino tiene valor, el mensaje es privado
        if (!string.IsNullOrEmpty(usuarioDestino))
        {
            // Se lo enviamos SOLO al destinatario privado y al remitente
            await Clients.Groups(usuarioDestino, miUsuarioWindows).SendAsync("RecibirMensaje", mensajeDto);
        }
        else
        {
            // Mensaje para todo el servicio
            await Clients.Groups(servicioDestino, servicioOrigen).SendAsync("RecibirMensaje", mensajeDto);
        }
    }
}