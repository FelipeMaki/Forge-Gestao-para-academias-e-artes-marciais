using System.Net;
using System.Text.Json;
using Forge.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Forge.Api.Tests;

public sealed class AuthAndSecurityTests
{
    [Fact]
    public async Task Unauthenticated_requests_are_rejected_and_health_is_public()
    {
        using var factory = new ForgeApiFactory();
        var client = new ForgeClient(factory);

        var students = await client.GetAsync("/api/students");
        await ForgeClient.AssertStatusAsync(students, HttpStatusCode.Unauthorized, "anonymous students");

        var dashboard = await client.GetAsync("/api/dashboard");
        await ForgeClient.AssertStatusAsync(dashboard, HttpStatusCode.Unauthorized, "anonymous dashboard");

        var health = await client.GetAsync("/health");
        await ForgeClient.AssertStatusAsync(health, HttpStatusCode.OK, "health");
        var healthJson = await client.JsonAsync(health);
        Assert.Equal("ok", healthJson.GetProperty("status").GetString());

        var session = await client.GetAsync("/api/auth/session");
        await ForgeClient.AssertStatusAsync(session, HttpStatusCode.OK, "anonymous session");
        var sessionJson = await client.JsonAsync(session);
        Assert.False(sessionJson.GetProperty("authenticated").GetBoolean());
        Assert.Equal("Forge", sessionJson.GetProperty("gymName").GetString());
    }

    [Fact]
    public async Task Mutating_requests_require_csrf_cookie_and_header()
    {
        using var factory = new ForgeApiFactory();
        var login = new { email = ForgeApiFactory.AdminEmail, password = ForgeApiFactory.AdminPassword };

        var withoutCsrf = new ForgeClient(factory) { IncludeCsrf = false };
        await withoutCsrf.GetCsrfTokenAsync();
        var blocked = await withoutCsrf.PostAsync("/api/auth/login", login);
        await ForgeClient.AssertStatusAsync(blocked, HttpStatusCode.Forbidden, "login without CSRF header");

        var wrongHeader = new ForgeClient(factory) { IncludeCsrf = false };
        await wrongHeader.GetCsrfTokenAsync();
        var wrong = await wrongHeader.PostAsync("/api/auth/login", login, new Dictionary<string, string> { ["X-CSRF-Token"] = "not-the-cookie-value" });
        await ForgeClient.AssertStatusAsync(wrong, HttpStatusCode.Forbidden, "login with wrong CSRF header");

        var valid = new ForgeClient(factory);
        var ok = await valid.LoginAsync(ForgeApiFactory.AdminEmail, ForgeApiFactory.AdminPassword);
        await ForgeClient.AssertStatusAsync(ok, HttpStatusCode.OK, "login with CSRF");
    }

