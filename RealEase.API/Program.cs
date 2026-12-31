using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using System.Threading.RateLimiting;
using Npgsql;
using RealEase.API.Authentication;
using RealEase.API.Health;
using RealEase.API.Notifications;
using RealEase.API.Storage;
using Supabase;
using RealEase.Application.Contracts.Persistence;
using RealEase.Infrastructure.Core;
using RealEase.Infrastructure.Interfaces;
using RealEase.Infrastructure.Repositories;
using RealEase.Application.Services;
using RealEase.Persistence.Context;

var builder = WebApplication.CreateBuilder(args);

// ==========================================
// 1. CONFIGURACION DE BASE DE DATOS (EF CORE + SUPABASE DB)
// ==========================================
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Falta ConnectionStrings:DefaultConnection. Configura la variable de entorno " +
        "ConnectionStrings__DefaultConnection con la cadena PostgreSQL de Supabase.");
}

try
{
    _ = new NpgsqlConnectionStringBuilder(connectionString);
}
catch (ArgumentException exception)
{
    throw new InvalidOperationException(
        "ConnectionStrings:DefaultConnection no es una cadena de conexión PostgreSQL válida. " +
        "Usa el formato Host=...;Port=5432;Database=...;Username=...;Password=...;SSL Mode=Require.",
        exception);
}

connectionString = DatabaseConnection.Configure(connectionString, builder.Configuration.GetValue<int?>("Database:PortOverride"),
    builder.Configuration.GetValue<bool>("Database:DisableClientPooling"));

builder.Services.AddDbContext<RealEaseDbContext>(options =>
    options
        .UseNpgsql(connectionString)
        .UseSnakeCaseNamingConvention()); // Convierte Id->id, ContractId->contract_id, etc.

// ==========================================
// 2. CONFIGURACION DE CLIENTE SUPABASE (AUTH / STORAGE / REALTIME)
// ==========================================
var supabaseUrl = builder.Configuration["Supabase:Url"];
var supabaseKey = builder.Configuration["Supabase:Key"];
if (string.IsNullOrWhiteSpace(supabaseUrl) || string.IsNullOrWhiteSpace(supabaseKey))
{
    throw new InvalidOperationException(
        "Falta Supabase:Url o Supabase:Key. Configura Supabase__Url y Supabase__Key " +
        "con la URL del proyecto y una clave anon/publishable.");
}

builder.Services.AddHttpClient("SupabaseAuth", client =>
{
    client.BaseAddress = new Uri($"{supabaseUrl.TrimEnd('/')}/");
    client.DefaultRequestHeaders.Add("apikey", supabaseKey);
    client.Timeout = TimeSpan.FromSeconds(10);
});

builder.Services.AddHttpClient("SupabaseStorage", client =>
{
    client.BaseAddress = new Uri($"{supabaseUrl.TrimEnd('/')}/");
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddHttpClient("Resend", client =>
{
    client.BaseAddress = new Uri("https://api.resend.com/");
    client.Timeout = TimeSpan.FromSeconds(10);
});

builder.Services.AddScoped<Supabase.Client>(_ =>
    new Supabase.Client(supabaseUrl, supabaseKey, new SupabaseOptions
    {
        AutoRefreshToken = true
    }));

// ==========================================
// 3. CONFIGURACION DE CORS
// ==========================================
var myAllowSpecificOrigins = "AllowSpecificOrigins";
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["https://localhost:7146", "http://localhost:5259"];

builder.Services.AddCors(options =>
{
    options.AddPolicy(name: myAllowSpecificOrigins,
        policy =>
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyMethod()
                  .AllowAnyHeader();
        });
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("public-inquiries", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("auth-login", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

// ==========================================
// 4. INYECCION DE DEPENDENCIAS (SERVICES & REPOS)
// ==========================================

// Core / Patron Unit of Work y Caché de Autenticación
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ITokenValidationCache, TokenValidationCache>();
builder.Services.AddScoped<ISupabaseAdminAuthService, SupabaseAdminAuthService>();
builder.Services.AddScoped<ISupabaseStorageService, SupabaseStorageService>();
builder.Services.AddScoped<IEmailService, ResendEmailService>();
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// Repositorios de Infraestructura (registrados por interfaz)
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IPropertyRepository, PropertyRepository>();
builder.Services.AddScoped<IContractRepository, ContractRepository>();
builder.Services.AddScoped<IPaymentRepository, PaymentRepository>();
builder.Services.AddScoped<IVisitRepository, VisitRepository>();
builder.Services.AddScoped<IFavoriteRepository, FavoriteRepository>();

// Servicios de Aplicacion (Logica de Negocio)
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<PropertyService>();
builder.Services.AddScoped<AgentInquiryService>();
builder.Services.AddScoped<ContractService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<VisitService>();
builder.Services.AddScoped<FavoriteService>();

// ==========================================
// 5. CONTROLADORES Y DOCUMENTACION (SWAGGER)
// ==========================================
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    // Permite probar en Swagger los endpoints protegidos con el token de Supabase.
    var bearerScheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Pega el access token de Supabase (obtenido en POST /api/Auth/login).",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
    };
    options.AddSecurityDefinition("Bearer", bearerScheme);
    options.AddSecurityRequirement(new OpenApiSecurityRequirement { [bearerScheme] = Array.Empty<string>() });
});

// Respuestas de error uniformes (RFC 7807) y registro de excepciones no controladas.
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("postgresql", tags: ["ready"]);
builder.Services
    .AddAuthentication("SupabaseBearer")
    .AddScheme<AuthenticationSchemeOptions, SupabaseBearerHandler>("SupabaseBearer", _ => { });
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// ==========================================
// 6. PIPELINE DE PETICIONES HTTP (MIDDLEWARES)
// ==========================================
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseRouting();
app.UseCors(myAllowSpecificOrigins);

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous();
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).AllowAnonymous();

app.Run();
