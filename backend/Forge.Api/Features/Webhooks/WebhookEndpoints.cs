using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Forge.Api.Infrastructure;
using Forge.Api.Services;

namespace Forge.Api.Features.Webhooks;

public static class WebhookEndpoints
{
    private const int AsaasPayloadLimitBytes = 256_000;
    private const int WhatsAppPayloadLimitBytes = 512_000;

    public static IEndpointRouteBuilder MapWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        var webhooks = app.MapGroup("/api/webhooks")
            .WithTags("Webhooks")
            .AllowAnonymous()
            .RequireRateLimiting("webhooks");

        webhooks.MapPost("/payments/asaas", async (HttpContext context, BillingService billing) =>
        {
            var (rawBody, tooLarge) = await RequestReader.ReadTextBoundedAsync(context.Request, AsaasPayloadLimitBytes);
            if (tooLarge)
            {
                return ApiResults.PayloadTooLarge();
            }

            if (string.IsNullOrWhiteSpace(rawBody))
            {
                return ApiResults.BadRequest("Payload inválido.");
            }

            try
            {
                var token = context.Request.Headers["asaas-access-token"].ToString();
                await billing.ProcessAsaasWebhookAsync(token, rawBody, context.RequestAborted);
                return Results.Ok(new { received = true });
            }
            catch (UnauthorizedAccessException)
            {
                return ApiResults.Unauthorized("Token de webhook inválido.");
            }
            catch (JsonException)
            {
                return ApiResults.BadRequest("JSON inválido.");
            }
        });

        webhooks.MapGet("/whatsapp", (HttpContext context, WhatsAppOptions options) =>
        {
            var mode = context.Request.Query["hub.mode"].ToString();
            var token = context.Request.Query["hub.verify_token"].ToString();
            var challenge = context.Request.Query["hub.challenge"].ToString();

            if (mode == "subscribe" && FixedTimeEquals(token, options.WebhookVerifyToken) && !string.IsNullOrEmpty(challenge))
            {
                return Results.Text(challenge, "text/plain", Encoding.UTF8);
            }

            return Results.Json(new { message = "Verificação inválida." }, statusCode: StatusCodes.Status403Forbidden);
        });

        webhooks.MapPost("/whatsapp", async (HttpContext context, WhatsAppService whatsApp) =>
        {
            var (rawBody, tooLarge) = await RequestReader.ReadTextBoundedAsync(context.Request, WhatsAppPayloadLimitBytes);
            if (tooLarge)
            {
                return ApiResults.PayloadTooLarge();
            }

            if (string.IsNullOrWhiteSpace(rawBody))
            {
                return ApiResults.BadRequest("Payload inválido.");
            }

            try
            {
                var signature = context.Request.Headers["X-Hub-Signature-256"].ToString();
                await whatsApp.HandleMetaWebhookAsync(rawBody, signature, context.RequestAborted);
                return Results.Ok(new { received = true });
            }
            catch (UnauthorizedAccessException)
            {
                return ApiResults.Unauthorized("Assinatura inválida.");
            }
            catch (JsonException)
            {
                return ApiResults.BadRequest("JSON inválido.");
            }
        });

        return app;
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
        {
            return false;
        }

        var a = Encoding.UTF8.GetBytes(left);
        var b = Encoding.UTF8.GetBytes(right);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
