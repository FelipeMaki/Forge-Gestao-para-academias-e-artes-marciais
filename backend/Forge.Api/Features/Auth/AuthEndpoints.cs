using System.Security.Claims;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Forge.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Features.Auth;

public sealed record LoginRequest(string Email, string Password);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record CreateUserRequest(string FullName, string Email, string Password, string Role);
public sealed record UpdateUserRequest(string FullName, string Role, bool IsActive);
public sealed record ResetPasswordRequest(string NewPassword);

public static class AuthEndpoints
{
    private const string AdminRole = DbSeeder.AdminRole;
    private const string ReceptionRole = DbSeeder.ReceptionRole;

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Autenticação");

        auth.MapGet("/csrf", () => Results.Ok(new { ok = true })).AllowAnonymous();

        auth.MapGet("/session", async (
            ClaimsPrincipal principal,
            UserManager<AppUser> userManager,
            AppDbContext db) =>
        {
            var gymName = await db.GymSettings.AsNoTracking().Select(g => g.Name).FirstOrDefaultAsync() ?? "Forge";
            var userId = principal.GetUserId();
            if (userId is null)
            {
                return Results.Ok(new { authenticated = false, user = (object?)null, gymName });
            }

            var user = await userManager.FindByIdAsync(userId.Value.ToString());
            if (user is null || !user.IsActive)
            {
                return Results.Ok(new { authenticated = false, user = (object?)null, gymName });
            }

            var roles = await userManager.GetRolesAsync(user);
            return Results.Ok(new
            {
                authenticated = true,
                user = new
                {
                    id = user.Id,
                    fullName = user.FullName,
                    email = user.Email,
                    role = roles.FirstOrDefault() ?? string.Empty,
                    mustChangePassword = user.MustChangePassword,
                },
                gymName,
            });
        }).AllowAnonymous();

        auth.MapPost("/login", async (
            LoginRequest request,
            UserManager<AppUser> userManager,
            SignInManager<AppUser> signInManager,
            AuditService audit,
            AppDbContext db) =>
        {
            var email = Input.Clean(request.Email)?.ToLowerInvariant();
            if (email is null || email.Length > 254 || string.IsNullOrWhiteSpace(request.Password) || request.Password.Length > 128)
            {
                return ApiResults.BadRequest("Informe e-mail e senha.");
            }

            var user = await userManager.FindByEmailAsync(email);
            if (user is null || !user.IsActive)
            {
                audit.Add(db, "auth.login_failed", "User", user is null ? email : user.Id, new { email, reason = user is null ? "unknown_user" : "inactive" });
                await db.SaveChangesAsync();
                return ApiResults.Unauthorized("E-mail ou senha inválidos.");
            }

            var result = await signInManager.PasswordSignInAsync(user, request.Password, isPersistent: true, lockoutOnFailure: true);
            if (result.IsLockedOut)
            {
                audit.Add(db, "auth.login_locked", "User", user.Id, new { email = user.Email });
                await db.SaveChangesAsync();
                return Results.Json(
                    new { message = "Conta temporariamente bloqueada por tentativas inválidas. Tente novamente em 15 minutos." },
                    statusCode: StatusCodes.Status423Locked);
            }

            if (!result.Succeeded)
            {
                audit.Add(db, "auth.login_failed", "User", user.Id, new { email = user.Email, reason = "invalid_password" });
                await db.SaveChangesAsync();
                return ApiResults.Unauthorized("E-mail ou senha inválidos.");
            }

            var roles = await userManager.GetRolesAsync(user);
            audit.Add(db, "auth.login", "User", user.Id, new { email = user.Email });
            await db.SaveChangesAsync();

            return Results.Ok(new
            {
                id = user.Id,
                fullName = user.FullName,
                email = user.Email,
                role = roles.FirstOrDefault() ?? string.Empty,
                mustChangePassword = user.MustChangePassword,
            });
        }).AllowAnonymous().RequireRateLimiting("auth");

