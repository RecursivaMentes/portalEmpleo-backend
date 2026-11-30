using PortalEmpleo.Shared.Authentication;
using PortalEmpleo.Shared.Disponibilidad;
using PortalEmpleo.Shared.Notificaciones;
using Application.Chats;
using Application.Postulaciones;
using Application.Herramientas;
using Chatbot.Infrastructure.Clients;
using Application.Cvs;
using Chatbot.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AgregarDisponibilidad<Chatbot.Infrastructure.AppDbContext>();

// Los enums viajan como texto ("Asistente") y no como número, tanto al recibir como al responder.
builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Configuración nativa de .NET 10 para documentación de APIs
builder.Services.AddOpenApi();

// Solo para la importación de datos desde un CV: si el pedido no tiene la forma esperada (por ejemplo, una
// experiencia sin empresa), se responde { message } en español, como el resto de los errores del servicio,
// en vez del ProblemDetails en inglés del framework. El detalle técnico va en "errores".
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    var porDefecto = options.InvalidModelStateResponseFactory;
    options.InvalidModelStateResponseFactory = contexto =>
    {
        if (!contexto.HttpContext.Request.Path.StartsWithSegments("/api/analisis-cv"))
            return porDefecto(contexto);

        return new BadRequestObjectResult(new
        {
            message = "Los datos enviados no son válidos. Revisá que cada experiencia tenga empresa y puesto, " +
                      "cada formación su institución y cada habilidad e idioma su nombre.",
            errores = contexto.ModelState
                .Where(e => e.Value is { Errors.Count: > 0 })
                .ToDictionary(e => e.Key, e => e.Value!.Errors.Select(x => x.ErrorMessage).ToArray()),
        });
    };
});

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpClient("UsuariosIA", client =>
{
    client.BaseAddress = new Uri((builder.Configuration["Servicios:Usuarios:BaseUrl"]
        ?? "http://localhost:5078").TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddHttpClient("EmpleosIA", client =>
{
    var baseUrl = builder.Configuration["Servicios:Empleos:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Servicios:Empleos:BaseUrl");
    client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddHttpClient<IConsultaEmpleosChat, ConsultaEmpleosChatHttpClient>(client =>
{
    var url = builder.Configuration["Servicios:Empleos:BaseUrl"]
        ?? throw new InvalidOperationException("Falta Servicios:Empleos:BaseUrl");
    client.BaseAddress = new Uri(url.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddScoped<HerramientasEmpleos>();
// Las postulaciones se inician desde la accion autenticada de la oferta, no desde el chat.
builder.Services.AddScoped<IDatosPreparacionIA, DatosPreparacionIAHttpClient>();
builder.Services.AddScoped<PreparacionPostulacionesIAService>();
builder.Services.AddScoped<ChatService>();
builder.Services.AddScoped<GeneracionCvService>();
builder.Services.AddScoped<AnalisisCvService>();
builder.Services.AddScoped<AplicacionPropuestaService>();
builder.Services.AddSingleton<GeneracionesEnCurso>();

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

// El token lo emite el servicio Usuarios; acá solo se valida con el mismo Issuer, Audience y clave.
var issuer = builder.Configuration["Jwt:Issuer"]
    ?? throw new InvalidOperationException("Falta Jwt:Issuer");

var audience = builder.Configuration["Jwt:Audience"]
    ?? throw new InvalidOperationException("Falta Jwt:Audience");

var secret = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("Falta Jwt:Key");

var keyBytes = Convert.FromBase64String(secret);

if (keyBytes.Length < 32)
    throw new InvalidOperationException("Clave JWT demasiado corta");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = issuer,

            ValidateAudience = true,
            ValidAudience = audience,

            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(keyBytes),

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

builder.Services.AddSingleton<BandejaEventos>();
builder.Services.AddHostedService<EntregaEventosWorker>(sp => new EntregaEventosWorker(
    sp.GetRequiredService<BandejaEventos>(), sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<ILogger<EntregaEventosWorker>>(), "Chatbot"));
var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseCors("Frontend");

app.UseCookieCsrfProtection(builder.Configuration);
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapearDisponibilidad();
app.Run();
