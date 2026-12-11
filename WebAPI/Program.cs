using Application;
using Application.Interfaces;
using Application.Models;
using Domain.Interfaces;
using Domain.Interfaces.Repositories;
using Domain.Models;
using Infrastructure;
using Infrastructure.BackgroundServices;
using Infrastructure.DemoData;
using Infrastructure.Repositories;
using Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
    });
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

#region Dependency Injections
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IAccountRepository<Account>, AccountRepository<Account>>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.AddScoped<IRequesterService, RequesterService>();
builder.Services.AddScoped<IBloodRequestRepository, BloodRequestRepository>();
builder.Services.AddScoped<IRequestService, RequestService>();
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<IDonorRepository, DonorRepository>();
builder.Services.AddScoped<IAppointmentRepository, AppointmentRepository>();
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<IModeratorService, ModeratorService>();
builder.Services.AddScoped<IRequesterRepository, RequesterRepository>();
builder.Services.AddHostedService<BloodRequestExpirationWorker>();
builder.Services.AddSingleton<EmailQueue>();
builder.Services.AddSingleton<IEmailQueue>(serviceProvider => serviceProvider.GetRequiredService<EmailQueue>());
builder.Services.AddHostedService<EmailQueueWorker>();
if (builder.Configuration.GetValue<bool>("DemoData:Enabled"))
{
    builder.Services.AddHostedService<DemoDataSeeder>();
}
#endregion

builder.Services.AddDbContext<DonationsDbContext>(options =>
    options.UseNpgsql(builder.Configuration["ConnectionStrings:DbConnectionString"]));

builder.Services.AddSwaggerGen(setupAction =>
{
    setupAction.AddSecurityDefinition("DonationsAPI", new OpenApiSecurityScheme()
    {
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        Description = "Ac� pegar el token generado al loguearse."
    });

    setupAction.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "DonationsAPI" }
                }, new List<string>() }
    });
});


var jwtSecretKey = builder.Configuration["Authentication:SecretForKey"];
if (string.IsNullOrWhiteSpace(jwtSecretKey) || Encoding.ASCII.GetByteCount(jwtSecretKey) < 32)
{
    throw new InvalidOperationException(
        "Authentication:SecretForKey must be configured with at least 32 characters.");
}

builder.Services.AddAuthentication("Bearer")
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new()
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Authentication:Issuer"],
            ValidAudience = builder.Configuration["Authentication:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(jwtSecretKey))
        };

        // El token dura una hora: si en ese tiempo se borra la cuenta, deja de servir.
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var accountRepository = context.HttpContext.RequestServices
                    .GetRequiredService<IAccountRepository<Account>>();

                string? email = context.Principal?.FindFirstValue(ClaimTypes.Email);

                if (!int.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out int accountId)
                    || email == null
                    || !await accountRepository.IsActiveAsync(accountId, email))
                {
                    context.Fail("The account is not active.");
                }
            }
        };
    }
);

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("ModeratorPolicy", policy =>
        policy.RequireRole("Admin", "Moderator"));

    options.AddPolicy("AdminPolicy", policy =>
        policy.RequireRole("Admin"));
});

var allowedOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? string.Empty)
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(options =>
{
    options.AddPolicy(
        name: "AllowOrigin",
        builder =>
        {
            builder.WithOrigins(allowedOrigins)
                   .AllowAnyMethod()
                   .AllowAnyHeader();
        });
});

// App Service termina la conexión en su balanceador: la IP real del cliente llega en X-Forwarded-For.
// Con ForwardLimit = 1 (el valor por defecto) se toma solo la última IP, la que agrega Azure.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// La reserva es pública y manda un email a la dirección que se ingresa: se limita por IP.
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("public-booking", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(10),
                QueueLimit = 0
            }));

    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();

        await context.HttpContext.Response.WriteAsJsonAsync(
            ResponseDto<bool>.Fail("Too many booking attempts. Please try again in a few minutes."),
            cancellationToken);
    };
});

var app = builder.Build();

app.UseForwardedHeaders();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseCors("AllowOrigin");

app.UseRateLimiter();

app.UseAuthentication();

app.UseAuthorization();

app.MapControllers();

app.Run();
