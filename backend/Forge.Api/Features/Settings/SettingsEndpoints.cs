using System.Globalization;
using System.Text.RegularExpressions;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Forge.Api.Integrations.WhatsApp;
using Forge.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Features.Settings;

public sealed record GymSettingsRequest(
    string Name,
    string? LegalName,
    string? Document,
    string? Phone,
    string? Email,
    string? Address,
    string? City,
    string? State,
    string? ZipCode,
    int DefaultDueDay);

public sealed record UpdateWhatsAppSettingsRequest(
    bool Enabled,
    string TemplateName,
    string TemplateLanguage,
    List<int>? ReminderDays,
    int MaxRemindersPerInvoice,
    string SendWindowStart,
    string SendWindowEnd,
    bool SendWeekdaysOnly);

public sealed record BillingSettingsRequest(
    string? PixKeyType,
    string? PixKey,
    string? PixHolderName,
    string? PixCity);

public static partial class SettingsEndpoints
{
    [GeneratedRegex("^[a-z0-9_]{1,120}$")]
    private static partial Regex TemplateNamePattern();

    [GeneratedRegex("^[a-z]{2}(_[A-Z]{2})?$")]
    private static partial Regex LanguagePattern();

    public static IEndpointRouteBuilder MapSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var settings = app.MapGroup("/api/settings").WithTags("Configurações").RequireAuthorization("AdminOnly");

        settings.MapGet("/gym", async (AppDbContext db) =>
        {
            var gym = await db.GymSettings.AsNoTracking().FirstAsync();
            return Results.Ok(gym);
        });

        settings.MapPut("/gym", async (GymSettingsRequest request, AppDbContext db, AuditService audit, IAppClock clock) =>
        {
            var name = Input.Clean(request.Name);
            if (name is null || name.Length < 2 || name.Length > 120)
            {
                return ApiResults.BadRequest("Informe o nome da academia entre 2 e 120 caracteres.");
            }

            var email = Input.Clean(request.Email);
            if (email is not null && (!Input.IsValidEmail(email) || email.Length > 254))
            {
                return ApiResults.BadRequest("Informe um e-mail válido ou deixe em branco.");
            }

            if (request.DefaultDueDay is < 1 or > 31)
            {
                return ApiResults.BadRequest("O dia de vencimento padrão deve estar entre 1 e 31.");
            }

            var state = Input.Clean(request.State)?.ToUpperInvariant();
            if (Input.Clean(request.LegalName) is { Length: > 160 } ||
                Input.Clean(request.Document) is { Length: > 32 } ||
                Input.Clean(request.Phone) is { Length: > 40 } ||
                Input.Clean(request.Address) is { Length: > 240 } ||
                Input.Clean(request.City) is { Length: > 120 } ||
                (state is not null && (state.Length != 2 || !state.All(char.IsLetter))) ||
                Input.Clean(request.ZipCode) is { Length: > 16 })
            {
                return ApiResults.BadRequest("Verifique os dados da academia: algum campo excedeu o tamanho máximo.");
            }

            var gym = await db.GymSettings.FirstAsync();
            gym.Name = name;
            gym.LegalName = Input.Clean(request.LegalName);
            gym.Document = Input.Clean(request.Document);
            gym.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : Input.NormalizePhone(request.Phone) ?? Input.Clean(request.Phone);
            gym.Email = email;
            gym.Address = Input.Clean(request.Address);
            gym.City = Input.Clean(request.City);
            gym.State = state;
            gym.ZipCode = Input.Clean(request.ZipCode);
            gym.DefaultDueDay = request.DefaultDueDay;
            gym.UpdatedAt = clock.UtcNow;
            audit.Add(db, "settings.gym_update", "GymSettings", 1);
            await db.SaveChangesAsync();
            return Results.Ok(gym);
        });

        settings.MapGet("/billing", async (AppDbContext db) =>
        {
            var gym = await db.GymSettings.AsNoTracking().FirstAsync();
            return Results.Ok(ToBillingDto(gym));
        });

