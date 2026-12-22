using System.Security.Cryptography;
using System.Text;

namespace Forge.Api.Infrastructure;

/// <summary>
/// Double-submit cookie CSRF protection for the cookie-authenticated SPA API.
/// Webhooks are intentionally exempt because they are authenticated by provider signatures.
/// When a browser sends Origin/Referer on a mutating request, the origin must match the request host.
/// </summary>
public sealed class CsrfMiddleware(RequestDelegate next)
{
    public const string CookieName = "forge_csrf";
    public const string HeaderName = "X-CSRF-Token";

    public async Task InvokeAsync(HttpContext context, AppOptions options)
    {
        var path = context.Request.Path;
        var isApi = path.StartsWithSegments("/api");
        var isWebhook = path.StartsWithSegments("/api/webhooks");

        if (!isApi || isWebhook)
        {
            await next(context);
            return;
        }

        if (HttpMethods.IsGet(context.Request.Method) ||
            HttpMethods.IsHead(context.Request.Method) ||
            HttpMethods.IsOptions(context.Request.Method))
        {
            if (!context.Request.Cookies.TryGetValue(CookieName, out var existing) || !IsWellFormed(existing))
            {
                var token = CreateToken();
                context.Response.Cookies.Append(CookieName, token, new CookieOptions
                {
                    HttpOnly = false,
                    Secure = IsSecureCookie(context, options),
                    SameSite = SameSiteMode.Strict,
                    Path = "/",
                    IsEssential = true,
                });
            }

            await next(context);
            return;
        }

        var cookie = context.Request.Cookies[CookieName];
        var header = context.Request.Headers[HeaderName].ToString();

        if (string.IsNullOrEmpty(cookie) || string.IsNullOrEmpty(header) || !FixedTimeEquals(cookie, header))
        {
            await RejectAsync(context, "Token de segurança ausente ou inválido. Recarregue a página e tente novamente.");
            return;
        }

        if (!HasValidOrigin(context))
        {
            await RejectAsync(context, "Origem da requisição não permitida.");
            return;
        }

        await next(context);
    }

    private static bool IsSecureCookie(HttpContext context, AppOptions options) => options.CookieSecure switch
    {
        CookieSecureMode.Always => true,
        CookieSecureMode.None => false,
        _ => context.Request.IsHttps,
    };

    private static bool HasValidOrigin(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (!string.IsNullOrEmpty(origin) && !MatchesRequestOrigin(context, origin))
        {
            return false;
        }

        var referer = context.Request.Headers.Referer.ToString();
        if (!string.IsNullOrEmpty(referer) && !MatchesRequestOrigin(context, referer))
        {
            return false;
        }

        return true;
    }

    private static bool MatchesRequestOrigin(HttpContext context, string value)
    {
        if (string.Equals(value, "null", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = context.Request.Host;
        return host.HasValue &&
               string.Equals(uri.Scheme, context.Request.Scheme, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(uri.Authority, host.Value, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task RejectAsync(HttpContext context, string message)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { message });
    }

    private static string CreateToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool IsWellFormed(string token) => token.Length is >= 40 and <= 64;

    private static bool FixedTimeEquals(string left, string right)
    {
        var a = Encoding.UTF8.GetBytes(left);
        var b = Encoding.UTF8.GetBytes(right);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
