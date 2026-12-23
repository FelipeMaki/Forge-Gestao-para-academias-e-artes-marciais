using System.Net;
using System.Text.Json;
using Forge.Api.Data;
using Forge.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Forge.Api.Tests;

/// <summary>
/// Integration tests that run the real EF Core migrations, Npgsql mapping and relational
/// constraints against PostgreSQL. Each test gets its own throwaway database.
/// </summary>
public sealed class PostgresIntegrationTests
{
    /// <summary>
    /// Compares the model snapshot stored in the migrations assembly with the current runtime model,
    /// mirroring `dotnet ef migrations has-pending-model-changes`.
    /// </summary>
    private static bool HasPendingModelChanges(AppDbContext context)
    {
        var migrationsAssembly = context.GetService<IMigrationsAssembly>();
        var snapshotModel = migrationsAssembly.ModelSnapshot?.Model;
        if (snapshotModel is IMutableModel mutableModel)
        {
            snapshotModel = mutableModel.FinalizeModel();
        }

        if (snapshotModel is not null)
        {
            snapshotModel = context.GetService<IModelRuntimeInitializer>().Initialize(snapshotModel);
        }

        var designTimeModel = context.GetService<IDesignTimeModel>().Model;
        return context.GetService<IMigrationsModelDiffer>().HasDifferences(
            snapshotModel?.GetRelationalModel(),
            designTimeModel.GetRelationalModel());
    }

    private static async Task<PostgresException> AssertDbErrorAsync(
        Func<Task> action,
        string expectedSqlState,
        string? expectedConstraint = null)
    {
        var exception = await Assert.ThrowsAsync<DbUpdateException>(action);
        var postgres = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(expectedSqlState, postgres.SqlState);
        if (expectedConstraint is not null)
        {
            Assert.Equal(expectedConstraint, postgres.ConstraintName);
        }

        return postgres;
    }

    [PostgresFact]
    public async Task Migrations_apply_cleanly_and_match_the_model()
    {
        await using var db = await PostgresTestDatabase.CreateAsync();
        await db.MigrateAsync();
        await db.MigrateAsync(); // applying again must be a no-op

        await using var context = db.CreateContext();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        var applied = (await context.Database.GetAppliedMigrationsAsync()).ToList();
        Assert.Contains(applied, id => id.EndsWith("_InitialCreate", StringComparison.Ordinal));
        Assert.Contains(applied, id => id.EndsWith("_RemoveAsaasAddPix", StringComparison.Ordinal));
        Assert.False(HasPendingModelChanges(context));

        var tables = await context.Database.SqlQueryRaw<string>("""
            SELECT table_name AS "Value"
            FROM information_schema.tables
            WHERE table_schema = 'public' AND table_type = 'BASE TABLE'
            """).ToListAsync();

        string[] expectedTables =
        [
            "AspNetUsers",
            "AspNetRoles",
            "AspNetUserRoles",
            "GymSettings",
            "Modalities",
            "Instructors",
            "Plans",
            "Students",
            "StudentModalities",
            "Classes",
            "ClassSchedules",
            "ClassEnrollments",
            "Subscriptions",
            "Invoices",
            "Payments",
            "WhatsAppSettings",
            "WhatsAppMessages",
            "ProcessedWebhookEvents",
            "AuditLogs",
        ];
        foreach (var table in expectedTables)
        {
            Assert.Contains(table, tables);
        }

        var jsonbColumns = await context.Database.SqlQueryRaw<string>("""
            SELECT table_name || '.' || column_name AS "Value"
            FROM information_schema.columns
            WHERE table_schema = 'public' AND data_type = 'jsonb'
            """).ToListAsync();
        string[] expectedJsonbColumns =
        [
            "AuditLogs.Details",
            "ProcessedWebhookEvents.Payload",
            "WhatsAppMessages.Payload",
        ];
        Assert.Equal(expectedJsonbColumns.OrderBy(x => x), jsonbColumns.OrderBy(x => x));

        var gymColumns = await context.Database.SqlQueryRaw<string>("""
            SELECT column_name AS "Value"
            FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = 'GymSettings'
            """).ToListAsync();
        foreach (var expected in new[] { "PixKeyType", "PixKey", "PixHolderName", "PixCity" })
        {
            Assert.Contains(expected, gymColumns);
        }

        var paymentColumns = await context.Database.SqlQueryRaw<string>("""
            SELECT column_name AS "Value"
            FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = 'Payments'
            """).ToListAsync();
        foreach (var removed in new[] { "CheckoutUrl", "ExpiresAt", "Provider", "ProviderCheckoutId", "ProviderPaymentId", "PublicToken", "RawData", "Source" })
        {
            Assert.DoesNotContain(removed, paymentColumns);
        }

        var numericColumns = await context.Database.SqlQueryRaw<string>("""
            SELECT table_name || '.' || column_name || ':' || numeric_precision || ':' || numeric_scale AS "Value"
            FROM information_schema.columns
            WHERE table_schema = 'public' AND data_type = 'numeric'
            ORDER BY table_name, column_name
            """).ToListAsync();
        Assert.Equal(
            [
                "Invoices.Amount:10:2",
                "Payments.Amount:10:2",
                "Plans.MonthlyPrice:10:2",
                "Subscriptions.MonthlyPrice:10:2",
            ],
            numericColumns);

        var indexes = await context.Database.SqlQueryRaw<string>("""
            SELECT indexname AS "Value" FROM pg_indexes WHERE schemaname = 'public'
            """).ToListAsync();
        string[] expectedIndexes =
        [
            "IX_Modalities_Name",
            "IX_Invoices_StudentId_ReferenceMonth",
            "IX_Subscriptions_StudentId",
            "IX_ProcessedWebhookEvents_Provider_EventId",
            "IX_WhatsAppMessages_DedupeKey",
            "IX_ClassEnrollments_ClassGroupId_StudentId",
        ];
        foreach (var index in expectedIndexes)
        {
            Assert.Contains(index, indexes);
        }
    }