    [Fact]
    public async Task Admin_login_issues_hardened_cookie_and_session_and_logout_clears_it()
    {
        using var factory = new ForgeApiFactory();
        var client = new ForgeClient(factory);

        var login = await client.LoginAsync(ForgeApiFactory.AdminEmail, ForgeApiFactory.AdminPassword);
        await ForgeClient.AssertStatusAsync(login, HttpStatusCode.OK, "admin login");

        Assert.True(login.Headers.TryGetValues("Set-Cookie", out var cookies));
        var authCookie = cookies.Single(c => c.StartsWith("forge_auth=", StringComparison.Ordinal));
        Assert.Contains("httponly", authCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", authCookie, StringComparison.OrdinalIgnoreCase);

        var loginJson = await client.JsonAsync(login);
        Assert.Equal("Admin", loginJson.GetProperty("role").GetString());
        Assert.False(loginJson.GetProperty("mustChangePassword").GetBoolean());

        var session = await client.GetAsync("/api/auth/session");
        var sessionJson = await client.JsonAsync(session);
        Assert.True(sessionJson.GetProperty("authenticated").GetBoolean());
        Assert.Equal(ForgeApiFactory.AdminEmail, sessionJson.GetProperty("user").GetProperty("email").GetString());
        Assert.Equal("Admin", sessionJson.GetProperty("user").GetProperty("role").GetString());

        var logout = await client.PostAsync("/api/auth/logout");
        await ForgeClient.AssertStatusAsync(logout, HttpStatusCode.NoContent, "logout");

        var afterLogout = await client.GetAsync("/api/students");
        await ForgeClient.AssertStatusAsync(afterLogout, HttpStatusCode.Unauthorized, "students after logout");

        var sessionAfter = await client.GetAsync("/api/auth/session");
        var sessionAfterJson = await client.JsonAsync(sessionAfter);
        Assert.False(sessionAfterJson.GetProperty("authenticated").GetBoolean());
    }

    [Fact]
    public async Task Admin_manages_users_and_reception_is_restricted_to_operational_endpoints()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();

        var plans = await admin.JsonAsync(await admin.GetAsync("/api/plans"));
        var planId = plans[0].GetProperty("id").GetGuid();
        var modalities = await admin.JsonAsync(await admin.GetAsync("/api/modalities"));
        var modalityId = modalities[0].GetProperty("id").GetGuid();

        const string receptionEmail = "recepcao@forge.test";
        const string receptionPassword = "Recepcao@Forge2026!";

        var weak = await admin.PostAsync("/api/users", new { fullName = "Recepção Teste", email = receptionEmail, password = "123", role = "Reception" });
        await ForgeClient.AssertStatusAsync(weak, HttpStatusCode.BadRequest, "weak password user creation");

        var invalidRole = await admin.PostAsync("/api/users", new { fullName = "Recepção Teste", email = receptionEmail, password = receptionPassword, role = "Teacher" });
        await ForgeClient.AssertStatusAsync(invalidRole, HttpStatusCode.BadRequest, "invalid role user creation");

        var created = await admin.PostAsync("/api/users", new { fullName = "Recepção Teste", email = receptionEmail, password = receptionPassword, role = "Reception" });
        await ForgeClient.AssertStatusAsync(created, HttpStatusCode.Created, "create reception user");
        var createdJson = await admin.JsonAsync(created);
        Assert.True(createdJson.GetProperty("mustChangePassword").GetBoolean());

        var duplicate = await admin.PostAsync("/api/users", new { fullName = "Outra Pessoa", email = receptionEmail, password = receptionPassword, role = "Reception" });
        await ForgeClient.AssertStatusAsync(duplicate, HttpStatusCode.Conflict, "duplicate email user creation");

        var reception = await new ForgeClient(factory).LoginReceptionAsync(receptionEmail, receptionPassword);
        var receptionSession = await reception.JsonAsync(await reception.GetAsync("/api/auth/session"));
        Assert.Equal("Reception", receptionSession.GetProperty("user").GetProperty("role").GetString());
        Assert.True(receptionSession.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());

        // A temporary password only unlocks the auth endpoints needed to replace it; every other API call is blocked server-side.
        var blockedUntilChanged = await reception.GetAsync("/api/dashboard");
        await ForgeClient.AssertStatusAsync(blockedUntilChanged, HttpStatusCode.Forbidden, "reception dashboard before changing password");
        var blockedJson = await reception.JsonAsync(blockedUntilChanged);
        Assert.Equal("password_change_required", blockedJson.GetProperty("code").GetString());

        const string receptionNewPassword = "Recepcao@Forge2026!Nova";
        var changed = await reception.PostAsync("/api/auth/change-password", new { currentPassword = receptionPassword, newPassword = receptionNewPassword });
        await ForgeClient.AssertStatusAsync(changed, HttpStatusCode.OK, "reception changes initial password");
        var refreshedSession = await reception.JsonAsync(await reception.GetAsync("/api/auth/session"));
        Assert.False(refreshedSession.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());

        // Admin-only areas.
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/settings/gym"), HttpStatusCode.Forbidden, "reception settings");
        await ForgeClient.AssertStatusAsync(await reception.PutAsync("/api/settings/gym", new { name = "Hack", defaultDueDay = 10 }), HttpStatusCode.Forbidden, "reception update settings");
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/users"), HttpStatusCode.Forbidden, "reception users");
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/audit"), HttpStatusCode.Forbidden, "reception audit");
        await ForgeClient.AssertStatusAsync(await reception.PostAsync("/api/plans", new { name = "Plano Pirata", monthlyPrice = 10m, isActive = true }), HttpStatusCode.Forbidden, "reception create plan");
        await ForgeClient.AssertStatusAsync(await reception.PostAsync("/api/modalities", new { name = "Pirata", type = "Strength", color = "#112233", sortOrder = 9, isActive = true }), HttpStatusCode.Forbidden, "reception create modality");
        await ForgeClient.AssertStatusAsync(await reception.DeleteAsync($"/api/plans/{planId}"), HttpStatusCode.Forbidden, "reception delete plan");
        await ForgeClient.AssertStatusAsync(await reception.DeleteAsync($"/api/modalities/{modalityId}"), HttpStatusCode.Forbidden, "reception delete modality");
        await ForgeClient.AssertStatusAsync(await reception.PostAsync("/api/instructors", new { name = "Instrutor Pirata", isActive = true }), HttpStatusCode.Forbidden, "reception create instructor");

        // Operational areas allowed for reception.
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/dashboard"), HttpStatusCode.OK, "reception dashboard");
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/students"), HttpStatusCode.OK, "reception students list");

        var student = await TestData.CreateStudentAsync(reception, "Aluno Recepção", "+5511987650199", "aluno.recepcao@forge.test", planId, modalityId, 10, true);
        var studentId = student.GetProperty("id").GetGuid();

        var updated = await reception.PutAsync($"/api/students/{studentId}", new
        {
            fullName = "Aluno Recepção Atualizado",
            birthDate = (string?)null,
            phone = "(11) 98765-0199",
            email = "aluno.recepcao@forge.test",
            address = "Rua Teste, 10",
            guardianName = (string?)null,
            guardianPhone = (string?)null,
            notes = "Atualizado pela recepção",
            whatsAppOptIn = true,
            status = "Active",
            planId,
            dueDay = 10,
            planStartDate = (string?)null,
            modalities = new[] { new { modalityId, graduation = "Faixa Branca" } },
        });
        await ForgeClient.AssertStatusAsync(updated, HttpStatusCode.OK, "reception update student");

        var classResponse = await reception.PostAsync("/api/classes", TestData.ClassPayload("Turma Recepção", modalityId, 15));
        await ForgeClient.AssertStatusAsync(classResponse, HttpStatusCode.Created, "reception create class");

        var generate = await reception.PostAsync("/api/invoices/generate", new { referenceMonth = "2026-06" });
        await ForgeClient.AssertStatusAsync(generate, HttpStatusCode.OK, "reception generate invoices");
        var generateJson = await reception.JsonAsync(generate);
        Assert.Equal(1, generateJson.GetProperty("created").GetInt32());

        var users = await admin.JsonAsync(await admin.GetAsync("/api/users"));
        Assert.Equal(2, users.GetArrayLength());

        var adminId = users.EnumerateArray().Single(u => u.GetProperty("role").GetString() == "Admin").GetProperty("id").GetGuid();
        var selfDemote = await admin.PutAsync($"/api/users/{adminId}", new { fullName = "Administrador Forge", role = "Reception", isActive = true });
        await ForgeClient.AssertStatusAsync(selfDemote, HttpStatusCode.BadRequest, "admin self demotion");

        var audit = await admin.JsonAsync(await admin.GetAsync("/api/audit?limit=100"));
        var actions = audit.EnumerateArray().Select(a => a.GetProperty("action").GetString()).ToList();
        Assert.Contains("auth.login", actions);
        Assert.Contains("user.create", actions);
        Assert.Contains("student.create", actions);
        Assert.Contains("class.create", actions);
    }

