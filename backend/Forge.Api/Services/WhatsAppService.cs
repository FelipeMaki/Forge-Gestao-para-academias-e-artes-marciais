using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Forge.Api.Data;
using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Forge.Api.Integrations.WhatsApp;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Services;

public sealed class WhatsAppService(
    AppDbContext db,
    IWhatsAppGateway whatsAppGateway,
    PixService pixService,
    WhatsAppOptions whatsAppOptions,
    IAppClock clock,
    AuditService audit,
    ILogger<WhatsAppService> logger)
{
    private static readonly string[] OptOutKeywords = ["sair", "parar", "cancelar", "stop", "descadastrar"];
    private static readonly int[] BackoffMinutes = [1, 5, 15, 60, 240];

    public async Task<WhatsAppSettings> GetSettingsAsync(CancellationToken ct = default)
    {
        var settings = await db.WhatsAppSettings.FirstOrDefaultAsync(ct);
        if (settings is null)
        {
            settings = new WhatsAppSettings
            {
                Id = 1,
                TemplateName = whatsAppOptions.DefaultTemplateName,
                TemplateLanguage = whatsAppOptions.DefaultTemplateLanguage,
                Enabled = false,
            };
            db.WhatsAppSettings.Add(settings);
            await db.SaveChangesAsync(ct);
        }

        return settings;
    }

    public async Task<int> EnqueueAutomaticRemindersAsync(CancellationToken ct = default)
    {
        var settings = await GetSettingsAsync(ct);
        if (!settings.Enabled || !whatsAppGateway.IsConfigured)
        {
            return 0;
        }

        var gym = await db.GymSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (!PixService.IsConfigured(gym))
        {
            return 0;
        }

        if (!IsWithinSendWindow(settings))
        {
            return 0;
        }

        var reminderDays = Input.ParseReminderDays(settings.ReminderDays).ToHashSet();
        if (reminderDays.Count == 0)
        {
            return 0;
        }

        var today = clock.Today;
        var candidates = await db.Invoices
            .Include(i => i.Student)
            .Where(i => i.Status == InvoiceStatus.Pending && i.DueDate < today &&
                        i.Student.Status == StudentStatus.Active && i.Student.WhatsAppOptIn)
            .OrderBy(i => i.DueDate)
            .Take(200)
            .ToListAsync(ct);

        var queued = 0;
        foreach (var invoice in candidates)
        {
            var daysOverdue = today.DayNumber - invoice.DueDate.DayNumber;
            if (!reminderDays.Contains(daysOverdue))
            {
                continue;
            }

            var dedupeKey = $"{invoice.Id:N}:{daysOverdue}:{settings.TemplateName}";
            if (await db.WhatsAppMessages.AnyAsync(m => m.DedupeKey == dedupeKey, ct))
            {
                continue;
            }

            var reminderCount = await db.WhatsAppMessages.CountAsync(
                m => m.InvoiceId == invoice.Id &&
                     m.Trigger == WhatsAppTrigger.Automatic &&
                     m.Status != WhatsAppMessageStatus.Cancelled &&
                     m.Status != WhatsAppMessageStatus.Failed, ct);
            if (reminderCount >= settings.MaxRemindersPerInvoice)
            {
                continue;
            }

            db.WhatsAppMessages.Add(new WhatsAppMessage
            {
                StudentId = invoice.StudentId,
                InvoiceId = invoice.Id,
                Phone = invoice.Student.Phone,
                TemplateName = settings.TemplateName,
                TemplateLanguage = settings.TemplateLanguage,
                Trigger = WhatsAppTrigger.Automatic,
                Status = WhatsAppMessageStatus.Queued,
                DedupeKey = dedupeKey,
                NextAttemptAt = clock.UtcNow,
                CreatedAt = clock.UtcNow,
            });
            audit.AddSystem(db, "whatsapp.reminder_queued", "Invoice", invoice.Id, new { daysOverdue });

            try
            {
                await db.SaveChangesAsync(ct);
                queued++;
            }
            catch (DbUpdateException ex)
            {
                logger.LogWarning(ex, "Lembrete duplicado evitado para a fatura {InvoiceId}.", invoice.Id);
                db.ChangeTracker.Clear();
            }
        }

        return queued;
    }

    public async Task<WhatsAppMessage> QueueManualReminderAsync(
        Invoice invoice,
        Student student,
        Guid? userId,
        CancellationToken ct = default)
    {
        if (invoice.Status != InvoiceStatus.Pending)
        {
            throw new BillingException("Somente mensalidades pendentes podem receber lembrete.");
        }

        if (student.Status != StudentStatus.Active)
        {
            throw new BillingException("Alunos inativos não recebem lembretes.");
        }

        if (!student.WhatsAppOptIn)
        {
            throw new BillingException("O aluno não autorizou o recebimento de mensagens pelo WhatsApp.");
        }

        if (!whatsAppGateway.IsConfigured)
        {
            throw new BillingException("A integração de WhatsApp ainda não está configurada.");
        }

        var gym = await db.GymSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (!PixService.IsConfigured(gym))
        {
            throw new BillingException("Configure a chave Pix da academia em Configurações → Cobrança antes de enviar cobranças.");
        }

        var settings = await GetSettingsAsync(ct);
        var message = new WhatsAppMessage
        {
            StudentId = student.Id,
            InvoiceId = invoice.Id,
            Phone = student.Phone,
            TemplateName = settings.TemplateName,
            TemplateLanguage = settings.TemplateLanguage,
            Trigger = WhatsAppTrigger.Manual,
            Status = WhatsAppMessageStatus.Queued,
            NextAttemptAt = clock.UtcNow,
            CreatedAt = clock.UtcNow,
            CreatedByUserId = userId,
        };
        db.WhatsAppMessages.Add(message);
        audit.Add(db, "whatsapp.manual_queued", "Invoice", invoice.Id, new { messageId = message.Id });
        await db.SaveChangesAsync(ct);
        return message;
    }

    public async Task<WhatsAppMessage> SendQueuedMessageAsync(Guid messageId, CancellationToken ct = default)
    {
        var message = await db.WhatsAppMessages
            .Include(m => m.Student)
            .Include(m => m.Invoice)
            .FirstOrDefaultAsync(m => m.Id == messageId, ct)
            ?? throw new BillingException("Mensagem de WhatsApp não encontrada.");
        var settings = await GetSettingsAsync(ct);
        await ProcessMessageAsync(message, settings, ct);
        return message;
    }

    public async Task<int> ProcessQueueAsync(CancellationToken ct = default)
    {
        if (!whatsAppGateway.IsConfigured)
        {
            return 0;
        }

        var now = clock.UtcNow;
        var settings = await GetSettingsAsync(ct);
        var messages = await db.WhatsAppMessages
            .Include(m => m.Student)
            .Include(m => m.Invoice)
            .Where(m => m.Status == WhatsAppMessageStatus.Queued && (m.NextAttemptAt == null || m.NextAttemptAt <= now))
            .OrderBy(m => m.CreatedAt)
            .Take(10)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var message in messages)
        {
            if (await ProcessMessageAsync(message, settings, ct))
            {
                sent++;
            }
        }

        return sent;
    }

    public bool IsWithinSendWindow(WhatsAppSettings settings)
    {
        var today = clock.Today;
        if (settings.SendWeekdaysOnly && today.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            return false;
        }

        var time = clock.TimeOfDay;
        return time >= settings.SendWindowStart && time < settings.SendWindowEnd;
    }

    public bool IsValidSignature(string rawBody, string? signatureHeader)
    {
        if (string.IsNullOrWhiteSpace(whatsAppOptions.AppSecret) || string.IsNullOrWhiteSpace(signatureHeader) ||
            !signatureHeader.StartsWith("sha256=", StringComparison.Ordinal))
        {
            return false;
        }

        var provided = signatureHeader["sha256=".Length..];
        var expected = Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(whatsAppOptions.AppSecret),
            Encoding.UTF8.GetBytes(rawBody))).ToLowerInvariant();
        var a = Encoding.UTF8.GetBytes(expected);
        var b = Encoding.UTF8.GetBytes(provided.ToLowerInvariant());
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public async Task<bool> HandleMetaWebhookAsync(string rawBody, string? signatureHeader, CancellationToken ct = default)
    {
        if (!IsValidSignature(rawBody, signatureHeader))
        {
            throw new UnauthorizedAccessException("Assinatura do webhook do WhatsApp inválida.");
        }

        var eventId = ComputeSha256(rawBody);
        if (await db.ProcessedWebhookEvents.AnyAsync(e => e.Provider == "WhatsApp" && e.EventId == eventId, ct))
        {
            return true;
        }

        using var document = JsonDocument.Parse(rawBody);
        var root = document.RootElement;
        var now = clock.UtcNow;
        var summary = new List<object>();

        if (root.TryGetProperty("entry", out var entries) && entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in entries.EnumerateArray())
            {
                if (!entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var change in changes.EnumerateArray())
                {
                    if (!change.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (value.TryGetProperty("statuses", out var statuses) && statuses.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var statusElement in statuses.EnumerateArray())
                        {
                            var wamid = GetString(statusElement, "id");
                            var status = GetString(statusElement, "status")?.ToLowerInvariant();
                            if (string.IsNullOrWhiteSpace(wamid) || string.IsNullOrWhiteSpace(status))
                            {
                                continue;
                            }

                            var timestamp = ParseTimestamp(statusElement);
                            var error = ExtractStatusError(statusElement);
                            await ApplyMessageStatusAsync(wamid, status, timestamp, error, ct);
                            summary.Add(new { type = "status", id = wamid, status });
                        }
                    }

                    if (value.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var incoming in messages.EnumerateArray())
                        {
                            var from = GetString(incoming, "from");
                            var type = GetString(incoming, "type");
                            var text = ExtractInboundText(incoming);
                            var normalized = text is null ? null : RemoveDiacritics(text).Trim().ToLowerInvariant();
                            summary.Add(new { type = "inbound", from, messageType = type, optOut = normalized is not null && OptOutKeywords.Contains(normalized) });

                            if (from is not null && normalized is not null && OptOutKeywords.Contains(normalized))
                            {
                                await ApplyOptOutAsync(from, ct);
                            }
                        }
                    }
                }
            }
        }

        db.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent
        {
            Provider = "WhatsApp",
            EventId = eventId,
            EventType = "messages",
            Payload = JsonSerializer.Serialize(summary),
            ReceivedAt = now,
            ProcessedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Evento de webhook WhatsApp duplicado.");
            return true;
        }

        return true;
    }

    private async Task<bool> ProcessMessageAsync(WhatsAppMessage message, WhatsAppSettings settings, CancellationToken ct)
    {
        if (message.Status != WhatsAppMessageStatus.Queued)
        {
            return false;
        }

        if (message.Invoice is null || message.Invoice.Status != InvoiceStatus.Pending)
        {
            message.Status = WhatsAppMessageStatus.Cancelled;
            message.CancelledAt = clock.UtcNow;
            message.ErrorMessage = "Mensalidade não está mais pendente.";
            await db.SaveChangesAsync(ct);
            return false;
        }

        if (message.Trigger == WhatsAppTrigger.Automatic && !IsWithinSendWindow(settings))
        {
            return false;
        }

        if (!message.Student.WhatsAppOptIn || message.Student.Status != StudentStatus.Active)
        {
            message.Status = WhatsAppMessageStatus.Cancelled;
            message.CancelledAt = clock.UtcNow;
            message.ErrorMessage = "Aluno sem consentimento ou inativo.";
            await db.SaveChangesAsync(ct);
            return false;
        }

        try
        {
            var gym = await db.GymSettings.AsNoTracking().FirstOrDefaultAsync(ct);
            if (gym is null || !PixService.IsConfigured(gym))
            {
                throw new BillingException("Configure a chave Pix da academia em Configurações → Cobrança antes de enviar cobranças.");
            }

            var pixPayload = pixService.BuildPayload(gym, message.Invoice.Amount, PixService.TxIdForInvoice(message.Invoice.Id));
            var qrCodePng = pixService.GenerateQrPng(pixPayload);
            var parameters = new[]
            {
                Input.FirstName(message.Student.FullName),
                Input.FormatReferenceMonth(message.Invoice.ReferenceMonth),
                message.Invoice.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                FormatBrl(message.Invoice.Amount),
            };

            var result = await whatsAppGateway.SendTemplateAsync(new WhatsAppTemplateMessage(
                message.Phone,
                message.TemplateName,
                message.TemplateLanguage,
                parameters,
                qrCodePng), ct);

            message.Status = WhatsAppMessageStatus.Sent;
            message.SentAt = clock.UtcNow;
            message.ProviderMessageId = result.ProviderMessageId;
            message.AttemptCount++;
            message.ErrorMessage = null;
            message.NextAttemptAt = null;
            message.Payload = result.RawJson;
            audit.AddSystem(db, "whatsapp.sent", "WhatsAppMessage", message.Id, new { invoiceId = message.InvoiceId, providerMessageId = result.ProviderMessageId });
            await db.SaveChangesAsync(ct);

            if (whatsAppOptions.SendDelayMs > 0)
            {
                await Task.Delay(whatsAppOptions.SendDelayMs, ct);
            }

            return true;
        }
        catch (Exception ex) when (ex is WhatsAppGatewayException or BillingException or HttpRequestException or TaskCanceledException)
        {
            message.AttemptCount++;
            message.ErrorMessage = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
            if (message.AttemptCount >= 5)
            {
                message.Status = WhatsAppMessageStatus.Failed;
                message.FailedAt = clock.UtcNow;
                audit.AddSystem(db, "whatsapp.failed", "WhatsAppMessage", message.Id, new { message.ErrorMessage });
            }
            else
            {
                var delay = BackoffMinutes[Math.Min(message.AttemptCount - 1, BackoffMinutes.Length - 1)];
                message.NextAttemptAt = clock.UtcNow.AddMinutes(delay);
            }

            await db.SaveChangesAsync(ct);
            logger.LogWarning("Falha ao enviar WhatsApp {MessageId} (tentativa {Attempt}): {Error}", message.Id, message.AttemptCount, ex.Message);
            return false;
        }
    }

    private static string FormatBrl(decimal amount) =>
        "R$ " + amount.ToString("N2", CultureInfo.GetCultureInfo("pt-BR"));

    private async Task ApplyMessageStatusAsync(string wamid, string status, DateTimeOffset timestamp, string? error, CancellationToken ct)
    {
        var message = await db.WhatsAppMessages.FirstOrDefaultAsync(m => m.ProviderMessageId == wamid, ct);
        if (message is null)
        {
            return;
        }

        switch (status)
        {
            case "sent" when message.Status == WhatsAppMessageStatus.Queued:
                message.Status = WhatsAppMessageStatus.Sent;
                message.SentAt ??= timestamp;
                break;
            case "delivered" when message.Status is WhatsAppMessageStatus.Queued or WhatsAppMessageStatus.Sent:
                message.Status = WhatsAppMessageStatus.Delivered;
                message.DeliveredAt ??= timestamp;
                break;
            case "read" when message.Status is not WhatsAppMessageStatus.Cancelled:
                message.Status = WhatsAppMessageStatus.Read;
                message.ReadAt ??= timestamp;
                break;
            case "failed" when message.Status is not WhatsAppMessageStatus.Cancelled:
                message.Status = WhatsAppMessageStatus.Failed;
                message.FailedAt ??= timestamp;
                message.ErrorMessage = error ?? "A Meta informou falha na entrega.";
                break;
        }
    }

    private async Task ApplyOptOutAsync(string from, CancellationToken ct)
    {
        var normalized = Input.NormalizePhone(from);
        if (normalized is null)
        {
            return;
        }

        var student = await db.Students.FirstOrDefaultAsync(s => s.Phone == normalized, ct);
        if (student is null)
        {
            return;
        }

        student.WhatsAppOptIn = false;
        student.WhatsAppOptOutAt = clock.UtcNow;
        student.UpdatedAt = clock.UtcNow;

        var queued = await db.WhatsAppMessages
            .Where(m => m.StudentId == student.Id && m.Status == WhatsAppMessageStatus.Queued)
            .ToListAsync(ct);
        foreach (var message in queued)
        {
            message.Status = WhatsAppMessageStatus.Cancelled;
            message.CancelledAt = clock.UtcNow;
            message.ErrorMessage = "Aluno solicitou opt-out.";
        }

        audit.AddSystem(db, "whatsapp.opt_out", "Student", student.Id, new { phone = normalized });
    }

    private static string? ExtractInboundText(JsonElement incoming)
    {
        if (incoming.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.Object)
        {
            return GetString(text, "body");
        }

        if (incoming.TryGetProperty("button", out var button) && button.ValueKind == JsonValueKind.Object)
        {
            return GetString(button, "text");
        }

        if (incoming.TryGetProperty("interactive", out var interactive) && interactive.ValueKind == JsonValueKind.Object)
        {
            if (interactive.TryGetProperty("button_reply", out var reply) && reply.ValueKind == JsonValueKind.Object)
            {
                return GetString(reply, "title");
            }
        }

        return null;
    }

    private static string? ExtractStatusError(JsonElement statusElement)
    {
        if (!statusElement.TryGetProperty("errors", out var errors) || errors.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var error in errors.EnumerateArray())
        {
            var title = GetString(error, "title");
            var message = GetString(error, "message");
            var detail = GetString(error, "error_data") ?? (error.TryGetProperty("error_data", out var data) && data.ValueKind == JsonValueKind.Object ? GetString(data, "details") : null);
            var combined = string.Join(" - ", new[] { title, message, detail }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (!string.IsNullOrWhiteSpace(combined))
            {
                return combined.Length > 500 ? combined[..500] : combined;
            }
        }

        return null;
    }

    private static DateTimeOffset ParseTimestamp(JsonElement statusElement)
    {
        var raw = GetString(statusElement, "timestamp");
        return long.TryParse(raw, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : DateTimeOffset.UtcNow;
    }

    private static string RemoveDiacritics(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(value.Length);
        foreach (var character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(character);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    private static string ComputeSha256(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
