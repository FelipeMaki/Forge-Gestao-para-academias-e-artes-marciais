namespace Forge.Api.Infrastructure;

/// <summary>
/// Defense-in-depth headers for responses served directly by the API.
/// The SPA served by Nginx keeps its own policy; proxied API responses have these headers hidden
/// by Nginx (proxy_hide_header) so each response carries a single, consistent set.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        var path = context.Request.Path;
        var isApi = path.StartsWithSegments("/api");
        var isHealth = path.StartsWithSegments("/health");
        var isPublicPayment = path.StartsWithSegments("/api/public/pay");

        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = isPublicPayment ? "no-referrer" : "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";

        if (isApi || isHealth)
        {
            headers["Cache-Control"] = "no-store";
            headers["Pragma"] = "no-cache";
            headers["Content-Security-Policy"] =
                "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
        }

        if (context.Request.IsHttps)
        {
            headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
        }

        await next(context);
    }
}