        auth.MapPost("/logout", async (SignInManager<AppUser> signInManager) =>
        {
            await signInManager.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();

        auth.MapPost("/change-password", async (
            ChangePasswordRequest request,
            ClaimsPrincipal principal,
            UserManager<AppUser> userManager,
            SignInManager<AppUser> signInManager,
            AuditService audit,
            AppDbContext db) =>
        {
            var user = await userManager.FindByIdAsync(principal.GetUserId()!.Value.ToString());
            if (user is null)
            {
                return ApiResults.Unauthorized();
            }

            if (string.IsNullOrWhiteSpace(request.CurrentPassword) || string.IsNullOrWhiteSpace(request.NewPassword))
            {
                return ApiResults.BadRequest("Informe a senha atual e a nova senha.");
            }

            if (request.CurrentPassword.Length > 128 || request.NewPassword.Length > 128)
            {
                return ApiResults.BadRequest("A senha deve ter no máximo 128 caracteres.");
            }

            if (request.CurrentPassword == request.NewPassword)
            {
                return ApiResults.BadRequest("A nova senha precisa ser diferente da senha atual.");
            }

            var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded)
            {
                return Results.BadRequest(new
                {
                    message = "Não foi possível alterar a senha.",
                    errors = result.Errors.GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()),
                });
            }

            user.MustChangePassword = false;
            await userManager.UpdateAsync(user);
            // Rotate the security stamp so any other cookie minted with the old password stops working immediately.
            await userManager.UpdateSecurityStampAsync(user);
            await signInManager.RefreshSignInAsync(user);
            audit.Add(db, "auth.change_password", "User", user.Id);
            await db.SaveChangesAsync();
            return Results.Ok(new { message = "Senha alterada com sucesso." });
        }).RequireAuthorization().RequireRateLimiting("sensitive");

        var users = app.MapGroup("/api/users").WithTags("Usuários").RequireAuthorization("AdminOnly");

        users.MapGet("", async (UserManager<AppUser> userManager) =>
        {
            var list = await userManager.Users.OrderBy(u => u.FullName).ToListAsync();
            var result = new List<object>();
            foreach (var user in list)
            {
                var roles = await userManager.GetRolesAsync(user);
                result.Add(new
                {
                    id = user.Id,
                    fullName = user.FullName,
                    email = user.Email,
                    role = roles.FirstOrDefault() ?? string.Empty,
                    isActive = user.IsActive,
                    mustChangePassword = user.MustChangePassword,
                    createdAt = user.CreatedAt,
                });
            }

            return Results.Ok(result);
        });