        settings.MapPut("/billing", async (
            BillingSettingsRequest request,
            AppDbContext db,
            AuditService audit,
            IAppClock clock) =>
        {
            var rawType = Input.Clean(request.PixKeyType)?.ToLowerInvariant();
            var rawKey = Input.Clean(request.PixKey);
            var holder = Input.Clean(request.PixHolderName);
            var city = Input.Clean(request.PixCity);

            var hasAnyValue = rawType is not null || rawKey is not null || holder is not null || city is not null;
            var gym = await db.GymSettings.FirstAsync();

            if (!hasAnyValue)
            {
                gym.PixKeyType = null;
                gym.PixKey = null;
                gym.PixHolderName = null;
                gym.PixCity = null;
                gym.UpdatedAt = clock.UtcNow;
                audit.Add(db, "settings.billing_update", "GymSettings", 1, new { pixConfigured = false });
                await db.SaveChangesAsync();
                return Results.Ok(ToBillingDto(gym));
            }

            if (rawType is null || !PixService.IsValidKeyType(rawType))
            {
                return ApiResults.BadRequest("Selecione um tipo de chave Pix válido.");
            }

            var normalizedKey = PixService.NormalizeKey(rawType, rawKey);
            if (normalizedKey is null)
            {
                return ApiResults.BadRequest("Informe uma chave Pix válida para o tipo selecionado.");
            }

            if (holder is null || holder.Length > 60 || PixService.NormalizeEmvText(holder, 25).Length == 0)
            {
                return ApiResults.BadRequest("Informe o nome do recebedor com até 60 caracteres.");
            }

            if (city is null || city.Length > 40 || PixService.NormalizeEmvText(city, 15).Length == 0)
            {
                return ApiResults.BadRequest("Informe a cidade do recebedor com até 40 caracteres.");
            }

            gym.PixKeyType = rawType;
            gym.PixKey = normalizedKey;
            gym.PixHolderName = holder;
            gym.PixCity = city;
            gym.UpdatedAt = clock.UtcNow;
            audit.Add(db, "settings.billing_update", "GymSettings", 1, new { pixKeyType = rawType, pixConfigured = true });
            await db.SaveChangesAsync();
            return Results.Ok(ToBillingDto(gym));
        });

        settings.MapGet("/whatsapp", async (
            AppDbContext db,
            WhatsAppService whatsApp,
            WhatsAppOptions whatsAppOptions) =>
        {
            var current = await whatsApp.GetSettingsAsync();
            var gym = await db.GymSettings.AsNoTracking().FirstOrDefaultAsync();
            return Results.Ok(ToWhatsAppDto(current, whatsAppOptions, PixService.IsConfigured(gym)));
        });

