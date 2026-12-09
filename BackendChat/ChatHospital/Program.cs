using Microsoft.AspNetCore.Authentication.Negotiate;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddSignalR(); // 1. Agregamos SignalR
builder.Services.AddScoped<ChatHospital.Services.AdService>();

builder.Services.AddAuthentication(NegotiateDefaults.AuthenticationScheme)
    .AddNegotiate();
builder.Services.AddAuthorization();

// 2. Configuramos CORS para que Angular pueda conectarse
builder.Services.AddCors(options =>
{
    options.AddPolicy("CorsChat", policy =>
    {
        policy.WithOrigins("http://localhost:4200") // URL de tu Angular local
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials(); // OBLIGATORIO para SignalR
    });
});

var app = builder.Build();

// 1. Servir los archivos de Angular (wwwroot/index.html)
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseCors("CorsChat");

// 2. Autenticación y Autorización
app.UseAuthentication();
app.UseAuthorization();

// 3. API y SignalR
app.MapControllers();
app.MapHub<ChatHub>("/chathub");

// 4. Si recargan una ruta de Angular, devuelve index.html
app.MapFallbackToFile("index.html");

app.Run();
