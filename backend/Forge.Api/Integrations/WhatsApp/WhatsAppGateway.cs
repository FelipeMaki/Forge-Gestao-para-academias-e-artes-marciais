namespace Forge.Api.Integrations.WhatsApp;

public sealed record WhatsAppTemplateMessage(
    string ToPhone,
    string TemplateName,
    string LanguageCode,
    IReadOnlyList<string> BodyParameters,
    byte[]? HeaderImagePng = null);

public sealed record WhatsAppSendResult(string ProviderMessageId, string? RawJson);

public sealed record WhatsAppConnectionResult(
    bool Connected,
    string? DisplayPhoneNumber,
    string? VerifiedName,
    string? Error);

public interface IWhatsAppGateway
{
    bool IsConfigured { get; }
    Task<WhatsAppSendResult> SendTemplateAsync(WhatsAppTemplateMessage message, CancellationToken ct);
    Task<WhatsAppConnectionResult> TestConnectionAsync(CancellationToken ct);
}

public sealed class WhatsAppGatewayException(string message, Exception? inner = null) : Exception(message, inner);