        users.MapPost("", async (
            CreateUserRequest request,
            UserManager<AppUser> userManager,
            AuditService audit,
            AppDbContext db) =>
        {
            var fullName = Input.Clean(request.FullName);
            var email = Input.Clean(request.Email)?.ToLowerInvariant();
            var role = NormalizeRole(request.Role);
            if (fullName is null || fullName.Length < 3 || fullName.Length > 160)
            {
                return ApiResults.BadRequest("Informe o nome completo.");
            }

            if (!Input.IsValidEmail(email))
            {
                return ApiResults.BadRequest("Informe um e-mail válido.");
            }

            if (role is null)
            {
                return ApiResults.BadRequest("Perfil inválido. Use Admin ou Reception.");
            }

            if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length > 128)
            {
                return ApiResults.BadRequest("Informe uma senha inicial.");
            }

            if (await userManager.FindByEmailAsync(email!) is not null)
            {
                return ApiResults.Conflict("Já existe um usuário com este e-mail.");
            }

            var user = new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = fullName,
                MustChangePassword = true,
                IsActive = true,
            };
            var created = await userManager.CreateAsync(user, request.Password);
            if (!created.Succeeded)
            {
                return Results.BadRequest(new
                {
                    message = "Não foi possível criar o usuário. Verifique a política de senha.",
                    errors = created.Errors.GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()),
                });
            }

            await userManager.AddToRoleAsync(user, role);
            audit.Add(db, "user.create", "User", user.Id, new { email = user.Email, role });
            await db.SaveChangesAsync();
            return Results.Created($"/api/users/{user.Id}", new
            {
                id = user.Id,
                fullName = user.FullName,
                email = user.Email,
                role,
                isActive = user.IsActive,
                mustChangePassword = user.MustChangePassword,
                createdAt = user.CreatedAt,
            });
        }).RequireRateLimiting("sensitive");

        users.MapPut("/{id:guid}", async (
            Guid id,
            UpdateUserRequest request,
            ClaimsPrincipal principal,
            UserManager<AppUser> userManager,
            AuditService audit,
            AppDbContext db) =>
        {
            var user = await userManager.FindByIdAsync(id.ToString());
            if (user is null)
            {
                return ApiResults.NotFound("Usuário não encontrado.");
            }

            var fullName = Input.Clean(request.FullName);
            var role = NormalizeRole(request.Role);
            if (fullName is null || fullName.Length < 3 || fullName.Length > 160)
            {
                return ApiResults.BadRequest("Informe o nome completo.");
            }

            if (role is null)
            {
                return ApiResults.BadRequest("Perfil inválido. Use Admin ou Reception.");
            }

            if (principal.GetUserId() == id && (!request.IsActive || role != AdminRole))
            {
                return ApiResults.BadRequest("Você não pode desativar nem remover o próprio perfil de administrador.");
            }

            var currentRoles = await userManager.GetRolesAsync(user);
            if (currentRoles.Contains(AdminRole) && (!request.IsActive || role != AdminRole))
            {
                var activeAdmins = 0;
                foreach (var candidate in await userManager.GetUsersInRoleAsync(AdminRole))
                {
                    if (candidate.IsActive && candidate.Id != id)
                    {
                        activeAdmins++;
                    }
                }

                if (activeAdmins == 0)
                {
                    return ApiResults.BadRequest("A academia precisa de pelo menos um administrador ativo.");
                }
            }

            user.FullName = fullName;
            user.IsActive = request.IsActive;
            await userManager.UpdateAsync(user);

            var roleChanged = !currentRoles.SequenceEqual(new[] { role });
            if (roleChanged)
            {
                await userManager.RemoveFromRolesAsync(user, currentRoles);
                await userManager.AddToRoleAsync(user, role);
            }

            // Renaming yourself must not invalidate your own session; privilege or access changes invalidate existing cookies.
            if (roleChanged || !request.IsActive)
            {
                await userManager.UpdateSecurityStampAsync(user);
            }

            audit.Add(db, "user.update", "User", user.Id, new { role, isActive = request.IsActive });
            await db.SaveChangesAsync();
            return Results.Ok(new { message = "Usuário atualizado." });
        });

        users.MapPost("/{id:guid}/reset-password", async (
            Guid id,
            ResetPasswordRequest request,
            UserManager<AppUser> userManager,
            AuditService audit,
            AppDbContext db) =>
        {
            var user = await userManager.FindByIdAsync(id.ToString());
            if (user is null)
            {
                return ApiResults.NotFound("Usuário não encontrado.");
            }

            if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length > 128)
            {
                return ApiResults.BadRequest("Informe a nova senha.");
            }

            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            var result = await userManager.ResetPasswordAsync(user, token, request.NewPassword);
            if (!result.Succeeded)
            {
                return Results.BadRequest(new
                {
                    message = "Não foi possível redefinir a senha. Verifique a política de senha.",
                    errors = result.Errors.GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()),
                });
            }

            user.MustChangePassword = true;
            await userManager.UpdateAsync(user);
            await userManager.UpdateSecurityStampAsync(user);
            audit.Add(db, "user.reset_password", "User", user.Id);
            await db.SaveChangesAsync();
            return Results.Ok(new { message = "Senha redefinida. O usuário deverá trocá-la no próximo acesso." });
        }).RequireRateLimiting("sensitive");

        return app;
    }

    private static string? NormalizeRole(string? role) => role?.Trim().ToLowerInvariant() switch
    {
        "admin" or "administrador" => AdminRole,
        "reception" or "recepcao" or "recepção" => ReceptionRole,
        _ => null,
    };
}
