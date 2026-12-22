using System.Security.Claims;
using Forge.Api.Data;
using Forge.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Infrastructure;

/// <summary>
/// Enforces account state on every authenticated request so the server never relies on the SPA:
///  - inactive accounts and rotated security stamps (role/password/permission changes) lose access immediately;
///  - accounts flagged with MustChangePassword may only call the auth endpoints needed to replace the temporary password.
/// </summary>
public sealed class AccountStateMiddleware(RequestDelegate next)
{
    private static readonly PathString[] PasswordChangeAllowList =
    [
        new("/api/auth/session"),
        new("/api/auth/csrf"),
        new("/api/auth/logout"),
        new("/api/auth/change-password"),
    ];

    public async Task InvokeAsync(
        HttpContext context,
        AppDbContext db,
        UserManager<AppUser> userManager,
        SignInManager<AppUser> signInManager)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        var userId = context.User.GetUserId();
        if (userId is null)
        {
            await RejectAsync(context, signInManager, "session_revoked", "Sessão inválida. Entre novamente.");
            return;
        }

        var state = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId.Value)
            .Select(u => new { u.IsActive, u.MustChangePassword, u.SecurityStamp })
            .FirstOrDefaultAsync(context.RequestAborted);

        if (state is null || !state.IsActive)
        {
            await RejectAsync(context, signInManager, "account_inactive", "Sua conta está inativa. Procure um administrador da academia.");
            return;
        }

        var stampClaimType = userManager.Options.ClaimsIdentity.SecurityStampClaimType;
        var stampClaim = context.User.FindFirstValue(stampClaimType);
        if (!string.Equals(stampClaim, state.SecurityStamp, StringComparison.Ordinal))
        {
            await RejectAsync(context, signInManager, "session_revoked", "Sua sessão expirou. Entre novamente.");
            return;
        }

        if (state.MustChangePassword && IsApiRequest(context.Request.Path) && !IsPasswordChangeAllowed(context.Request.Path))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                code = "password_change_required",
                message = "Você precisa alterar a senha inicial antes de continuar.",
            });
            return;
        }

        await next(context);
    }

    private static bool IsApiRequest(PathString path) => path.StartsWithSegments("/api");

    private static bool IsPasswordChangeAllowed(PathString path) =>
        PasswordChangeAllowList.Any(allowed => path.StartsWithSegments(allowed, StringComparison.OrdinalIgnoreCase));

    private static async Task RejectAsync(
        HttpContext context,
        SignInManager<AppUser> signInManager,
        string code,
        string message)
    {
        await signInManager.SignOutAsync();
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { code, message });
    }
}