    [PostgresFact]
    public async Task Jsonb_columns_round_trip_and_support_json_operators()
    {
        await using var db = await PostgresTestDatabase.CreateAsync();
        await db.MigrateAsync();

        long logId;
        string eventId = $"evt_jsonb_{Guid.NewGuid():N}";

        await using (var context = db.CreateContext())
        {
            var details = JsonSerializer.Serialize(new
            {
                source = "integration-test",
                student = new { name = "João Ávila", tags = new[] { "jiu-jitsu", "faixa-azul" } },
                amount = 129.90m,
                note = "Ação / coração",
            });

            var log = new AuditLog
            {
                Action = "student.created",
                EntityType = "Student",
                EntityId = Guid.NewGuid().ToString(),
                UserName = "admin@forge.test",
                Details = details,
            };
            context.AuditLogs.Add(log);
            context.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent
            {
                Provider = "WhatsApp",
                EventId = eventId,
                EventType = "messages",
                Payload = """{"b":2,"a":1,"nested":{"flag":true},"name":"Mensalidade"}""",
            });
            await context.SaveChangesAsync();
            logId = log.Id;
        }

        await using (var context = db.CreateContext())
        {
            var log = await context.AuditLogs.AsNoTracking().SingleAsync(l => l.Id == logId);
            using (var parsed = JsonDocument.Parse(log.Details))
            {
                Assert.Equal("integration-test", parsed.RootElement.GetProperty("source").GetString());
                Assert.Equal("João Ávila", parsed.RootElement.GetProperty("student").GetProperty("name").GetString());
                Assert.Equal(129.90m, parsed.RootElement.GetProperty("amount").GetDecimal());
                Assert.Equal("Ação / coração", parsed.RootElement.GetProperty("note").GetString());
            }

            var source = await context.Database.SqlQueryRaw<string>(
                """SELECT "Details"->>'source' AS "Value" FROM "AuditLogs" WHERE "Id" = {0}""", logId).SingleAsync();
            Assert.Equal("integration-test", source);

            var studentName = await context.Database.SqlQueryRaw<string>(
                """SELECT "Details"->'student'->>'name' AS "Value" FROM "AuditLogs" WHERE "Id" = {0}""", logId).SingleAsync();
            Assert.Equal("João Ávila", studentName);

            var contains = await context.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*)::int AS "Value"
                FROM "AuditLogs"
                WHERE "Details" @> {0}::jsonb
                """, """{"source":"integration-test"}""").SingleAsync();
            Assert.Equal(1, contains);

            var storedEvent = await context.ProcessedWebhookEvents.AsNoTracking().SingleAsync(e => e.EventId == eventId);
            using (var parsed = JsonDocument.Parse(storedEvent.Payload))
            {
                Assert.Equal(1, parsed.RootElement.GetProperty("a").GetInt32());
                Assert.Equal(2, parsed.RootElement.GetProperty("b").GetInt32());
                Assert.True(parsed.RootElement.GetProperty("nested").GetProperty("flag").GetBoolean());
            }

            // jsonb normalizes object key order and whitespace, proving the column is not stored as plain text.
            var canonical = await context.Database.SqlQueryRaw<string>(
                """SELECT "Payload"::text AS "Value" FROM "ProcessedWebhookEvents" WHERE "EventId" = {0}""", eventId).SingleAsync();
            Assert.Equal("""{"a": 1, "b": 2, "name": "Mensalidade", "nested": {"flag": true}}""", canonical);

            var jsonType = await context.Database.SqlQueryRaw<string>("""
                SELECT jsonb_typeof("Payload"->'nested') AS "Value"
                FROM "ProcessedWebhookEvents"
                WHERE "EventId" = {0}
                """, eventId).SingleAsync();
            Assert.Equal("object", jsonType);
        }
    }

    [PostgresFact]
    public async Task Unique_and_filtered_indexes_reject_duplicates()
    {
        await using var db = await PostgresTestDatabase.CreateAsync();
        await db.MigrateAsync();

        Guid planId;
        Guid studentId;
        Guid invoiceId;

        await using (var context = db.CreateContext())
        {
            var modality = new Modality { Name = "Modalidade Única", Type = ModalityType.MartialArt, Color = "#123456", SortOrder = 99 };
            var plan = new Plan { Name = "Plano Único", MonthlyPrice = 120m };
            var student = new Student { FullName = "Aluno Único", Phone = "+5511988880001", Email = "unico@forge.test" };
            context.AddRange(modality, plan, student);
            await context.SaveChangesAsync();
            planId = plan.Id;
            studentId = student.Id;

            var invoice = new Invoice
            {
                StudentId = studentId,
                PlanName = plan.Name,
                ReferenceMonth = "2026-06",
                DueDate = new DateOnly(2026, 6, 10),
                Amount = 120m,
            };
            context.Invoices.Add(invoice);
            await context.SaveChangesAsync();
            invoiceId = invoice.Id;

            context.Payments.AddRange(
                new Payment
                {
                    InvoiceId = invoiceId,
                    Amount = 120m,
                    Method = PaymentMethod.Pix,
                },
                new Payment
                {
                    InvoiceId = invoiceId,
                    Amount = 120m,
                    Method = PaymentMethod.Pix,
                });
            await context.SaveChangesAsync();
        }

        // Unique index on Modalities.Name.
        await using (var context = db.CreateContext())
        {
            context.Modalities.Add(new Modality { Name = "Modalidade Única", Color = "#654321", SortOrder = 1 });
            await AssertDbErrorAsync(
                async () => await context.SaveChangesAsync(),
                PostgresErrorCodes.UniqueViolation,
                "IX_Modalities_Name");
        }

        // Unique index on Invoices(StudentId, ReferenceMonth).
        await using (var context = db.CreateContext())
        {
            context.Invoices.Add(new Invoice
            {
                StudentId = studentId,
                PlanName = "Plano Único",
                ReferenceMonth = "2026-06",
                DueDate = new DateOnly(2026, 6, 10),
                Amount = 120m,
            });
            await AssertDbErrorAsync(
                async () => await context.SaveChangesAsync(),
                PostgresErrorCodes.UniqueViolation,
                "IX_Invoices_StudentId_ReferenceMonth");
        }

        // Filtered unique index on WhatsAppMessages.DedupeKey blocks duplicates but allows multiple NULL rows.
        await using (var context = db.CreateContext())
        {
            context.WhatsAppMessages.AddRange(
                new WhatsAppMessage { StudentId = studentId, Phone = "+5511988880001", TemplateName = "mensalidade_vencida", DedupeKey = "dedupe_unico_1" },
                new WhatsAppMessage { StudentId = studentId, Phone = "+5511988880001", TemplateName = "mensalidade_vencida", DedupeKey = null },
                new WhatsAppMessage { StudentId = studentId, Phone = "+5511988880001", TemplateName = "mensalidade_vencida", DedupeKey = null });
            await context.SaveChangesAsync();
        }

        await using (var context = db.CreateContext())
        {
            context.WhatsAppMessages.Add(new WhatsAppMessage
            {
                StudentId = studentId,
                Phone = "+5511988880001",
                TemplateName = "mensalidade_vencida",
                DedupeKey = "dedupe_unico_1",
            });
            await AssertDbErrorAsync(
                async () => await context.SaveChangesAsync(),
                PostgresErrorCodes.UniqueViolation,
                "IX_WhatsAppMessages_DedupeKey");
        }

        // Unique index on ProcessedWebhookEvents(Provider, EventId) is scoped per provider.
        await using (var context = db.CreateContext())
        {
            context.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent
            {
                Provider = "WhatsApp",
                EventId = "evt_dup_1",
                EventType = "messages",
            });
            await context.SaveChangesAsync();
        }

        await using (var context = db.CreateContext())
        {
            context.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent
            {
                Provider = "WhatsApp",
                EventId = "evt_dup_1",
                EventType = "messages",
            });
            await AssertDbErrorAsync(
                async () => await context.SaveChangesAsync(),
                PostgresErrorCodes.UniqueViolation,
                "IX_ProcessedWebhookEvents_Provider_EventId");
        }

        await using (var context = db.CreateContext())
        {
            context.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent
            {
                Provider = "Legacy",
                EventId = "evt_dup_1",
                EventType = "other",
            });
            await context.SaveChangesAsync();
        }

        // Filtered unique index on Subscriptions.StudentId only blocks more than one active subscription.
        Guid activeSubscriptionId;
        await using (var context = db.CreateContext())
        {
            var subscription = new Subscription
            {
                StudentId = studentId,
                PlanId = planId,
                PlanName = "Plano Único",
                MonthlyPrice = 120m,
                DueDay = 10,
                StartDate = new DateOnly(2026, 6, 1),
                Status = SubscriptionStatus.Active,
            };
            context.Subscriptions.Add(subscription);
            await context.SaveChangesAsync();
            activeSubscriptionId = subscription.Id;
        }

        await using (var context = db.CreateContext())
        {
            context.Subscriptions.Add(new Subscription
            {
                StudentId = studentId,
                PlanId = planId,
                PlanName = "Plano Único",
                MonthlyPrice = 120m,
                DueDay = 10,
                StartDate = new DateOnly(2026, 7, 1),
                Status = SubscriptionStatus.Active,
            });
            await AssertDbErrorAsync(
                async () => await context.SaveChangesAsync(),
                PostgresErrorCodes.UniqueViolation,
                "IX_Subscriptions_StudentId");
        }

        await using (var context = db.CreateContext())
        {
            var current = await context.Subscriptions.SingleAsync(s => s.Id == activeSubscriptionId);
            current.Status = SubscriptionStatus.Cancelled;
            current.EndDate = new DateOnly(2026, 6, 30);
            await context.SaveChangesAsync();

            context.Subscriptions.Add(new Subscription
            {
                StudentId = studentId,
                PlanId = planId,
                PlanName = "Plano Único",
                MonthlyPrice = 120m,
                DueDay = 10,
                StartDate = new DateOnly(2026, 7, 1),
                Status = SubscriptionStatus.Active,
            });
            await context.SaveChangesAsync();
            Assert.Equal(2, await context.Subscriptions.CountAsync(s => s.StudentId == studentId));
            Assert.Equal(1, await context.Subscriptions.CountAsync(s => s.StudentId == studentId && s.Status == SubscriptionStatus.Active));
        }
    }

    [PostgresFact]
    public async Task Foreign_keys_restrict_and_cascade_as_configured()
    {
        await using var db = await PostgresTestDatabase.CreateAsync();
        await db.MigrateAsync();

        Guid modalityId;
        Guid studentId;
        Guid invoiceId;
        Guid paymentId;

        await using (var context = db.CreateContext())
        {
            var modality = new Modality { Name = "Modalidade FK", Color = "#112233", SortOrder = 1 };
            var student = new Student { FullName = "Aluno FK", Phone = "+5511977770001" };
            context.AddRange(modality, student);
            await context.SaveChangesAsync();
            modalityId = modality.Id;
            studentId = student.Id;

            context.StudentModalities.Add(new StudentModality
            {
                StudentId = studentId,
                ModalityId = modalityId,
                Graduation = "Faixa Branca",
                StartedAt = new DateOnly(2026, 1, 10),
            });

            var invoice = new Invoice
            {
                StudentId = studentId,
                PlanName = "Plano FK",
                ReferenceMonth = "2026-06",
                DueDate = new DateOnly(2026, 6, 10),
                Amount = 150m,
            };
            context.Invoices.Add(invoice);
            await context.SaveChangesAsync();
            invoiceId = invoice.Id;

            var payment = new Payment
            {
                InvoiceId = invoiceId,
                Amount = 150m,
                Method = PaymentMethod.Cash,
                Status = PaymentStatus.Confirmed,
            };
            context.Payments.Add(payment);
            await context.SaveChangesAsync();
            paymentId = payment.Id;
        }

        // Restrict: deleting a modality referenced by a student enrollment fails.
        await using (var context = db.CreateContext())
        {
            var modality = await context.Modalities.SingleAsync(m => m.Id == modalityId);
            context.Modalities.Remove(modality);
            await AssertDbErrorAsync(
                async () => await context.SaveChangesAsync(),
                PostgresErrorCodes.RestrictViolation,
                "FK_StudentModalities_Modalities_ModalityId");
        }

        // Restrict: deleting a student with invoices fails.
        await using (var context = db.CreateContext())
        {
            var student = await context.Students.SingleAsync(s => s.Id == studentId);
            context.Students.Remove(student);
            await AssertDbErrorAsync(
                async () => await context.SaveChangesAsync(),
                PostgresErrorCodes.RestrictViolation,
                "FK_Invoices_Students_StudentId");
        }

        // Missing parent: inserting a payment for an unknown invoice fails.
        await using (var context = db.CreateContext())
        {
            context.Payments.Add(new Payment
            {
                InvoiceId = Guid.NewGuid(),
                Amount = 50m,
                Method = PaymentMethod.Cash,
            });
            await AssertDbErrorAsync(
                async () => await context.SaveChangesAsync(),
                PostgresErrorCodes.ForeignKeyViolation,
                "FK_Payments_Invoices_InvoiceId");
        }

        // Cascade: deleting the invoice removes its payments at the database level.
        await using (var context = db.CreateContext())
        {
            var deleted = await context.Invoices.Where(i => i.Id == invoiceId).ExecuteDeleteAsync();
            Assert.Equal(1, deleted);
        }

        await using (var context = db.CreateContext())
        {
            Assert.False(await context.Payments.AnyAsync(p => p.Id == paymentId));
            var deleted = await context.Students.Where(s => s.Id == studentId).ExecuteDeleteAsync();
            Assert.Equal(1, deleted);
        }

        await using (var context = db.CreateContext())
        {
            Assert.False(await context.Students.AnyAsync(s => s.Id == studentId));
            Assert.False(await context.StudentModalities.AnyAsync(sm => sm.StudentId == studentId));

            // Modality is no longer referenced and can now be deleted.
            var deleted = await context.Modalities.Where(m => m.Id == modalityId).ExecuteDeleteAsync();
            Assert.Equal(1, deleted);
            Assert.False(await context.Modalities.AnyAsync(m => m.Id == modalityId));
        }
    }

    [PostgresFact]
    public async Task Numeric_columns_keep_precision_scale_and_reject_overflow()
    {
        await using var db = await PostgresTestDatabase.CreateAsync();
        await db.MigrateAsync();

        Guid planId;
        Guid invoiceId;
        Guid paymentId;

        await using (var context = db.CreateContext())
        {
            var plan = new Plan { Name = "Plano Preciso", MonthlyPrice = 1234.56m };
            var student = new Student { FullName = "Aluno Preciso", Phone = "+5511966660001" };
            context.AddRange(plan, student);
            await context.SaveChangesAsync();
            planId = plan.Id;

            var invoice = new Invoice
            {
                StudentId = student.Id,
                PlanName = plan.Name,
                ReferenceMonth = "2026-06",
                DueDate = new DateOnly(2026, 6, 10),
                Amount = 99.90m,
            };
            context.Invoices.Add(invoice);
            await context.SaveChangesAsync();
            invoiceId = invoice.Id;

            var payment = new Payment
            {
                InvoiceId = invoiceId,
                Amount = 179.90m,
                Method = PaymentMethod.Cash,
                Status = PaymentStatus.Confirmed,
            };
            context.Payments.Add(payment);
            await context.SaveChangesAsync();
            paymentId = payment.Id;
        }

        await using (var context = db.CreateContext())
        {
            Assert.Equal(
                "1234.56",
                await context.Database.SqlQueryRaw<string>(
                    """SELECT "MonthlyPrice"::text AS "Value" FROM "Plans" WHERE "Id" = {0}""", planId).SingleAsync());
            Assert.Equal(
                "99.90",
                await context.Database.SqlQueryRaw<string>(
                    """SELECT "Amount"::text AS "Value" FROM "Invoices" WHERE "Id" = {0}""", invoiceId).SingleAsync());
            Assert.Equal(
                "179.90",
                await context.Database.SqlQueryRaw<string>(
                    """SELECT "Amount"::text AS "Value" FROM "Payments" WHERE "Id" = {0}""", paymentId).SingleAsync());

            var plan = await context.Plans.AsNoTracking().SingleAsync(p => p.Id == planId);
            var invoice = await context.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoiceId);
            var payment = await context.Payments.AsNoTracking().SingleAsync(p => p.Id == paymentId);
            Assert.Equal(1234.56m, plan.MonthlyPrice);
            Assert.Equal(99.90m, invoice.Amount);
            Assert.Equal(179.90m, payment.Amount);

            var numericType = await context.Database.SqlQueryRaw<string>(
                """SELECT pg_typeof("MonthlyPrice")::text AS "Value" FROM "Plans" WHERE "Id" = {0}""", planId).SingleAsync();
            Assert.Equal("numeric", numericType);
        }

        // Values with extra decimal places are rounded to scale 2 by numeric(10,2).
        await using (var context = db.CreateContext())
        {
            var plan = await context.Plans.SingleAsync(p => p.Id == planId);
            plan.MonthlyPrice = 10.999m;
            await context.SaveChangesAsync();
        }

        await using (var context = db.CreateContext())
        {
            Assert.Equal(
                "11.00",
                await context.Database.SqlQueryRaw<string>(
                    """SELECT "MonthlyPrice"::text AS "Value" FROM "Plans" WHERE "Id" = {0}""", planId).SingleAsync());

            // numeric(10,2) holds at most 99,999,999.99; larger values must fail on the server.
            var plan = await context.Plans.SingleAsync(p => p.Id == planId);
            plan.MonthlyPrice = 100_000_000m;
            await AssertDbErrorAsync(
                async () => await context.SaveChangesAsync(),
                PostgresErrorCodes.NumericValueOutOfRange);
        }
    }

    [PostgresFact]
    public async Task Concurrent_whatsapp_webhook_duplicates_are_processed_once_on_postgres()
    {
        await using var db = await PostgresTestDatabase.CreateAsync();
        await using var factory = new ForgeApiFactory(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = db.ConnectionString,
            ["SEED_DEMO_DATA"] = "false",
        });

        // Resolve the host once so startup migrations and seeding have already run.
        using (var scope = factory.Services.CreateScope())
        {
            var factoryDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.True(factoryDb.Database.IsNpgsql());
            Assert.Empty(await factoryDb.Database.GetPendingMigrationsAsync());
            Assert.False(HasPendingModelChanges(factoryDb));
            Assert.Equal(6, await factoryDb.Modalities.CountAsync());
            Assert.True(await factoryDb.Users.AnyAsync(u => u.Email == ForgeApiFactory.AdminEmail));
        }

        Guid messageId;
        await using (var context = db.CreateContext())
        {
            var student = new Student { FullName = "Aluno Webhook", Phone = "+5511955550001" };
            context.Students.Add(student);
            var message = new WhatsAppMessage
            {
                StudentId = student.Id,
                Phone = student.Phone,
                TemplateName = "mensalidade_vencida",
                Status = WhatsAppMessageStatus.Sent,
                SentAt = DateTimeOffset.UtcNow,
                ProviderMessageId = "wamid.concurrent",
            };
            context.WhatsAppMessages.Add(message);
            await context.SaveChangesAsync();
            messageId = message.Id;
        }

        var client = new ForgeClient(factory);
        var rawBody = TestData.MetaStatusPayload("wamid.concurrent", "delivered", 1781092800);
        var headers = TestData.MetaSignatureHeaders(TestData.SignMetaPayload(rawBody));

        // Fire the same signed event concurrently: every request must succeed and only one row may be stored.
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => client.PostRawAsync("/api/webhooks/whatsapp", rawBody, headers)));

        foreach (var response in responses)
        {
            try
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var json = await client.JsonAsync(response);
                Assert.True(json.GetProperty("received").GetBoolean());
            }
            finally
            {
                response.Dispose();
            }
        }

        await using (var context = db.CreateContext())
        {
            var stored = await context.ProcessedWebhookEvents.AsNoTracking()
                .Where(e => e.Provider == "WhatsApp")
                .ToListAsync();
            var single = Assert.Single(stored);
            Assert.Equal("messages", single.EventType);
            Assert.Contains("wamid.concurrent", single.Payload);
            Assert.Contains("delivered", single.Payload);

            var message = await context.WhatsAppMessages.AsNoTracking().SingleAsync(m => m.Id == messageId);
            Assert.Equal(WhatsAppMessageStatus.Delivered, message.Status);
            Assert.NotNull(message.DeliveredAt);
        }

        // A later sequential replay also responds 200 without adding another row.
        using (var replay = await client.PostRawAsync("/api/webhooks/whatsapp", rawBody, headers))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        }

        // A different payload (read status) is processed independently.
        var secondBody = TestData.MetaStatusPayload("wamid.concurrent", "read", 1781092860);
        using (var second = await client.PostRawAsync("/api/webhooks/whatsapp", secondBody, TestData.MetaSignatureHeaders(TestData.SignMetaPayload(secondBody))))
        {
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        }

        await using (var context = db.CreateContext())
        {
            Assert.Equal(2, await context.ProcessedWebhookEvents.CountAsync(e => e.Provider == "WhatsApp"));
            var message = await context.WhatsAppMessages.AsNoTracking().SingleAsync(m => m.Id == messageId);
            Assert.Equal(WhatsAppMessageStatus.Read, message.Status);
            Assert.NotNull(message.ReadAt);
        }
    }
}
