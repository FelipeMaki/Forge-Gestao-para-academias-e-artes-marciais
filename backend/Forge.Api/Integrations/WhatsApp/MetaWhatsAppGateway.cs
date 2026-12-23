using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Forge.Api.Infrastructure;

namespace Forge.Api.Integrations.WhatsApp;

/// <summary>Official Meta WhatsApp Cloud API client.</summary>
public sealed class MetaWhatsAppGateway(
    IHttpClientFactory httpClientFactory,
    WhatsAppOptions options) : IWhatsAppGateway
{
    private const string GraphBaseUrl = "https://graph.facebook.com";

    public bool IsConfigured => options.IsConfigured && !string.IsNullOrWhiteSpace(options.ApiVersion);

    public async Task<WhatsAppSendResult> SendTemplateAsync(WhatsAppTemplateMessage message, CancellationToken ct)
    {
        EnsureConfigured();
        var client = CreateClient();
        var to = message.ToPhone.TrimStart('+');

        string? mediaId = null;
        if (message.HeaderImagePng is { Length: > 0 })
        {
            mediaId = await UploadMediaAsync(client, message.HeaderImagePng, ct);
        }

        var components = new List<object>();
        if (!string.IsNullOrWhiteSpace(mediaId))
        {
            components.Add(new
            {
                type = "header",
                parameters = new[]
                {
                    new
                    {
                        type = "image",
                        image = new { id = mediaId },
                    },
                },
            });
        }

        components.Add(new
        {
            type = "body",
            parameters = message.BodyParameters.Select(p => new { type = "text", text = p }).ToArray(),
        });

        var payload = new
        {
            messaging_product = "whatsapp",
            recipient_type = "individual",
            to,
            type = "template",
            template = new
            {
                name = message.TemplateName,
                language = new { code = message.LanguageCode },
                components,
            },
        };

        using var response = await client.PostAsJsonAsync(
            $"{GraphBaseUrl}/{options.ApiVersion}/{options.PhoneNumberId}/messages", payload, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new WhatsAppGatewayException(ExtractError(body, "A Meta recusou o envio da mensagem."));
        }

        using var document = JsonDocument.Parse(body);
        string? id = null;
        if (document.RootElement.TryGetProperty("messages", out var messages) &&
            messages.ValueKind == JsonValueKind.Array &&
            messages.GetArrayLength() > 0)
        {
            id = messages[0].TryGetProperty("id", out var idElement) ? idElement.GetString() : null;
        }

        if (string.IsNullOrWhiteSpace(id))
        {
            throw new WhatsAppGatewayException("A Meta não retornou o identificador da mensagem enviada.");
        }

        return new WhatsAppSendResult(id, Truncate(body, 20000));
    }

    public async Task<WhatsAppConnectionResult> TestConnectionAsync(CancellationToken ct)
    {
        if (!IsConfigured)
        {
            return new WhatsAppConnectionResult(false, null, null, "Credenciais do WhatsApp Cloud API não configuradas.");
        }

        try
        {
            var client = CreateClient();
            using var response = await client.GetAsync(
                $"{GraphBaseUrl}/{options.ApiVersion}/{options.PhoneNumberId}?fields=display_phone_number,verified_name", ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                return new WhatsAppConnectionResult(false, null, null, ExtractError(body, "Falha ao consultar o número na Meta."));
            }

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var display = root.TryGetProperty("display_phone_number", out var d) ? d.GetString() : null;
            var name = root.TryGetProperty("verified_name", out var n) ? n.GetString() : null;
            return new WhatsAppConnectionResult(true, display, name, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new WhatsAppConnectionResult(false, null, null, "Não foi possível conectar ao serviço da Meta.");
        }
    }

    private async Task<string> UploadMediaAsync(HttpClient client, byte[] pngBytes, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("whatsapp"), "messaging_product");
        using var file = new ByteArrayContent(pngBytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", $"pix-{Guid.NewGuid():N}.png");

        using var response = await client.PostAsync(
            $"{GraphBaseUrl}/{options.ApiVersion}/{options.PhoneNumberId}/media", form, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new WhatsAppGatewayException(ExtractError(body, "A Meta recusou o upload do QR Code Pix."));
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var id = document.RootElement.TryGetProperty("id", out var idElement) ? idElement.GetString() : null;
            if (!string.IsNullOrWhiteSpace(id))
            {
                return id;
            }
        }
        catch (JsonException)
        {
            // Fall through to the standard error below.
        }

        throw new WhatsAppGatewayException("A Meta não retornou o identificador da mídia enviada.");
    }

    private HttpClient CreateClient()
    {
        var client = httpClientFactory.CreateClient("whatsapp");
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.AccessToken);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Forge/1.0");
        return client;
    }

    private void EnsureConfigured()
    {
        if (!IsConfigured)
        {
            throw new WhatsAppGatewayException(
                "A integração de WhatsApp ainda não está configurada. Preencha as variáveis WHATSAPP_* no ambiente.");
        }
    }

    private static string ExtractError(string body, string fallback)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("message", out var message) &&
                message.ValueKind == JsonValueKind.String)
            {
                return message.GetString() ?? fallback;
            }
        }
        catch (JsonException)
        {
            // fall through
        }

        return fallback;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
