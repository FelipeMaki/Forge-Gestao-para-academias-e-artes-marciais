using System.Net;
using System.Text;
using System.Text.Json;
using Forge.Api.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Forge.Api.Tests;

public sealed class SecurityHardeningTests
{
    private const string ReceptionPassword = "Recepcao@Forge2026!";
    private const string ReceptionNewPassword = "Recepcao@Forge2026!Nova";

    private static async Task<(ForgeClient Client, Guid UserId)> CreateReceptionAsync(
        ForgeApiFactory factory, ForgeClient admin, string email, string fullName = "Recepção Teste")
    {
        var created = await admin.PostAsync("/api/users", new { fullName, email, password = ReceptionPassword, role = "Reception" });
        await ForgeClient.AssertStatusAsync(created, HttpStatusCode.Created, "create reception user");
        var userId = (await admin.JsonAsync(created)).GetProperty("id").GetGuid();
        var client = await new ForgeClient(factory).LoginReceptionAsync(email, ReceptionPassword);
        return (client, userId);
    }

    private static async Task ChangePasswordAsync(ForgeClient client, string currentPassword, string newPassword)
    {
        var response = await client.PostAsync("/api/auth/change-password", new { currentPassword, newPassword });
        await ForgeClient.AssertStatusAsync(response, HttpStatusCode.OK, "change password");
    }

    private static async Task<string> ErrorCodeAsync(ForgeClient client, HttpResponseMessage response)
    {
        var json = await client.JsonAsync(response);
        return json.TryGetProperty("code", out var code) ? code.GetString() ?? string.Empty : string.Empty;
    }

    [Fact]
    public async Task Must_change_password_blocks_api_until_password_is_changed()
    {
        using var factory = new ForgeApiFactory(forceAdminPasswordChange: true);
        var client = new ForgeClient(factory);

        var login = await client.LoginAsync(ForgeApiFactory.AdminEmail, ForgeApiFactory.AdminPassword);
        await ForgeClient.AssertStatusAsync(login, HttpStatusCode.OK, "login with temporary password");
        Assert.True((await client.JsonAsync(login)).GetProperty("mustChangePassword").GetBoolean());

        foreach (var path in new[] { "/api/students", "/api/dashboard", "/api/plans", "/api/settings/gym", "/api/users", "/api/audit" })
        {
            var response = await client.GetAsync(path);
            await ForgeClient.AssertStatusAsync(response, HttpStatusCode.Forbidden, $"GET {path} before password change");
            Assert.Equal("password_change_required", await ErrorCodeAsync(client, response));
        }

        var blockedMutation = await client.PostAsync("/api/plans", new { name = "Plano Bloqueado", monthlyPrice = 10m, isActive = true });
        await ForgeClient.AssertStatusAsync(blockedMutation, HttpStatusCode.Forbidden, "POST before password change");
        Assert.Equal("password_change_required", await ErrorCodeAsync(client, blockedMutation));

        var session = await client.JsonAsync(await client.GetAsync("/api/auth/session"));
        Assert.True(session.GetProperty("authenticated").GetBoolean());
        Assert.True(session.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());
        await ForgeClient.AssertStatusAsync(await client.GetAsync("/api/auth/csrf"), HttpStatusCode.OK, "csrf allowed before password change");

        // Logout is on the allowlist; the old cookie is useless afterwards.
        await ForgeClient.AssertStatusAsync(await client.PostAsync("/api/auth/logout"), HttpStatusCode.NoContent, "logout allowed before password change");
        await ForgeClient.AssertStatusAsync(await client.GetAsync("/api/students"), HttpStatusCode.Unauthorized, "students after logout");

        await ForgeClient.AssertSuccessAsync(await client.LoginAsync(ForgeApiFactory.AdminEmail, ForgeApiFactory.AdminPassword), "relogin");
        const string newPassword = "NewForge@Test2026!Admin";
        await ChangePasswordAsync(client, ForgeApiFactory.AdminPassword, newPassword);

        var refreshed = await client.JsonAsync(await client.GetAsync("/api/auth/session"));
        Assert.False(refreshed.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());
        await ForgeClient.AssertStatusAsync(await client.GetAsync("/api/students"), HttpStatusCode.OK, "students after password change");
        await ForgeClient.AssertStatusAsync(await client.PostAsync("/api/plans", new { name = "Plano Liberado", monthlyPrice = 10m, isActive = true }), HttpStatusCode.Created, "POST after password change");

        var other = new ForgeClient(factory);
        await ForgeClient.AssertStatusAsync(await other.LoginAsync(ForgeApiFactory.AdminEmail, ForgeApiFactory.AdminPassword), HttpStatusCode.Unauthorized, "old password rejected");
        await ForgeClient.AssertStatusAsync(await other.LoginAsync(ForgeApiFactory.AdminEmail, newPassword), HttpStatusCode.OK, "new password accepted");
    }