        settings.MapPut("/whatsapp", async (
            UpdateWhatsAppSettingsRequest request,
            AppDbContext db,
            WhatsAppService whatsApp,
            WhatsAppOptions whatsAppOptions,
            AuditService audit,
            IAppClock clock) =>
        {
            var templateName = Input.Clean(request.TemplateName)?.ToLowerInvariant();
            if (templateName is null || !TemplateNamePattern().IsMatch(templateName))
            {
                return ApiResults.BadRequest("Nome do template inválido. Use apenas letras minúsculas, números e sublinhado.");
            }

            var language = Input.Clean(request.TemplateLanguage);
            if (language is null || !LanguagePattern().IsMatch(language))
            {
                return ApiResults.BadRequest("Idioma do template inválido. Exemplo: pt_BR.");
            }

            var days = (request.ReminderDays ?? []).Distinct().Order().ToList();
            if (days.Count == 0 || days.Any(d => d is < 1 or > 365) || days.Count > 10)
            {
                return ApiResults.BadRequest("Informe de 1 a 10 dias de atraso, entre 1 e 365.");
            }

            if (request.MaxRemindersPerInvoice is < 1 or > 10)
            {
                return ApiResults.BadRequest("O limite de lembretes por mensalidade deve estar entre 1 e 10.");
            }

            if (!TimeOnly.TryParseExact(request.SendWindowStart, new[] { "HH:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                !TimeOnly.TryParseExact(request.SendWindowEnd, new[] { "HH:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
            {
                return ApiResults.BadRequest("Informe uma janela de envio válida, no formato HH:mm.");
            }

            if (start >= end)
            {
                return ApiResults.BadRequest("O fim da janela de envio deve ser depois do início.");
            }

            var current = await whatsApp.GetSettingsAsync();
            current.Enabled = request.Enabled;
            current.TemplateName = templateName;
            current.TemplateLanguage = language;
            current.ReminderDays = string.Join(',', days);
            current.MaxRemindersPerInvoice = request.MaxRemindersPerInvoice;
            current.SendWindowStart = start;
            current.SendWindowEnd = end;
            current.SendWeekdaysOnly = request.SendWeekdaysOnly;
            current.UpdatedAt = clock.UtcNow;
            audit.Add(db, "settings.whatsapp_update", "WhatsAppSettings", 1, new { current.Enabled, current.TemplateName, days, current.MaxRemindersPerInvoice });
            await db.SaveChangesAsync();
            var gym = await db.GymSettings.AsNoTracking().FirstOrDefaultAsync();
            return Results.Ok(ToWhatsAppDto(current, whatsAppOptions, PixService.IsConfigured(gym)));
        });

        settings.MapPost("/whatsapp/test", async (IWhatsAppGateway gateway) =>
        {
            var result = await gateway.TestConnectionAsync(CancellationToken.None);
            return Results.Ok(result);
        });

        var auditGroup = app.MapGroup("/api/audit").WithTags("Auditoria").RequireAuthorization("AdminOnly");
        auditGroup.MapGet("", async (AppDbContext db, int? limit) =>
        {
            var take = Math.Clamp(limit ?? 50, 1, 200);
            var logs = await db.AuditLogs.AsNoTracking()
                .OrderByDescending(a => a.Timestamp)
                .Take(take)
                .Select(a => new
                {
                    a.Id,
                    a.UserName,
                    a.Action,
                    a.EntityType,
                    a.EntityId,
                    a.Timestamp,
                    a.IpAddress,
                })
                .ToListAsync();
            return Results.Ok(logs);
        });

        return app;
    }

    private static object ToWhatsAppDto(
        WhatsAppSettings settings,
        WhatsAppOptions whatsAppOptions,
        bool pixConfigured)
    {
        return new
        {
            enabled = settings.Enabled,
            templateName = settings.TemplateName,
            templateLanguage = settings.TemplateLanguage,
            reminderDays = Input.ParseReminderDays(settings.ReminderDays).ToList(),
            maxRemindersPerInvoice = settings.MaxRemindersPerInvoice,
            sendWindowStart = settings.SendWindowStart.ToString("HH:mm", CultureInfo.InvariantCulture),
            sendWindowEnd = settings.SendWindowEnd.ToString("HH:mm", CultureInfo.InvariantCulture),
            sendWeekdaysOnly = settings.SendWeekdaysOnly,
            updatedAt = settings.UpdatedAt,
            integrationConfigured = whatsAppOptions.IsConfigured,
            pixConfigured,
        };
    }

    private static object ToBillingDto(GymSettings gym)
    {
        var configured = PixService.IsConfigured(gym);
        object? preview = null;
        if (configured)
        {
            try
            {
                var pixService = new PixService();
                var payload = pixService.BuildPayload(gym, null, "FORGEPREVIEW");
                preview = new
                {
                    payload,
                    qrCodeDataUrl = pixService.ToDataUrl(payload),
                };
            }
            catch (InvalidOperationException)
            {
                preview = null;
            }
        }

        return new
        {
            pixKeyType = gym.PixKeyType,
            pixKey = gym.PixKey,
            pixHolderName = gym.PixHolderName,
            pixCity = gym.PixCity,
            configured,
            preview,
        };
    }
}
