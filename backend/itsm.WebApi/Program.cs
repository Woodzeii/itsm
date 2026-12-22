using System.Text;
using Scalar.AspNetCore;
using itsm.Application.Common.Interfaces;
using itsm.Infrastructure;
using itsm.Infrastructure.Persistence;
using itsm.WebApi.Middlewares;
using itsm.WebApi.HostedServices;
using itsm.WebApi.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Serilog;

DotEnvLoader.LoadIfPresent();
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    Log.Information("Запуск ITSM API");

    var builder = WebApplication.CreateBuilder(args);

    if (!builder.Environment.IsEnvironment("Testing"))
    {
        builder.Host.UseSerilog((context, services, configuration) => configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext());
    }

    builder.Services.AddOpenApi();
    builder.Services.AddControllers(options =>
    {
        options.Filters.Add<itsm.WebApi.DeskAccessFilter>();
        options.Filters.Add<itsm.WebApi.DeskAuditFilter>();
    });
    builder.Services.AddOptions<DeploymentOptions>()
        .Bind(builder.Configuration)
        .Validate(options =>
            string.Equals(options.DeploymentMode, DeploymentOptions.SaaS, StringComparison.OrdinalIgnoreCase)
            || string.Equals(options.DeploymentMode, DeploymentOptions.OnPremise, StringComparison.OrdinalIgnoreCase),
            "DeploymentMode must be SaaS or OnPremise.")
        .ValidateOnStart();

    var allowedOrigins = builder.Configuration["Cors:AllowedOrigins"]
    ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    ?? ["http://localhost:4200"];

    builder.Services.AddCors(options =>
    {
        options.AddPolicy("DevCors", policy =>
            policy.WithOrigins(allowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod());
    });


    builder.Services.AddInfrastructure(builder.Configuration);
    if (!builder.Environment.IsEnvironment("Testing"))
    {
        builder.Services.AddHostedService<UserQuotaEnforcementWorker>();
        builder.Services.AddHostedService<SlaEscalationWorker>();
    }

    var jwtSection = builder.Configuration.GetSection("Jwt");
    var jwtKey = jwtSection["Key"]
        ?? throw new InvalidOperationException("Jwt:Key не настроен. Проверьте .env (Jwt__Key).");

    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = jwtSection["Issuer"],
                ValidAudience = jwtSection["Audience"],
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                ClockSkew = TimeSpan.Zero
            };
        });

    builder.Services.AddAuthorization();

    var app = builder.Build();
    app.UseCors("DevCors");

    // ===== Автомиграции: применяем все pending-миграции при старте =====
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<ItsmDbContext>();
        db.Database.Migrate();
        Log.Information("Автомиграции: применены все pending-миграции");

        var seeder = scope.ServiceProvider.GetRequiredService<IDatabaseSeeder>();
        seeder.SeedKnowledgeBaseAsync().GetAwaiter().GetResult();
        Log.Information("База знаний: встроенные системные статьи проверены");

        SystemDictionarySeeder.SeedAllTenantsAsync(db).GetAwaiter().GetResult();
        Log.Information("Системные справочники проверены для всех тенантов");
    }

    // ===== Инициализация пользователей ПОСЛЕ миграций =====
    if (!app.Environment.IsEnvironment("Testing"))
    {
        using var scope = app.Services.CreateScope();
        var seeder = scope.ServiceProvider.GetRequiredService<IDatabaseSeeder>();

        if (app.Environment.IsDevelopment())
        {
            seeder.SeedAsync().GetAwaiter().GetResult();
        }
        else
        {
            var initSection = builder.Configuration.GetSection("InitialAdmin");
            seeder.SeedProductionAsync(
                initSection["TenantAdminUsername"],
                initSection["TenantAdminEmail"],
                initSection["TenantAdminPassword"],
                initSection["TenantOwnerUsername"],
                initSection["TenantOwnerEmail"],
                initSection["TenantOwnerPassword"]
            ).GetAwaiter().GetResult();
        }
    }

    var deployment = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<DeploymentOptions>>().Value;
    if (deployment.IsOnPremise && !app.Environment.IsEnvironment("Testing"))
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ItsmDbContext>();
        var tenantCount = db.Tenants.IgnoreQueryFilters().Count();
        if (tenantCount != 1)
            throw new InvalidOperationException(
                $"OnPremise mode requires exactly one tenant, but {tenantCount} were found.");
    }


    

    // Инициализация тестовых пользователей в Development
    if (app.Environment.IsDevelopment())
    {
        using var scope = app.Services.CreateScope();
        var seeder = scope.ServiceProvider.GetRequiredService<IDatabaseSeeder>();
        seeder.SeedAsync().GetAwaiter().GetResult();
    }

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        app.MapScalarApiReference();
    }

    app.UseHttpsRedirection();
    app.UseAuthentication();
    app.UseMiddleware<ForcedPasswordChangeMiddleware>();
    app.UseMiddleware<TenantManagementModeMiddleware>();
    
    // Middleware для установки текущего TenantId из JWT или заголовка
    app.UseTenantIdMiddleware();
    
    app.UseAuthorization();
    app.MapControllers();

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Приложение упало с фатальной ошибкой");
}
finally
{
    Log.CloseAndFlush();
}

public partial class Program { }