    [Fact]
    public async Task Password_change_rotates_stamp_and_revokes_other_sessions()
    {
        using var factory = new ForgeApiFactory();
        var sessionA = await new ForgeClient(factory).LoginAdminAsync();
        var sessionB = await new ForgeClient(factory).LoginAdminAsync();

        await ForgeClient.AssertStatusAsync(await sessionB.GetAsync("/api/students"), HttpStatusCode.OK, "second session before change");

        const string newPassword = "NewForge@Test2026!Admin";
        await ChangePasswordAsync(sessionA, ForgeApiFactory.AdminPassword, newPassword);

        // The session that changed the password was refreshed by the server and keeps working.
        await ForgeClient.AssertStatusAsync(await sessionA.GetAsync("/api/students"), HttpStatusCode.OK, "session that changed password");

        var revoked = await sessionB.GetAsync("/api/students");
        await ForgeClient.AssertStatusAsync(revoked, HttpStatusCode.Unauthorized, "other session after password change");
        Assert.Equal("session_revoked", await ErrorCodeAsync(sessionB, revoked));

        await ForgeClient.AssertStatusAsync(await sessionB.GetAsync("/api/students"), HttpStatusCode.Unauthorized, "revoked cookie stays invalid");
    }

    [Fact]
    public async Task Deactivating_user_revokes_existing_session_immediately()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        const string email = "recepcao.inativa@forge.test";
        var (reception, userId) = await CreateReceptionAsync(factory, admin, email);
        await ChangePasswordAsync(reception, ReceptionPassword, ReceptionNewPassword);
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/students"), HttpStatusCode.OK, "active reception session");

        var deactivate = await admin.PutAsync($"/api/users/{userId}", new { fullName = "Recepção Teste", role = "Reception", isActive = false });
        await ForgeClient.AssertStatusAsync(deactivate, HttpStatusCode.OK, "deactivate reception");

        var blocked = await reception.GetAsync("/api/students");
        await ForgeClient.AssertStatusAsync(blocked, HttpStatusCode.Unauthorized, "deactivated session is revoked immediately");
        Assert.Equal("account_inactive", await ErrorCodeAsync(reception, blocked));

        var loginWhileInactive = await new ForgeClient(factory).LoginAsync(email, ReceptionNewPassword);
        await ForgeClient.AssertStatusAsync(loginWhileInactive, HttpStatusCode.Unauthorized, "inactive login rejected");

        var reactivate = await admin.PutAsync($"/api/users/{userId}", new { fullName = "Recepção Teste", role = "Reception", isActive = true });
        await ForgeClient.AssertStatusAsync(reactivate, HttpStatusCode.OK, "reactivate reception");

