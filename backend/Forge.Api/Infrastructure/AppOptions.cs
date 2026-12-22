namespace Forge.Api.Infrastructure;

public sealed class PaymentOptions
{
    public string Provider { get; init; } = "Asaas";
    public string AsaasApiKey { get; init; } = string.Empty;
    public string AsaasBaseUrl { get; init; } = "https://api-sandbox.asaas.com/v3";
    public string AsaasWebhookToken { get; init; } = string.Empty;
    public int CheckoutExpiryMinutes { get; init; } = 1440;
}

public sealed class WhatsAppOptions
{
    public string PhoneNumberId { get; init; } = string.Empty;
    public string AccessToken { get; init; } = string.Empty;
    public string AppSecret { get; init; } = string.Empty;
    public string WebhookVerifyToken { get; init; } = string.Empty;
    public string ApiVersion { get; init; } = "v27.0";
    public string DefaultTemplateName { get; init; } = "mensalidade_vencida";
    public string DefaultTemplateLanguage { get; init; } = "pt_BR";
    public int SendDelayMs { get; init; } = 300;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(PhoneNumberId) &&
        !string.IsNullOrWhiteSpace(AccessToken) &&
        !string.IsNullOrWhiteSpace(AppSecret) &&
        !string.IsNullOrWhiteSpace(WebhookVerifyToken);
}

public enum CookieSecureMode
{
    SameAsRequest,
    Always,
    None,
}

public sealed class AppOptions
{
    public string PublicAppUrl { get; init; } = "http://localhost:8080";
    public string TimeZone { get; init; } = "America/Sao_Paulo";
    public string AdminEmail { get; init; } = "admin@forge.local";
    public string AdminInitialPassword { get; init; } = string.Empty;
    public bool AdminForcePasswordChange { get; init; } = true;
    public bool SeedDemoData { get; init; }
    public int AutomationIntervalSeconds { get; init; } = 60;
    public int PaymentReconcileMinutes { get; init; } = 5;
    public CookieSecureMode CookieSecure { get; init; } = CookieSecureMode.SameAsRequest;

    /// <summary>
    /// Parses COOKIE_SECURE: "always" forces Secure cookies (HTTPS production behind a proxy),
    /// "none" disables it, anything else keeps the request scheme ("same-as-request").
    /// </summary>
    public static CookieSecureMode ParseCookieSecure(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "always" or "true" => CookieSecureMode.Always,
        "none" or "never" or "false" => CookieSecureMode.None,
        _ => CookieSecureMode.SameAsRequest,
    };
}
