using Microsoft.AspNetCore.Http.Features;

namespace Forge.Api.Infrastructure;

/// <summary>
/// Caps request bodies before model binding: 64 KB for regular JSON APIs and 512 KB for provider webhooks.
/// Rejects oversized payloads with 413 even when the client sends a Content-Length header up-front.
/// </summary>
public sealed class RequestBodyLimitMiddleware(RequestDelegate next)
{
    public const long ApiBodyLimitBytes = 64 * 1024;
    public const long WebhookBodyLimitBytes = 512 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.Path.StartsWithSegments("/api") && IsBodyMethod(request.Method))
        {
            var limit = request.Path.StartsWithSegments("/api/webhooks") ? WebhookBodyLimitBytes : ApiBodyLimitBytes;

            if (request.ContentLength is long contentLength && contentLength > limit)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                await context.Response.WriteAsJsonAsync(new { message = "Requisição muito grande." });
                return;
            }

            var sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (sizeFeature is { IsReadOnly: false })
            {
                sizeFeature.MaxRequestBodySize = limit;
            }
        }

        await next(context);
    }

    private static bool IsBodyMethod(string method) =>
        !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method);
}