        var fresh = await new ForgeClient(factory).LoginReceptionAsync(email, ReceptionNewPassword);
        await ForgeClient.AssertStatusAsync(await fresh.GetAsync("/api/students"), HttpStatusCode.OK, "fresh login after reactivation");
    }

    [Fact]
    public async Task Role_change_invalidates_existing_session_and_requires_new_login()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        const string email = "recepcao.promovida@forge.test";
        var (reception, userId) = await CreateReceptionAsync(factory, admin, email);
        await ChangePasswordAsync(reception, ReceptionPassword, ReceptionNewPassword);
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/students"), HttpStatusCode.OK, "reception before promotion");
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/users"), HttpStatusCode.Forbidden, "reception cannot list users before promotion");

        var promote = await admin.PutAsync($"/api/users/{userId}", new { fullName = "Recepção Teste", role = "Admin", isActive = true });
        await ForgeClient.AssertStatusAsync(promote, HttpStatusCode.OK, "promote reception to admin");

        // The old cookie carries the stale role/security stamp and must not silently gain admin access.
        var revoked = await reception.GetAsync("/api/users");
        await ForgeClient.AssertStatusAsync(revoked, HttpStatusCode.Unauthorized, "stale cookie after role change");
        Assert.Equal("session_revoked", await ErrorCodeAsync(reception, revoked));

        var fresh = await new ForgeClient(factory).LoginReceptionAsync(email, ReceptionNewPassword);
        var session = await fresh.JsonAsync(await fresh.GetAsync("/api/auth/session"));
        Assert.Equal("Admin", session.GetProperty("user").GetProperty("role").GetString());
        await ForgeClient.AssertStatusAsync(await fresh.GetAsync("/api/users"), HttpStatusCode.OK, "fresh admin session works");
    }

    [Fact]
    public async Task Password_reset_revokes_sessions_and_forces_change_on_next_login()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        const string email = "recepcao.reset@forge.test";
        var (reception, userId) = await CreateReceptionAsync(factory, admin, email);
        await ChangePasswordAsync(reception, ReceptionPassword, ReceptionNewPassword);
        await ForgeClient.AssertStatusAsync(await reception.GetAsync("/api/students"), HttpStatusCode.OK, "reception active session");

        const string temporaryPassword = "Reset@Forge2026!Temp";
        var reset = await admin.PostAsync($"/api/users/{userId}/reset-password", new { newPassword = temporaryPassword });
        await ForgeClient.AssertStatusAsync(reset, HttpStatusCode.OK, "admin resets reception password");

        var revoked = await reception.GetAsync("/api/students");
        await ForgeClient.AssertStatusAsync(revoked, HttpStatusCode.Unauthorized, "session revoked after admin reset");
        Assert.Equal("session_revoked", await ErrorCodeAsync(reception, revoked));

        var next = new ForgeClient(factory);
        var login = await next.LoginAsync(email, temporaryPassword);
        await ForgeClient.AssertStatusAsync(login, HttpStatusCode.OK, "login with reset password");
        Assert.True((await next.JsonAsync(login)).GetProperty("mustChangePassword").GetBoolean());

        var blocked = await next.GetAsync("/api/students");
        await ForgeClient.AssertStatusAsync(blocked, HttpStatusCode.Forbidden, "reset password must be changed before using API");
        Assert.Equal("password_change_required", await ErrorCodeAsync(next, blocked));

        await ChangePasswordAsync(next, temporaryPassword, "Recepcao@Forge2026!Final");
        await ForgeClient.AssertStatusAsync(await next.GetAsync("/api/students"), HttpStatusCode.OK, "api available after changing reset password");
    }

    [Fact]
    public async Task Change_password_is_rate_limited_with_json_and_retry_after()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();

        for (var attempt = 1; attempt <= 20; attempt++)
        {
            var invalid = await admin.PostAsync("/api/auth/change-password", new { currentPassword = "Wrong@Password2026!", newPassword = "Whatever@2026!Strong" });
            await ForgeClient.AssertStatusAsync(invalid, HttpStatusCode.BadRequest, $"change-password attempt {attempt}");
        }

        var throttled = await admin.PostAsync("/api/auth/change-password", new { currentPassword = "Wrong@Password2026!", newPassword = "Whatever@2026!Strong" });
        await ForgeClient.AssertStatusAsync(throttled, HttpStatusCode.TooManyRequests, "21st change-password attempt");
        Assert.Contains("application/json", throttled.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var retryAfter = ForgeClient.HeaderValue(throttled, "Retry-After");
        Assert.NotNull(retryAfter);
        Assert.True(int.TryParse(retryAfter, out var seconds) && seconds >= 1, $"expected numeric Retry-After, got '{retryAfter}'");
        var body = await admin.JsonAsync(throttled);
        Assert.Equal("rate_limited", body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task User_management_mutations_share_the_sensitive_rate_limit()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();

        // Invalid payloads fail validation before writing anything but still consume the rate limit budget.
        for (var attempt = 1; attempt <= 20; attempt++)
        {
            var invalid = await admin.PostAsync("/api/users", new { fullName = "Usuário Teste", email = $"user{attempt}@forge.test", password = "Forge@2026!ValidPass", role = "Teacher" });
            await ForgeClient.AssertStatusAsync(invalid, HttpStatusCode.BadRequest, $"user create attempt {attempt}");
        }

        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/users", new { fullName = "Usuário Teste", email = "blocked@forge.test", password = "Forge@2026!ValidPass", role = "Reception" }),
            HttpStatusCode.TooManyRequests, "21st user create attempt");

        // Reset-password uses the same "sensitive" policy partition for this admin and IP.
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync($"/api/users/{Guid.NewGuid()}/reset-password", new { newPassword = "Forge@2026!ResetPass" }),
            HttpStatusCode.TooManyRequests, "reset-password after sensitive limit exhausted");
    }

    [Fact]
    public async Task Removed_payment_gateway_endpoints_are_not_exposed()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var anonymous = new ForgeClient(factory);

        await ForgeClient.AssertStatusAsync(await anonymous.GetAsync("/api/public/pay/nao-existe-token-1234567890"), HttpStatusCode.Unauthorized, "removed public pay page is not reachable anonymously");
        await ForgeClient.AssertStatusAsync(await admin.GetAsync("/api/public/pay/nao-existe-token-1234567890"), HttpStatusCode.NotFound, "removed public pay page");
        await ForgeClient.AssertStatusAsync(await anonymous.PostRawAsync("/api/webhooks/payments/asaas", "{\"id\":\"evt_x\"}"), HttpStatusCode.Unauthorized, "removed Asaas webhook is not reachable anonymously");
        await ForgeClient.AssertStatusAsync(await admin.GetAsync("/api/settings/payments"), HttpStatusCode.NotFound, "removed payment settings endpoint");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{Guid.NewGuid()}/checkout"), HttpStatusCode.NotFound, "removed checkout endpoint");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{Guid.NewGuid()}/sync"), HttpStatusCode.NotFound, "removed sync endpoint");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/payments/{Guid.NewGuid()}/refund"), HttpStatusCode.NotFound, "removed refund endpoint");
    }

    [Fact]
    public async Task Webhook_endpoints_are_rate_limited()
    {
        using var factory = new ForgeApiFactory();
        var provider = new ForgeClient(factory);

        for (var attempt = 1; attempt <= 120; attempt++)
        {
            var response = await provider.PostRawAsync("/api/webhooks/whatsapp", "{\"entry\":[]}");
            await ForgeClient.AssertStatusAsync(response, HttpStatusCode.Unauthorized, $"webhook attempt {attempt}");
        }

        var throttled = await provider.PostRawAsync("/api/webhooks/whatsapp", "{\"entry\":[]}");
        await ForgeClient.AssertStatusAsync(throttled, HttpStatusCode.TooManyRequests, "121st webhook request");
        Assert.NotNull(ForgeClient.HeaderValue(throttled, "Retry-After"));
        Assert.Equal("rate_limited", (await provider.JsonAsync(throttled)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Api_security_headers_are_applied()
    {
        using var factory = new ForgeApiFactory();
        var client = new ForgeClient(factory);

        foreach (var path in new[] { "/health", "/api/students", "/api/auth/session" })
        {
            var response = await client.GetAsync(path);
            Assert.Equal("nosniff", ForgeClient.HeaderValue(response, "X-Content-Type-Options"));
            Assert.Equal("DENY", ForgeClient.HeaderValue(response, "X-Frame-Options"));
            Assert.Equal("strict-origin-when-cross-origin", ForgeClient.HeaderValue(response, "Referrer-Policy"));
            Assert.Contains("camera=()", ForgeClient.HeaderValue(response, "Permissions-Policy") ?? string.Empty);
            Assert.Equal("same-origin", ForgeClient.HeaderValue(response, "Cross-Origin-Opener-Policy"));
            Assert.Equal("no-store", ForgeClient.HeaderValue(response, "Cache-Control"));
            Assert.Equal("no-cache", ForgeClient.HeaderValue(response, "Pragma"));
            var csp = ForgeClient.HeaderValue(response, "Content-Security-Policy") ?? string.Empty;
            Assert.Contains("default-src 'none'", csp);
            Assert.Contains("frame-ancestors 'none'", csp);
            Assert.Null(ForgeClient.HeaderValue(response, "Strict-Transport-Security"));
        }

        var removedPublicPay = await client.GetAsync("/api/public/pay/nao-existe-token-1234567890");
        await ForgeClient.AssertStatusAsync(removedPublicPay, HttpStatusCode.Unauthorized, "removed public pay page");
        Assert.Equal("strict-origin-when-cross-origin", ForgeClient.HeaderValue(removedPublicPay, "Referrer-Policy"));
        Assert.Equal("no-store", ForgeClient.HeaderValue(removedPublicPay, "Cache-Control"));
        Assert.Equal("nosniff", ForgeClient.HeaderValue(removedPublicPay, "X-Content-Type-Options"));
        Assert.Equal("DENY", ForgeClient.HeaderValue(removedPublicPay, "X-Frame-Options"));
        Assert.Contains("default-src 'none'", ForgeClient.HeaderValue(removedPublicPay, "Content-Security-Policy") ?? string.Empty);
    }

    [Fact]
    public async Task Cookie_secure_modes_control_secure_flag_on_auth_and_csrf_cookies()
    {
        // "always" forces Secure on both cookies even when the container itself sees plain HTTP.
        using (var factory = new ForgeApiFactory(new Dictionary<string, string?> { ["COOKIE_SECURE"] = "always" }))
        {
            using var http = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = false,
                BaseAddress = new Uri("http://localhost"),
            });

            var csrfResponse = await http.GetAsync("/api/auth/csrf");
            await ForgeClient.AssertStatusAsync(csrfResponse, HttpStatusCode.OK, "csrf with COOKIE_SECURE=always");
            var csrfCookie = ForgeClient.SetCookies(csrfResponse).Single(c => c.StartsWith("forge_csrf=", StringComparison.Ordinal));
            Assert.Contains("secure", csrfCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", csrfCookie, StringComparison.OrdinalIgnoreCase);
            var token = csrfCookie["forge_csrf=".Length..].Split(';')[0];

            using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { email = ForgeApiFactory.AdminEmail, password = ForgeApiFactory.AdminPassword }, TestJson.Options),
                    Encoding.UTF8,
                    "application/json"),
            };
            loginRequest.Headers.TryAddWithoutValidation("Cookie", $"forge_csrf={token}");
            loginRequest.Headers.TryAddWithoutValidation("X-CSRF-Token", token);
            var loginResponse = await http.SendAsync(loginRequest);
            await ForgeClient.AssertStatusAsync(loginResponse, HttpStatusCode.OK, "login with COOKIE_SECURE=always");
            var authCookie = ForgeClient.SetCookies(loginResponse).Single(c => c.StartsWith("forge_auth=", StringComparison.Ordinal));
            Assert.Contains("secure", authCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", authCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", authCookie, StringComparison.OrdinalIgnoreCase);
        }

        // Default "same-as-request" keeps cookies usable over plain HTTP (local development).
        using (var factory = new ForgeApiFactory())
        {
            var csrfProbe = new ForgeClient(factory);
            var csrfResponse = await csrfProbe.GetAsync("/api/auth/csrf");
            var csrfCookie = ForgeClient.SetCookies(csrfResponse).Single(c => c.StartsWith("forge_csrf=", StringComparison.Ordinal));
            Assert.DoesNotContain("secure", csrfCookie, StringComparison.OrdinalIgnoreCase);

            var loginClient = new ForgeClient(factory);
            var login = await loginClient.LoginAsync(ForgeApiFactory.AdminEmail, ForgeApiFactory.AdminPassword);
            await ForgeClient.AssertStatusAsync(login, HttpStatusCode.OK, "login with same-as-request cookies");
            var authCookie = ForgeClient.SetCookies(login).Single(c => c.StartsWith("forge_auth=", StringComparison.Ordinal));
            Assert.DoesNotContain("secure", authCookie, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Forwarded_headers_are_trusted_only_from_configured_proxies()
    {
        using var factory = new ForgeApiFactory(new Dictionary<string, string?>
        {
            ["TRUSTED_PROXIES"] = "10.0.0.0/8,192.168.0.0/16",
        });

        var trustedClient = new ForgeClient(factory);
        var trustedHeaders = new Dictionary<string, string>
        {
            ["X-Test-Remote-Ip"] = "10.1.2.3",
            ["X-Forwarded-Proto"] = "https",
            ["X-Forwarded-For"] = "203.0.113.9",
        };

        var trustedHealth = await trustedClient.SendAsync(HttpMethod.Get, "/health", null, trustedHeaders);
        await ForgeClient.AssertStatusAsync(trustedHealth, HttpStatusCode.OK, "health through trusted proxy");
        Assert.Equal("max-age=31536000; includeSubDomains", ForgeClient.HeaderValue(trustedHealth, "Strict-Transport-Security"));

        var trustedCsrf = await trustedClient.SendAsync(HttpMethod.Get, "/api/auth/csrf", null, trustedHeaders);
        var trustedCookie = ForgeClient.SetCookies(trustedCsrf).Single(c => c.StartsWith("forge_csrf=", StringComparison.Ordinal));
        Assert.Contains("secure", trustedCookie, StringComparison.OrdinalIgnoreCase);

        var untrustedClient = new ForgeClient(factory);
        var untrustedHeaders = new Dictionary<string, string>
        {
            ["X-Test-Remote-Ip"] = "198.51.100.10",
            ["X-Forwarded-Proto"] = "https",
            ["X-Forwarded-For"] = "203.0.113.9",
        };

        var untrustedHealth = await untrustedClient.SendAsync(HttpMethod.Get, "/health", null, untrustedHeaders);
        await ForgeClient.AssertStatusAsync(untrustedHealth, HttpStatusCode.OK, "health with spoofed headers");
        Assert.Null(ForgeClient.HeaderValue(untrustedHealth, "Strict-Transport-Security"));

        var untrustedCsrf = await untrustedClient.SendAsync(HttpMethod.Get, "/api/auth/csrf", null, untrustedHeaders);
        var untrustedCookie = ForgeClient.SetCookies(untrustedCsrf).Single(c => c.StartsWith("forge_csrf=", StringComparison.Ordinal));
        Assert.DoesNotContain("secure", untrustedCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Oversized_malformed_and_invalid_enum_payloads_return_4xx()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var planId = await TestData.PlanIdAsync(admin);
        var modalityId = await TestData.ModalityIdAsync(admin);

        var oversizedStudent = JsonSerializer.Serialize(new
        {
            fullName = "Aluno Gigante",
            birthDate = (string?)null,
            phone = "+5511987650101",
            email = "gigante@forge.test",
            address = (string?)null,
            guardianName = (string?)null,
            guardianPhone = (string?)null,
            notes = new string('x', 70_000),
            whatsAppOptIn = true,
            status = "Active",
            planId,
            dueDay = 10,
            planStartDate = (string?)null,
            modalities = Array.Empty<object>(),
        }, TestJson.Options);

        var tooLarge = await admin.PostRawAsync("/api/students", oversizedStudent, withCsrf: true);
        await ForgeClient.AssertStatusAsync(tooLarge, HttpStatusCode.RequestEntityTooLarge, "API body above 64 KB");
        Assert.Contains("application/json", tooLarge.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("no-store", ForgeClient.HeaderValue(tooLarge, "Cache-Control"));

        var malformed = await admin.PostRawAsync("/api/students", "{not-json", withCsrf: true);
        await ForgeClient.AssertStatusAsync(malformed, HttpStatusCode.BadRequest, "malformed JSON");
        Assert.Contains("application/json", malformed.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var validShape = $$"""
        {"fullName":"Aluno Enum","birthDate":null,"phone":"+5511987650101","email":"enum@forge.test","address":null,"guardianName":null,"guardianPhone":null,"notes":null,"whatsAppOptIn":true,"status":__STATUS__,"planId":"{{planId}}","dueDay":10,"planStartDate":null,"modalities":[{"modalityId":"{{modalityId}}","graduation":null}]}
        """;
        var invalidEnumText = await admin.PostRawAsync("/api/students", validShape.Replace("__STATUS__", "\"Bogus\""), withCsrf: true);
        await ForgeClient.AssertStatusAsync(invalidEnumText, HttpStatusCode.BadRequest, "invalid enum string");
        var invalidEnumNumber = await admin.PostRawAsync("/api/students", validShape.Replace("__STATUS__", "77"), withCsrf: true);
        await ForgeClient.AssertStatusAsync(invalidEnumNumber, HttpStatusCode.BadRequest, "invalid enum number");

        var provider = new ForgeClient(factory);
        var bigWhatsApp = "{\"pad\":\"" + new string('x', 600_000) + "\"}";
        var whatsAppTooLarge = await provider.PostRawAsync("/api/webhooks/whatsapp", bigWhatsApp);
        await ForgeClient.AssertStatusAsync(whatsAppTooLarge, HttpStatusCode.RequestEntityTooLarge, "WhatsApp payload above 512 KB");
    }

    [Fact]
    public async Task Validation_limits_are_enforced_across_endpoints()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var planId = await TestData.PlanIdAsync(admin);
        var modalityId = await TestData.ModalityIdAsync(admin);

        object StudentPayload(
            string? notes = null,
            string? address = null,
            string? guardianName = null,
            string? birthDate = null,
            string? planStartDate = null,
            string? graduation = null,
            string? email = "validacao@forge.test",
            string fullName = "Aluno Validação") => new
        {
            fullName,
            birthDate,
            phone = "+5511987650111",
            email,
            address,
            guardianName,
            guardianPhone = (string?)null,
            notes,
            whatsAppOptIn = true,
            status = "Active",
            planId,
            dueDay = 10,
            planStartDate,
            modalities = new[] { new { modalityId, graduation } },
        };

        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/students", StudentPayload(notes: new string('n', 2001))), HttpStatusCode.BadRequest, "notes too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/students", StudentPayload(address: new string('a', 241))), HttpStatusCode.BadRequest, "address too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/students", StudentPayload(guardianName: new string('g', 161))), HttpStatusCode.BadRequest, "guardian name too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/students", StudentPayload(graduation: new string('h', 81))), HttpStatusCode.BadRequest, "graduation too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/students", StudentPayload(fullName: new string('f', 161))), HttpStatusCode.BadRequest, "full name too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/students", StudentPayload(email: new string('e', 150) + "@forge.test")), HttpStatusCode.BadRequest, "student email too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/students", StudentPayload(birthDate: "2026-06-11")), HttpStatusCode.BadRequest, "birth date in the future");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/students", StudentPayload(birthDate: "1899-12-31")), HttpStatusCode.BadRequest, "birth date too old");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/students", StudentPayload(planStartDate: "2028-06-11")), HttpStatusCode.BadRequest, "plan start too far in the future");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/students", StudentPayload(planStartDate: "1999-12-31")), HttpStatusCode.BadRequest, "plan start too old");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/students", StudentPayload(birthDate: "2000-01-01", planStartDate: "2026-06-01")),
            HttpStatusCode.Created, "valid student within date limits");

        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/plans", new { name = "Plano Longo", description = new string('d', 501), monthlyPrice = 99.90m, isActive = true }), HttpStatusCode.BadRequest, "plan description too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/plans", new { name = "Plano Caro", monthlyPrice = 50_000.01m, isActive = true }), HttpStatusCode.BadRequest, "plan price too high");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/plans", new { name = "Plano Centavos", monthlyPrice = 10.001m, isActive = true }), HttpStatusCode.BadRequest, "plan price scale");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/instructors", new { name = new string('i', 161), isActive = true }), HttpStatusCode.BadRequest, "instructor name too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/instructors", new { name = "Instrutor Ok", phone = new string('9', 41), isActive = true }), HttpStatusCode.BadRequest, "instructor phone too long");

        object ClassPayload(string? room = null, string? notes = null) => new
        {
            name = "Turma Validação",
            modalityId,
            instructorId = (Guid?)null,
            capacity = 10,
            room,
            notes,
            isActive = true,
            schedules = new[] { new { dayOfWeek = 3, startTime = "19:00", endTime = "20:00" } },
        };
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/classes", ClassPayload(room: new string('r', 81))), HttpStatusCode.BadRequest, "class room too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/classes", ClassPayload(notes: new string('o', 2001))), HttpStatusCode.BadRequest, "class notes too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/classes", ClassPayload(room: "Sala 1")), HttpStatusCode.Created, "valid class");

        object GymPayload(string? legalName = null, string? state = "sp") => new
        {
            name = "Forge",
            legalName,
            document = (string?)null,
            phone = (string?)null,
            email = (string?)null,
            address = (string?)null,
            city = (string?)null,
            state,
            zipCode = (string?)null,
            defaultDueDay = 10,
        };
        await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/gym", GymPayload(legalName: new string('l', 161))), HttpStatusCode.BadRequest, "gym legal name too long");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/gym", GymPayload(state: "São Paulo")), HttpStatusCode.BadRequest, "gym state must be UF");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/gym", GymPayload(legalName: "Forge Ltda", state: "sp")), HttpStatusCode.OK, "valid gym settings");

        var (_, _, invoiceId) = await TestData.CreateStudentWithInvoiceAsync(
            admin, "Aluno Pagamento", "+5511987650122", "pagamento@forge.test", dueDay: 10, optIn: true, referenceMonth: TestData.DefaultReferenceMonth, planId: planId, modalityId: modalityId);
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { paidDate = "2026-06-10", notes = (string?)null }), HttpStatusCode.BadRequest, "payment without method");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = new string('p', 501) }), HttpStatusCode.BadRequest, "payment notes too long");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-12", notes = (string?)null }), HttpStatusCode.BadRequest, "payment date too far in the future");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "1999-12-31", notes = (string?)null }), HttpStatusCode.BadRequest, "payment date too old");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/invoices/{invoiceId}/pay", new { method = "Cash", paidDate = "2026-06-10", notes = "Pagamento válido" }), HttpStatusCode.OK, "valid manual payment");
    }

    [Fact]
    public async Task Xss_and_sqli_payloads_are_stored_verbatim_and_search_is_parameterized()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var planId = await TestData.PlanIdAsync(admin);
        var modalityId = await TestData.ModalityIdAsync(admin);

        const string xssName = "<img src=x onerror=alert(1)>";
        const string xssAddress = "<script>alert(\"x\")</script>";
        const string sqliNotes = "'); DROP TABLE \"Students\"; --";
        const string xssGraduation = "<b>Faixa</b>";

        var created = await admin.PostAsync("/api/students", new
        {
            fullName = xssName,
            birthDate = (string?)null,
            phone = "+5511987650131",
            email = "xss@forge.test",
            address = xssAddress,
            guardianName = "<svg onload=alert(2)>",
            guardianPhone = (string?)null,
            notes = sqliNotes,
            whatsAppOptIn = true,
            status = "Active",
            planId,
            dueDay = 10,
            planStartDate = (string?)null,
            modalities = new[] { new { modalityId, graduation = xssGraduation } },
        });
        await ForgeClient.AssertStatusAsync(created, HttpStatusCode.Created, "create student with markup-like text");
        var student = await admin.JsonAsync(created);
        var studentId = student.GetProperty("id").GetGuid();
        Assert.Equal(xssName, student.GetProperty("fullName").GetString());
        Assert.Equal(xssAddress, student.GetProperty("address").GetString());
        Assert.Equal(sqliNotes, student.GetProperty("notes").GetString());
        Assert.Equal(xssGraduation, student.GetProperty("modalities")[0].GetProperty("graduation").GetString());

        await TestData.CreateStudentAsync(admin, "Aluno Seguro", "+5511987650132", "seguro@forge.test", planId, modalityId);

        var injection = await admin.GetAsync("/api/students?search=" + Uri.EscapeDataString("' OR 1=1 --"));
        await ForgeClient.AssertStatusAsync(injection, HttpStatusCode.OK, "search with SQL-like payload");
        var injectionJson = await admin.JsonAsync(injection);
        Assert.Equal(0, injectionJson.GetProperty("total").GetInt32());
        Assert.Equal(0, injectionJson.GetProperty("items").GetArrayLength());

        var byMarkup = await admin.GetAsync("/api/students?search=" + Uri.EscapeDataString("<img src=x"));
        await ForgeClient.AssertStatusAsync(byMarkup, HttpStatusCode.OK, "search by markup text");
        var byMarkupJson = await admin.JsonAsync(byMarkup);
        Assert.Equal(1, byMarkupJson.GetProperty("total").GetInt32());
        Assert.Equal(xssName, byMarkupJson.GetProperty("items")[0].GetProperty("fullName").GetString());

        var detail = await admin.JsonAsync(await admin.GetAsync($"/api/students/{studentId}"));
        Assert.Equal(sqliNotes, detail.GetProperty("notes").GetString());

        var all = await admin.JsonAsync(await admin.GetAsync("/api/students?pageSize=50"));
        Assert.True(all.GetProperty("total").GetInt32() >= 2, "student table must remain intact after SQL-like payloads");
    }

    [Fact]
    public async Task Csrf_origin_referer_and_missing_token_are_rejected()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();

        var evilOrigin = await admin.PostAsync(
            "/api/plans",
            new { name = "Plano Origem Hostil", monthlyPrice = 50m, isActive = true },
            new Dictionary<string, string> { ["Origin"] = "https://evil.example" });
        await ForgeClient.AssertStatusAsync(evilOrigin, HttpStatusCode.Forbidden, "POST with foreign Origin");
        Assert.Contains("Origem", await evilOrigin.Content.ReadAsStringAsync());

        var evilReferer = await admin.PostAsync(
            "/api/plans",
            new { name = "Plano Referer Hostil", monthlyPrice = 50m, isActive = true },
            new Dictionary<string, string> { ["Referer"] = "https://evil.example/ataque" });
        await ForgeClient.AssertStatusAsync(evilReferer, HttpStatusCode.Forbidden, "POST with foreign Referer");

        var nullOrigin = await admin.PostAsync(
            "/api/plans",
            new { name = "Plano Origem Nula", monthlyPrice = 50m, isActive = true },
            new Dictionary<string, string> { ["Origin"] = "null" });
        await ForgeClient.AssertStatusAsync(nullOrigin, HttpStatusCode.Forbidden, "POST with null Origin");

        var plansBefore = await admin.JsonAsync(await admin.GetAsync("/api/plans"));
        Assert.DoesNotContain(plansBefore.EnumerateArray(), p => p.GetProperty("name").GetString()!.Contains("Hostil") || p.GetProperty("name").GetString()!.Contains("Nula"));

        var sameOrigin = await admin.PostAsync(
            "/api/plans",
            new { name = "Plano Origem Valida", monthlyPrice = 50m, isActive = true },
            new Dictionary<string, string> { ["Origin"] = "http://localhost" });
        await ForgeClient.AssertStatusAsync(sameOrigin, HttpStatusCode.Created, "POST with matching Origin");

        var sameReferer = await admin.PostAsync(
            "/api/plans",
            new { name = "Plano Referer Valido", monthlyPrice = 50m, isActive = true },
            new Dictionary<string, string> { ["Referer"] = "http://localhost/alunos" });
        await ForgeClient.AssertStatusAsync(sameReferer, HttpStatusCode.Created, "POST with matching Referer");

        // Missing CSRF header on representative mutating routes.
        var modalityId = await TestData.ModalityIdAsync(admin);
        var student = await TestData.CreateStudentAsync(admin, "Aluno CSRF", "+5511987650141", "csrf@forge.test", await TestData.PlanIdAsync(admin), modalityId);
        var studentId = student.GetProperty("id").GetGuid();

        admin.IncludeCsrf = false;
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/plans", new { name = "Sem CSRF", monthlyPrice = 10m, isActive = true }), HttpStatusCode.Forbidden, "POST plan without CSRF");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/gym", new { name = "Forge Hack", defaultDueDay = 10 }), HttpStatusCode.Forbidden, "PUT settings without CSRF");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync("/api/settings/billing", new { pixKeyType = "cpf", pixKey = "12345678909", pixHolderName = "Forge Hack", pixCity = "São Paulo" }), HttpStatusCode.Forbidden, "PUT billing settings without CSRF");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/students/{studentId}/whatsapp-charge"), HttpStatusCode.Forbidden, "whatsapp charge without CSRF");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/auth/change-password", new { currentPassword = ForgeApiFactory.AdminPassword, newPassword = "NewForge@Test2026!Admin" }), HttpStatusCode.Forbidden, "change-password without CSRF");
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/students/{studentId}"), HttpStatusCode.Forbidden, "DELETE student without CSRF");
        admin.IncludeCsrf = true;

        await ForgeClient.AssertStatusAsync(await admin.GetAsync($"/api/students/{studentId}"), HttpStatusCode.OK, "student still exists after CSRF-blocked DELETE");
        await ForgeClient.AssertStatusAsync(await admin.GetAsync("/api/settings/gym"), HttpStatusCode.OK, "settings readable after CSRF-blocked PUT");
        var gym = await admin.JsonAsync(await admin.GetAsync("/api/settings/gym"));
        Assert.NotEqual("Forge Hack", gym.GetProperty("name").GetString());
        var billing = await admin.JsonAsync(await admin.GetAsync("/api/settings/billing"));
        Assert.False(billing.GetProperty("configured").GetBoolean());
    }

    [Fact]
    public async Task Failed_and_locked_logins_are_audited()
    {
        using var factory = new ForgeApiFactory();
        var client = new ForgeClient(factory);

        await ForgeClient.AssertStatusAsync(await client.LoginAsync("desconhecido@forge.test", "Wrong@Password2026!"), HttpStatusCode.Unauthorized, "unknown user login");

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await ForgeClient.AssertStatusAsync(
                await client.LoginAsync(ForgeApiFactory.AdminEmail, "Wrong@Password2026!"),
                HttpStatusCode.Unauthorized, $"wrong password attempt {attempt}");
        }

        await ForgeClient.AssertStatusAsync(
            await client.LoginAsync(ForgeApiFactory.AdminEmail, "Wrong@Password2026!"),
            HttpStatusCode.Locked, "fifth wrong password locks the account");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logs = await db.AuditLogs.AsNoTracking().ToListAsync();

        var failed = logs.Where(l => l.Action == "auth.login_failed").ToList();
        var locked = logs.Where(l => l.Action == "auth.login_locked").ToList();
        Assert.Equal(5, failed.Count);
        Assert.Single(locked);
        Assert.Contains(failed, l => l.EntityId == "desconhecido@forge.test" && l.Details.Contains("unknown_user"));
        Assert.Contains(failed, l => l.Details.Contains("invalid_password") && l.EntityType == "User");
        Assert.Contains(locked, l => l.Details.Contains(ForgeApiFactory.AdminEmail));
        Assert.DoesNotContain(failed, l => l.Details.Contains("Wrong@Password2026!"));
    }
}
