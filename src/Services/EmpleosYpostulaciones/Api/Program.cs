using PortalEmpleo.Shared.Authentication;
using PortalEmpleo.Shared.Disponibilidad;
using PortalEmpleo.Shared.Notificaciones;
using PortalEmpleo.Shared.TiempoReal;
using System.Text.Json.Serialization;
using Application.Empleos;
using Application.Postulaciones;
using EmpleosYpostulaciones.Infrastructure.Clients;
using EmpleosYpostulaciones.Infrastructure.Services;
using EmpleosYpostulaciones.Api.Services;
using EmpleosYpostulaciones.Infrastructure;
using EmpleosYpostulaciones.Api.Endpoints;
using EmpleosYpostulaciones.Api.Exceptions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AgregarDisponibilidad<EmpleosYpostulaciones.Infrastructure.AppDbContext>();
builder.Services.AgregarTiempoReal();

builder.Services.AddOpenApi();
builder.Services.AddExceptionHandler<PostulacionesExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddScoped<EmpleoService>();
builder.Services.AddScoped<PostulacionService>();
builder.Services.AddScoped<NotificacionesPostulaciones>();
builder.Services.AddScoped<IClienteNotificacionesEventos, NotificacionesEventosHttpClient>();
builder.Services.AddHttpClient("NotificacionesEntrega", client =>
{
    client.BaseAddress = new Uri((builder.Configuration["Services:Usuarios:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Services:Usuarios:BaseUrl")).TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(3);
});
builder.Services.AddScoped<SeguimientoPostulacionesService>();
builder.Services.AddScoped<PendientesService>();
builder.Services.AddScoped<PreparacionesService>();
builder.Services.AddScoped<RevisionPreparacionesService>();
builder.Services.AddScoped<OrdenamientoPendientesService>();
builder.Services.AddSingleton<DiagnosticoAgentePostulaciones>();
builder.Services.AddScoped<ProcesamientoAutonomoService>();
builder.Services.AddScoped<SolicitudUsuarioIAService>();
builder.Services.AddScoped<AprobacionCvIAService>();
builder.Services.AddScoped<RevisionIAService>();
builder.Services.AddScoped<RevisionCvIAService>();
builder.Services.AddScoped<ConsultasAutonomasHttpClient>();
builder.Services.AddScoped<IConsultasProcesamientoInterno>(s => s.GetRequiredService<ConsultasAutonomasHttpClient>());
builder.Services.AddScoped<IDatosExternosOrdenamientoInterno>(s => s.GetRequiredService<ConsultasAutonomasHttpClient>());
builder.Services.AddHttpClient<IPreparadorPostulacionesIA, PreparadorIAChatbot>(client =>
{
    var url = builder.Configuration["Services:Chatbot:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Services:Chatbot:BaseUrl");
    client.BaseAddress = new Uri(url.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(120);
});
builder.Services.AddHostedService<ProgramadorPostulaciones>();
builder.Services.AddScoped<IDatosExternosOrdenamiento, DatosOrdenamientoHttpClient>();
builder.Services.AddHttpClient("UsuariosOrdenPendientes", client =>
{
    client.BaseAddress = new Uri((builder.Configuration["Services:Usuarios:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Services:Usuarios:BaseUrl")).TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHttpClient("RecomendacionesOrdenPendientes", client =>
{
    client.BaseAddress = new Uri((builder.Configuration["Services:Recomendaciones:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Services:Recomendaciones:BaseUrl")).TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHttpClient<IConsultaCvParaCompararIA, ConsultaCvComparacionIAClient>(client =>
{
    client.BaseAddress = new Uri((builder.Configuration["Services:Usuarios:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Services:Usuarios:BaseUrl")).TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddHttpClient<IAplicacionCvAprobado, AplicacionCvAprobadoClient>(client =>
{
    client.BaseAddress = new Uri((builder.Configuration["Services:Usuarios:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Services:Usuarios:BaseUrl")).TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddHttpClient<ICopiaHistoricaCv, CopiaHistoricaCvClient>(client =>
{
    client.BaseAddress = new Uri((builder.Configuration["Services:Usuarios:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Services:Usuarios:BaseUrl")).TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(40);
});
builder.Services.AddHttpClient<ICvValidationClient, CvValidationHttpClient>(client =>
{
    var baseUrl = builder.Configuration["Services:Usuarios:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Services:Usuarios:BaseUrl");
    client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(10);
});

builder.Services.AddHttpClient<IPerfilLaboralValidationClient, PerfilLaboralValidationHttpClient>(client =>
{
    var baseUrl = builder.Configuration["Services:Usuarios:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Services:Usuarios:BaseUrl");
    client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(
        new JsonStringEnumConverter());
});

// Configuración JWT
var issuer = builder.Configuration["Jwt:Issuer"]
    ?? throw new InvalidOperationException("Falta Jwt:Issuer");

var audience = builder.Configuration["Jwt:Audience"]
    ?? throw new InvalidOperationException("Falta Jwt:Audience");

var secret = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("Falta Jwt:Key");

var keyBytes = Convert.FromBase64String(secret);

if (keyBytes.Length < 32)
    throw new InvalidOperationException("Clave JWT demasiado corta.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;

        options.TokenValidationParameters =
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = issuer,

                ValidateAudience = true,
                ValidAudience = audience,

                ValidateIssuerSigningKey = true,
                IssuerSigningKey =
                    new SymmetricSecurityKey(keyBytes),

                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero,

                NameClaimType = "sub",
                RoleClaimType = "role"
            };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context => { context.Token = AuthenticatedToken.Read(context.Request); return Task.CompletedTask; }
        };
    });

builder.Services.AddAuthorization();

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        policy.WithOrigins(builder.Configuration["Frontend:Origin"] ?? "http://localhost:5173")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();//para cookie
    });
});

builder.Services.AddSingleton<BandejaEventos>();
builder.Services.AddHostedService<EntregaEventosWorker>(sp => new EntregaEventosWorker(
    sp.GetRequiredService<BandejaEventos>(), sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<ILogger<EntregaEventosWorker>>(), "EmpleosYpostulaciones"));
var app = builder.Build();
var canal = app.Services.GetRequiredService<CanalActualizaciones>();
app.Services.GetRequiredService<DiagnosticoAgentePostulaciones>().Cambio += usuario => canal.Publicar(usuario, "CicloActualizado");

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseCors("Frontend");

app.UseCookieCsrfProtection(builder.Configuration);
app.UseAuthentication();
app.UseAuthorization();

app.MapEmpleosEndpoints();
app.MapConsultaOfertaIAEndpoints();
app.MapPostulacionesEndpoints();
app.MapPendientesYPreparacionesEndpoints();
app.MapConfiguracionInternaEndpoints();

app.MapearDisponibilidad();
app.MapHub<ActualizacionesHub>("/hubs/postulaciones", opciones => opciones.CloseOnAuthenticationExpiration = true).RequireAuthorization();
app.Run();
