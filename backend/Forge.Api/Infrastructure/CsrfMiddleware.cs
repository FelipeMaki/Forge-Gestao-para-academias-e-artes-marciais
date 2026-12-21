using System.Security.Cryptography;
using System.Text;

namespace Forge.Api.Infrastructure;

/// <summary>
/// Double-submit cookie CSRF protection for the cookie-authenticated SPA API.
/// Webhooks are intentionally exempt because they are authenticated by provider signatures.
/// </summary>
public sealed class CsrfMiddleware(RequestDelegate next)
{
    public const string CookieName = "forge_csrf";
    public const string HeaderName = "X-CSRF-Token";

    public async Task InvokeAsync(HttpContext context)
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
                    Secure = context.Request.IsHttps,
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
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "Token de segurança ausente ou inválido. Recarregue a página e tente novamente." });
            return;
        }

        await next(context);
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