    [Fact]
    public async Task Lockout_is_applied_after_five_failed_logins()
    {
        using var factory = new ForgeApiFactory();
        var client = new ForgeClient(factory);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var failed = await client.LoginAsync(ForgeApiFactory.AdminEmail, "Wrong@Password2026!");
            await ForgeClient.AssertStatusAsync(failed, HttpStatusCode.Unauthorized, $"failed login attempt {attempt}");
        }

        var lockingAttempt = await client.LoginAsync(ForgeApiFactory.AdminEmail, "Wrong@Password2026!");
        await ForgeClient.AssertStatusAsync(lockingAttempt, HttpStatusCode.Locked, "fifth failed login locks account");

        var correctWhileLocked = await client.LoginAsync(ForgeApiFactory.AdminEmail, ForgeApiFactory.AdminPassword);
        await ForgeClient.AssertStatusAsync(correctWhileLocked, HttpStatusCode.Locked, "correct password while locked out");
    }

    [Fact]
    public async Task Login_rate_limiter_rejects_excessive_attempts_per_minute()
    {
        using var factory = new ForgeApiFactory();
        var client = new ForgeClient(factory);

        for (var attempt = 1; attempt <= 20; attempt++)
        {
            var failed = await client.LoginAsync($"unknown{attempt}@forge.test", "Wrong@Password2026!");
            await ForgeClient.AssertStatusAsync(failed, HttpStatusCode.Unauthorized, $"login attempt {attempt}");
        }

        var throttled = await client.LoginAsync("unknown21@forge.test", "Wrong@Password2026!");
        await ForgeClient.AssertStatusAsync(throttled, HttpStatusCode.TooManyRequests, "21st login attempt in a minute");
    }

    [Fact]
    public async Task Change_password_enforces_policy_and_updates_credentials()
    {
        using var factory = new ForgeApiFactory();
        var client = await new ForgeClient(factory).LoginAdminAsync();

        var weak = await client.PostAsync("/api/auth/change-password", new { currentPassword = ForgeApiFactory.AdminPassword, newPassword = "fraca" });
        await ForgeClient.AssertStatusAsync(weak, HttpStatusCode.BadRequest, "weak new password");

        var same = await client.PostAsync("/api/auth/change-password", new { currentPassword = ForgeApiFactory.AdminPassword, newPassword = ForgeApiFactory.AdminPassword });
        await ForgeClient.AssertStatusAsync(same, HttpStatusCode.BadRequest, "same new password");

        var wrongCurrent = await client.PostAsync("/api/auth/change-password", new { currentPassword = "Wrong@Password2026!", newPassword = "NewForge@Test2026!Admin" });
        await ForgeClient.AssertStatusAsync(wrongCurrent, HttpStatusCode.BadRequest, "wrong current password");

        const string newPassword = "NewForge@Test2026!Admin";
        var changed = await client.PostAsync("/api/auth/change-password", new { currentPassword = ForgeApiFactory.AdminPassword, newPassword });
        await ForgeClient.AssertStatusAsync(changed, HttpStatusCode.OK, "valid password change");

        var session = await client.JsonAsync(await client.GetAsync("/api/auth/session"));
        Assert.True(session.GetProperty("authenticated").GetBoolean());
        Assert.False(session.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());

        var other = new ForgeClient(factory);
        var oldLogin = await other.LoginAsync(ForgeApiFactory.AdminEmail, ForgeApiFactory.AdminPassword);
        await ForgeClient.AssertStatusAsync(oldLogin, HttpStatusCode.Unauthorized, "old password no longer works");

        var newLogin = await other.LoginAsync(ForgeApiFactory.AdminEmail, newPassword);
        await ForgeClient.AssertStatusAsync(newLogin, HttpStatusCode.OK, "new password works");
    }

    [Fact]
    public async Task Renaming_yourself_keeps_session_but_role_changes_rotate_security_stamp()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();

        async Task<string?> SecurityStampAsync(Guid userId)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return await db.Users.Where(u => u.Id == userId).Select(u => u.SecurityStamp).FirstAsync();
        }

        var users = await admin.JsonAsync(await admin.GetAsync("/api/users"));
        var adminId = users.EnumerateArray().Single(u => u.GetProperty("role").GetString() == "Admin").GetProperty("id").GetGuid();
        var adminStampBefore = await SecurityStampAsync(adminId);

        // Renaming yourself must not rotate the stamp, so the current cookie stays valid.
        var rename = await admin.PutAsync($"/api/users/{adminId}", new { fullName = "Administrador Renomeado", role = "Admin", isActive = true });
        await ForgeClient.AssertStatusAsync(rename, HttpStatusCode.OK, "admin self rename");
        Assert.Equal(adminStampBefore, await SecurityStampAsync(adminId));

        var session = await admin.JsonAsync(await admin.GetAsync("/api/auth/session"));
        Assert.True(session.GetProperty("authenticated").GetBoolean());
        Assert.Equal("Administrador Renomeado", session.GetProperty("user").GetProperty("fullName").GetString());
        await ForgeClient.AssertStatusAsync(await admin.GetAsync("/api/users"), HttpStatusCode.OK, "admin still authorized after self rename");

        // Changing someone's role rotates the stamp, invalidating cookies minted with the old role.
        const string receptionEmail = "recepcao.stamp@forge.test";
        const string receptionPassword = "Recepcao@Forge2026!";
        var created = await admin.PostAsync("/api/users", new { fullName = "Recepção Stamp", email = receptionEmail, password = receptionPassword, role = "Reception" });
        await ForgeClient.AssertStatusAsync(created, HttpStatusCode.Created, "create reception for stamp test");
        var receptionId = (await admin.JsonAsync(created)).GetProperty("id").GetGuid();
        var receptionStampBefore = await SecurityStampAsync(receptionId);

        var promote = await admin.PutAsync($"/api/users/{receptionId}", new { fullName = "Recepção Promovida", role = "Admin", isActive = true });
        await ForgeClient.AssertStatusAsync(promote, HttpStatusCode.OK, "promote reception to admin");
        Assert.NotEqual(receptionStampBefore, await SecurityStampAsync(receptionId));
    }
}
