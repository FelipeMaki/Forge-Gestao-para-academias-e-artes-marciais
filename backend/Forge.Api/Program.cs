using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Features.Auth;
using Forge.Api.Features.Billing;
using Forge.Api.Features.Catalog;
using Forge.Api.Features.Classes;
using Forge.Api.Features.Dashboard;
using Forge.Api.Features.Settings;
using Forge.Api.Features.Students;
using Forge.Api.Features.Webhooks;
using Forge.Api.Infrastructure;
using Forge.Api.Integrations.Payments;
using Forge.Api.Integrations.WhatsApp;
using Forge.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var isTesting = builder.Environment.IsEnvironment("Testing");

// ---------------------------------------------------------------------------
// Database
// ---------------------------------------------------------------------------
if (isTesting)
{
    // Each host gets an isolated in-memory store so parallel test factories never share state.
    var testDatabaseName = $"forge-tests-{Guid.NewGuid():N}";
    builder.Services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(testDatabaseName));
}
else
{
    var connectionString = config.GetConnectionString("Default") ?? config["CONNECTION_STRING"];
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("ConnectionStrings__Default não configurada.");
    }

    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(5), null)));
}

// ---------------------------------------------------------------------------
// Options (bound from environment variables / appsettings)
// ---------------------------------------------------------------------------
// Options are resolved from the final IConfiguration (including test-host overrides)
// rather than captured from builder.Configuration before the host is fully configured.
builder.Services.AddSingleton(sp =>
{
    var c = sp.GetRequiredService<IConfiguration>();
    return new AppOptions
    {
        PublicAppUrl = (c["PUBLIC_APP_URL"] ?? "http://localhost:8080").TrimEnd('/'),
        TimeZone = c["APP_TIMEZONE"] ?? "America/Sao_Paulo",
        AdminEmail = c["ADMIN_EMAIL"] ?? "admin@forge.local",
        AdminInitialPassword = c["ADMIN_INITIAL_PASSWORD"] ?? string.Empty,
        AdminForcePasswordChange = GetBool(c, "ADMIN_FORCE_PASSWORD_CHANGE", true),
        SeedDemoData = GetBool(c, "SEED_DEMO_DATA", false),
        AutomationIntervalSeconds = GetInt(c, "AUTOMATION_INTERVAL_SECONDS", 60),
        PaymentReconcileMinutes = GetInt(c, "PAYMENT_RECONCILE_MINUTES", 5),
    };
});
builder.Services.AddSingleton(sp =>
{
    var c = sp.GetRequiredService<IConfiguration>();
    return new PaymentOptions
    {
        Provider = c["PAYMENT_PROVIDER"] ?? "Asaas",
        AsaasApiKey = c["ASAAS_API_KEY"] ?? string.Empty,
        AsaasBaseUrl = c["ASAAS_BASE_URL"] ?? "https://api-sandbox.asaas.com/v3",
        AsaasWebhookToken = c["ASAAS_WEBHOOK_TOKEN"] ?? string.Empty,
        CheckoutExpiryMinutes = GetInt(c, "PAYMENT_CHECKOUT_EXPIRY_MINUTES", 1440),
    };
});
builder.Services.AddSingleton(sp =>
{
    var c = sp.GetRequiredService<IConfiguration>();
    return new WhatsAppOptions
    {
        PhoneNumberId = c["WHATSAPP_PHONE_NUMBER_ID"] ?? string.Empty,
        AccessToken = c["WHATSAPP_ACCESS_TOKEN"] ?? string.Empty,
        AppSecret = c["WHATSAPP_APP_SECRET"] ?? string.Empty,
        WebhookVerifyToken = c["WHATSAPP_WEBHOOK_VERIFY_TOKEN"] ?? string.Empty,
        ApiVersion = c["WHATSAPP_API_VERSION"] ?? "v27.0",
        DefaultTemplateName = c["WHATSAPP_TEMPLATE_NAME"] ?? "mensalidade_vencida",
        DefaultTemplateLanguage = c["WHATSAPP_TEMPLATE_LANGUAGE"] ?? "pt_BR",
        SendDelayMs = GetInt(c, "WHATSAPP_SEND_DELAY_MS", 300),
    };
});
builder.Services.AddSingleton<IAppClock, AppClock>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<BillingService>();
builder.Services.AddScoped<WhatsAppService>();
builder.Services.AddHttpClient("asaas", client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddHttpClient("whatsapp", client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddSingleton<IPaymentGateway, AsaasPaymentGateway>();
builder.Services.AddSingleton<IWhatsAppGateway, MetaWhatsAppGateway>();
if (!isTesting)
{
    builder.Services.AddHostedService<BillingAutomationWorker>();
    var keysPath = config["DATA_PROTECTION_KEYS_PATH"];
    if (!string.IsNullOrWhiteSpace(keysPath))
    {
        Directory.CreateDirectory(keysPath);
        builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
            .SetApplicationName("Forge");
    }
}

// ---------------------------------------------------------------------------
// Identity, cookies and authorization
// ---------------------------------------------------------------------------
builder.Services.AddIdentity<AppUser, IdentityRole<Guid>>(options =>
    {
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequiredUniqueChars = 5;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Lockout.AllowedForNewUsers = true;
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedAccount = false;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "forge_auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    options.ValidationInterval = TimeSpan.FromSeconds(30);
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy => policy.RequireRole(DbSeeder.AdminRole));
    options.AddPolicy("AdminOrReception", policy => policy.RequireRole(DbSeeder.AdminRole, DbSeeder.ReceptionRole));
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        }));
});

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();

// ---------------------------------------------------------------------------
// Database migration and seed
// ---------------------------------------------------------------------------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (isTesting)
    {
        await db.Database.EnsureCreatedAsync();
    }
    else
    {
        await db.Database.MigrateAsync();
    }

    await DbSeeder.SeedAsync(scope.ServiceProvider, app.Configuration);
}

// ---------------------------------------------------------------------------
// Pipeline
// ---------------------------------------------------------------------------
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // Client disconnected; nothing to write.
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Erro não tratado em {Method} {Path}", context.Request.Method, context.Request.Path);
        if (!context.Response.HasStarted)
        {
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new { message = "Erro interno do servidor. Tente novamente em instantes." });
        }
    }
});

app.UseMiddleware<CsrfMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/health", async (AppDbContext db) =>
{
    try
    {
        await db.Database.CanConnectAsync();
        return Results.Ok(new { status = "ok", service = "forge-api", timestamp = DateTimeOffset.UtcNow });
    }
    catch
    {
        return Results.Json(new { status = "unhealthy" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).AllowAnonymous().WithTags("Infraestrutura");

app.MapAuthEndpoints();
app.MapCatalogEndpoints();
app.MapStudentEndpoints();
app.MapClassEndpoints();
app.MapBillingEndpoints();
app.MapDashboardEndpoints();
app.MapSettingsEndpoints();
app.MapWebhookEndpoints();

app.Run();

static int GetInt(IConfiguration configuration, string key, int fallback) =>
    int.TryParse(configuration[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

static bool GetBool(IConfiguration configuration, string key, bool fallback) =>
    bool.TryParse(configuration[key], out var value) ? value : fallback;

public partial class Program;
