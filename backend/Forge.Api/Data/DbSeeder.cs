using Forge.Api.Domain;
using Forge.Api.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Data;

public static class DbSeeder
{
    public const string AdminRole = "Admin";
    public const string ReceptionRole = "Reception";

    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var clock = services.GetRequiredService<IAppClock>();

        foreach (var role in new[] { AdminRole, ReceptionRole })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole<Guid>(role));
            }
        }

        var adminEmail = (configuration["ADMIN_EMAIL"] ?? "admin@forge.local").Trim().ToLowerInvariant();
        var adminPassword = configuration["ADMIN_INITIAL_PASSWORD"];
        var admin = await userManager.FindByEmailAsync(adminEmail);
        if (admin is null)
        {
            if (string.IsNullOrWhiteSpace(adminPassword))
            {
                throw new InvalidOperationException(
                    "ADMIN_INITIAL_PASSWORD precisa ser definido para criar o administrador inicial.");
            }

            admin = new AppUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                EmailConfirmed = true,
                FullName = "Administrador Forge",
                MustChangePassword = configuration.GetValue("ADMIN_FORCE_PASSWORD_CHANGE", true),
                IsActive = true,
            };

            var result = await userManager.CreateAsync(admin, adminPassword);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    "Falha ao criar administrador inicial: " + string.Join("; ", result.Errors.Select(e => e.Description)));
            }

            await userManager.AddToRoleAsync(admin, AdminRole);
        }

        if (!await db.GymSettings.AnyAsync())
        {
            db.GymSettings.Add(new GymSettings
            {
                Id = 1,
                Name = "Forge",
                Phone = "(11) 4002-8922",
                Email = "contato@forge.local",
                City = "São Paulo",
                State = "SP",
                DefaultDueDay = 10,
            });
        }

        if (!await db.WhatsAppSettings.AnyAsync())
        {
            db.WhatsAppSettings.Add(new WhatsAppSettings
            {
                Id = 1,
                Enabled = false,
                TemplateName = configuration["WHATSAPP_TEMPLATE_NAME"] ?? "mensalidade_vencida",
                TemplateLanguage = configuration["WHATSAPP_TEMPLATE_LANGUAGE"] ?? "pt_BR",
            });
        }

        if (!await db.Modalities.AnyAsync())
        {
            db.Modalities.AddRange(
                new Modality { Name = "Musculação", Type = ModalityType.Strength, Color = "#F25A1C", SortOrder = 1 },
                new Modality { Name = "Jiu-Jitsu", Type = ModalityType.MartialArt, Color = "#2563EB", SortOrder = 2 },
                new Modality { Name = "Muay Thai", Type = ModalityType.MartialArt, Color = "#DC2626", SortOrder = 3 },
                new Modality { Name = "Boxe", Type = ModalityType.MartialArt, Color = "#7C3AED", SortOrder = 4 },
                new Modality { Name = "Judô", Type = ModalityType.MartialArt, Color = "#059669", SortOrder = 5 },
                new Modality { Name = "Karatê", Type = ModalityType.MartialArt, Color = "#D97706", SortOrder = 6 });
        }

        if (!await db.Plans.AnyAsync())
        {
            db.Plans.AddRange(
                new Plan { Name = "Musculação Mensal", Description = "Acesso livre à sala de musculação.", MonthlyPrice = 129.90m },
                new Plan { Name = "Artes Marciais Mensal", Description = "Uma arte marcial com aulas regulares.", MonthlyPrice = 179.90m },
                new Plan { Name = "Forge Completo", Description = "Musculação e artes marciais em um único plano.", MonthlyPrice = 229.90m });
        }

        await db.SaveChangesAsync();

        var seedDemo = configuration.GetValue("SEED_DEMO_DATA", false);
        if (seedDemo && !await db.Students.AnyAsync())
        {
            await SeedDemoAsync(db, userManager, configuration, clock, services.GetRequiredService<ILoggerFactory>());
        }
    }

    private static async Task SeedDemoAsync(
        AppDbContext db,
        UserManager<AppUser> userManager,
        IConfiguration configuration,
        IAppClock clock,
        ILoggerFactory loggerFactory)
    {
        // The demo reception password is never hardcoded: it must be provided through DEMO_RECEPTION_PASSWORD.
        var demoEmail = (configuration["DEMO_RECEPTION_EMAIL"] ?? "recepcao@forge.local").Trim().ToLowerInvariant();
        var demoPassword = configuration["DEMO_RECEPTION_PASSWORD"];
        if (string.IsNullOrWhiteSpace(demoPassword))
        {
            loggerFactory.CreateLogger(nameof(DbSeeder)).LogWarning(
                "SEED_DEMO_DATA está ativo, mas DEMO_RECEPTION_PASSWORD não foi definido; o usuário de demonstração da recepção não será criado.");
        }
        else if (await userManager.FindByEmailAsync(demoEmail) is null)
        {
            var reception = new AppUser
            {
                UserName = demoEmail,
                Email = demoEmail,
                EmailConfirmed = true,
                FullName = "Beatriz Nogueira",
                MustChangePassword = false,
                IsActive = true,
            };
            var created = await userManager.CreateAsync(reception, demoPassword);
            if (created.Succeeded)
            {
                await userManager.AddToRoleAsync(reception, ReceptionRole);
            }
        }

        var modalities = await db.Modalities.OrderBy(m => m.SortOrder).ToListAsync();
        var plans = await db.Plans.OrderBy(p => p.MonthlyPrice).ToListAsync();
        var gym = await db.GymSettings.FirstAsync();
        var today = clock.Today;

        var instructors = new List<Instructor>
        {
            new() { Name = "Rafael Monteiro", Phone = "+5511991000001", Email = "rafael@forge.local" },
            new() { Name = "Camila Duarte", Phone = "+5511991000002", Email = "camila@forge.local" },
            new() { Name = "Bruno Almeida", Phone = "+5511991000003", Email = "bruno@forge.local" },
            new() { Name = "Larissa Costa", Phone = "+5511991000004", Email = "larissa@forge.local" },
        };
        db.Instructors.AddRange(instructors);
        await db.SaveChangesAsync();

        var musculation = modalities.First(m => m.Name == "Musculação");
        var jiu = modalities.First(m => m.Name == "Jiu-Jitsu");
        var muay = modalities.First(m => m.Name == "Muay Thai");
        var boxe = modalities.First(m => m.Name == "Boxe");
        var fullPlan = plans.Last();
        var strengthPlan = plans.First();
        var martialPlan = plans[1];

        var classes = new List<ClassGroup>
        {
            new()
            {
                Name = "Forja Total", ModalityId = musculation.Id, InstructorId = instructors[0].Id, Capacity = 30, Room = "Sala 1",
                Schedules = [new() { DayOfWeek = DayOfWeek.Monday, StartTime = new(6, 0), EndTime = new(7, 0) }, new() { DayOfWeek = DayOfWeek.Wednesday, StartTime = new(18, 0), EndTime = new(19, 0) }],
            },
            new()
            {
                Name = "Jiu-Jitsu Fundamental", ModalityId = jiu.Id, InstructorId = instructors[1].Id, Capacity = 20, Room = "Tatame",
                Schedules = [new() { DayOfWeek = DayOfWeek.Tuesday, StartTime = new(19, 0), EndTime = new(20, 30) }, new() { DayOfWeek = DayOfWeek.Thursday, StartTime = new(19, 0), EndTime = new(20, 30) }],
            },
            new()
            {
                Name = "Muay Thai Noite", ModalityId = muay.Id, InstructorId = instructors[2].Id, Capacity = 18, Room = "Ringue",
                Schedules = [new() { DayOfWeek = DayOfWeek.Monday, StartTime = new(20, 0), EndTime = new(21, 0) }, new() { DayOfWeek = DayOfWeek.Wednesday, StartTime = new(20, 0), EndTime = new(21, 0) }],
            },
            new()
            {
                Name = "Boxe Iniciante", ModalityId = boxe.Id, InstructorId = instructors[3].Id, Capacity = 16, Room = "Ringue",
                Schedules = [new() { DayOfWeek = DayOfWeek.Tuesday, StartTime = new(18, 0), EndTime = new(19, 0) }, new() { DayOfWeek = DayOfWeek.Saturday, StartTime = new(10, 0), EndTime = new(11, 0) }],
            },
        };
        db.Classes.AddRange(classes);

        var people = new (string Name, string Phone, string Plan, string Modality, string? Graduation, bool OptIn, bool PaidCurrent, int DueDay)[]
        {
            ("Ana Clara Souza", "+5511987650101", "Completo", "Jiu-Jitsu", "Faixa Azul", true, true, 10),
            ("Bruno Ferreira Lima", "+5511987650102", "Musculação", "Musculação", null, true, false, 5),
            ("Carla Mendes Rocha", "+5511987650103", "Completo", "Muay Thai", "Kruang 3", true, false, 8),
            ("Diego Santos Alves", "+5511987650104", "Artes", "Boxe", "Iniciante", true, true, 10),
            ("Elisa Martins Prado", "+5511987650105", "Musculação", "Musculação", null, true, false, 5),
            ("Felipe Araújo Castro", "+5511987650106", "Completo", "Jiu-Jitsu", "Faixa Roxa", true, false, 5),
            ("Gabriela Nunes Dias", "+5511987650107", "Artes", "Muay Thai", "Kruang 1", false, false, 15),
            ("Henrique Oliveira Reis", "+5511987650108", "Musculação", "Musculação", null, true, true, 10),
            ("Isabela Freitas Moura", "+5511987650109", "Completo", "Boxe", "Intermediário", true, false, 8),
            ("João Pedro Carvalho", "+5511987650110", "Artes", "Jiu-Jitsu", "Faixa Branca", true, true, 10),
            ("Larissa Gomes Teixeira", "+5511987650111", "Musculação", "Musculação", null, true, false, 5),
            ("Marcos Vinícius Rocha", "+5511987650112", "Completo", "Muay Thai", "Kruang 2", true, false, 8),
        };

        var students = new List<Student>();
        var monthCursor = new DateOnly(today.Year, today.Month, 1).AddMonths(-5);
        foreach (var person in people)
        {
            var plan = person.Plan switch
            {
                "Completo" => fullPlan,
                "Artes" => martialPlan,
                _ => strengthPlan,
            };
            var modality = modalities.First(m => m.Name == person.Modality);
            var student = new Student
            {
                FullName = person.Name,
                Phone = person.Phone,
                Email = person.Name.Split(' ')[0].ToLowerInvariant() + "@exemplo.local",
                BirthDate = new DateOnly(1990 + students.Count % 12, (students.Count % 12) + 1, 10),
                Status = StudentStatus.Active,
                WhatsAppOptIn = person.OptIn,
                WhatsAppOptInAt = person.OptIn ? DateTimeOffset.UtcNow.AddMonths(-4) : null,
                Notes = person.OptIn ? null : "Aluno pediu para não receber mensagens automáticas.",
                Modalities = [new StudentModality { ModalityId = modality.Id, Graduation = person.Graduation, StartedAt = today.AddMonths(-8) }],
            };
            students.Add(student);
            db.Students.Add(student);
            await db.SaveChangesAsync();

            var subscription = new Subscription
            {
                StudentId = student.Id,
                PlanId = plan.Id,
                PlanName = plan.Name,
                MonthlyPrice = plan.MonthlyPrice,
                DueDay = person.DueDay,
                StartDate = today.AddMonths(-6),
                Status = SubscriptionStatus.Active,
            };
            db.Subscriptions.Add(subscription);
            await db.SaveChangesAsync();

            for (var offset = -5; offset <= 0; offset++)
            {
                var month = monthCursor.AddMonths(offset + 5);
                var reference = month.ToString("yyyy-MM");
                var dueDate = Input.DueDateFor(reference, person.DueDay);
                var isCurrent = offset == 0;
                var isPaid = !isCurrent || person.PaidCurrent;
                var invoice = new Invoice
                {
                    StudentId = student.Id,
                    SubscriptionId = subscription.Id,
                    PlanName = plan.Name,
                    ReferenceMonth = reference,
                    DueDate = dueDate,
                    Amount = plan.MonthlyPrice,
                    Status = isPaid ? InvoiceStatus.Paid : InvoiceStatus.Pending,
                    CreatedAt = new DateTimeOffset(month.ToDateTime(new TimeOnly(0, 0)), TimeSpan.Zero),
                    PaidAt = isPaid ? new DateTimeOffset(dueDate.AddDays(-2).ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero) : null,
                    PaymentMethod = isPaid ? PaymentMethod.Pix : null,
                };
                db.Invoices.Add(invoice);
                if (isPaid)
                {
                    db.Payments.Add(new Payment
                    {
                        InvoiceId = invoice.Id,
                        Amount = invoice.Amount,
                        Method = PaymentMethod.Pix,
                        Source = PaymentSource.Manual,
                        Status = PaymentStatus.Confirmed,
                        PaidAt = invoice.PaidAt,
                        CreatedAt = invoice.PaidAt ?? invoice.CreatedAt,
                        Notes = "Pagamento de demonstração.",
                    });
                }
            }
        }

        await db.SaveChangesAsync();

        var activeStudents = students.Where(s => s.Status == StudentStatus.Active).ToList();
        var enrollments = new List<ClassEnrollment>();
        for (var i = 0; i < activeStudents.Count; i++)
        {
            var firstClass = classes[i % classes.Count];
            var secondClass = classes[(i + 1) % classes.Count];
            enrollments.Add(new ClassEnrollment { ClassGroupId = firstClass.Id, StudentId = activeStudents[i].Id, Status = EnrollmentStatus.Active, EnrolledAt = today.AddMonths(-2) });
            if (i % 2 == 0)
            {
                enrollments.Add(new ClassEnrollment { ClassGroupId = secondClass.Id, StudentId = activeStudents[i].Id, Status = EnrollmentStatus.Active, EnrolledAt = today.AddMonths(-1) });
            }
        }

        db.ClassEnrollments.AddRange(enrollments);
        await db.SaveChangesAsync();

        // Keep the "today's classes" card useful: add a recurring class for the current weekday.
        var todayModality = today.DayOfWeek == DayOfWeek.Saturday || today.DayOfWeek == DayOfWeek.Sunday ? musculation : muay;
        var todayClass = classes.FirstOrDefault(c => c.ModalityId == todayModality.Id) ?? classes[0];
        if (!todayClass.Schedules.Any(s => s.DayOfWeek == today.DayOfWeek))
        {
            db.ClassSchedules.Add(new ClassSchedule
            {
                ClassGroupId = todayClass.Id,
                DayOfWeek = today.DayOfWeek,
                StartTime = new TimeOnly(19, 0),
                EndTime = new TimeOnly(20, 0),
            });
            await db.SaveChangesAsync();
        }

        _ = gym;
    }
}
