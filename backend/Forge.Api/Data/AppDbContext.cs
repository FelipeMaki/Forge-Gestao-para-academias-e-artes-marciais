using Forge.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Forge.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<GymSettings> GymSettings => Set<GymSettings>();
    public DbSet<Modality> Modalities => Set<Modality>();
    public DbSet<Instructor> Instructors => Set<Instructor>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<StudentModality> StudentModalities => Set<StudentModality>();
    public DbSet<ClassGroup> Classes => Set<ClassGroup>();
    public DbSet<ClassSchedule> ClassSchedules => Set<ClassSchedule>();
    public DbSet<ClassEnrollment> ClassEnrollments => Set<ClassEnrollment>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<WhatsAppSettings> WhatsAppSettings => Set<WhatsAppSettings>();
    public DbSet<WhatsAppMessage> WhatsAppMessages => Set<WhatsAppMessage>();
    public DbSet<ProcessedWebhookEvent> ProcessedWebhookEvents => Set<ProcessedWebhookEvent>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(160).IsRequired();
        });

        builder.Entity<GymSettings>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.PixKeyType).HasMaxLength(16);
            e.Property(x => x.PixKey).HasMaxLength(120);
            e.Property(x => x.PixHolderName).HasMaxLength(25);
            e.Property(x => x.PixCity).HasMaxLength(15);
            e.Property(x => x.DefaultDueDay).HasDefaultValue(10);
        });

        builder.Entity<Modality>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.Property(x => x.Color).HasMaxLength(20).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
        });

        builder.Entity<Instructor>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
        });

        builder.Entity<Plan>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.MonthlyPrice).HasPrecision(10, 2);
        });

        builder.Entity<Student>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            e.Property(x => x.Phone).HasMaxLength(24).IsRequired();
            e.Property(x => x.Email).HasMaxLength(160);
            e.HasIndex(x => x.FullName);
            e.HasIndex(x => x.Status);
        });

        builder.Entity<StudentModality>(e =>
        {
            e.HasKey(x => new { x.StudentId, x.ModalityId });
            e.Property(x => x.Graduation).HasMaxLength(80);
            e.HasOne(x => x.Student).WithMany(s => s.Modalities).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Modality).WithMany().HasForeignKey(x => x.ModalityId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ClassGroup>(e =>
        {
            e.ToTable("Classes");
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Room).HasMaxLength(80);
            e.HasOne(x => x.Modality).WithMany().HasForeignKey(x => x.ModalityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Instructor).WithMany().HasForeignKey(x => x.InstructorId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<ClassSchedule>(e =>
        {
            e.HasOne(x => x.ClassGroup).WithMany(c => c.Schedules).HasForeignKey(x => x.ClassGroupId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ClassEnrollment>(e =>
        {
            e.HasIndex(x => new { x.ClassGroupId, x.StudentId }).IsUnique();
            e.HasOne(x => x.ClassGroup).WithMany(c => c.Enrollments).HasForeignKey(x => x.ClassGroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Student).WithMany(s => s.ClassEnrollments).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Subscription>(e =>
        {
            e.Property(x => x.PlanName).HasMaxLength(120).IsRequired();
            e.Property(x => x.MonthlyPrice).HasPrecision(10, 2);
            e.HasOne(x => x.Student).WithMany(s => s.Subscriptions).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.StudentId).HasFilter("\"Status\" = 1").IsUnique();
        });

        builder.Entity<Invoice>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(10, 2);
            e.Property(x => x.PlanName).HasMaxLength(120).IsRequired();
            e.Property(x => x.ReferenceMonth).HasMaxLength(7).IsRequired();
            e.HasIndex(x => new { x.StudentId, x.ReferenceMonth }).IsUnique();
            e.HasIndex(x => new { x.Status, x.DueDate });
            e.HasOne(x => x.Student).WithMany(s => s.Invoices).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Subscription).WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Payment>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(10, 2);
            e.HasOne(x => x.Invoice).WithMany(i => i.Payments).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<WhatsAppSettings>(e =>
        {
            e.Property(x => x.TemplateName).HasMaxLength(120).IsRequired();
            e.Property(x => x.TemplateLanguage).HasMaxLength(16).IsRequired();
            e.Property(x => x.ReminderDays).HasMaxLength(80).IsRequired();
        });

        builder.Entity<WhatsAppMessage>(e =>
        {
            e.Property(x => x.Phone).HasMaxLength(24).IsRequired();
            e.Property(x => x.TemplateName).HasMaxLength(120).IsRequired();
            e.Property(x => x.TemplateLanguage).HasMaxLength(16).IsRequired();
            e.Property(x => x.DedupeKey).HasMaxLength(160);
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => x.DedupeKey).IsUnique().HasFilter("\"DedupeKey\" IS NOT NULL");
            e.HasIndex(x => x.ProviderMessageId);
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Invoice).WithMany(i => i.WhatsAppMessages).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<ProcessedWebhookEvent>(e =>
        {
            e.Property(x => x.Provider).HasMaxLength(40).IsRequired();
            e.Property(x => x.EventId).HasMaxLength(200).IsRequired();
            e.Property(x => x.EventType).HasMaxLength(120).IsRequired();
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => new { x.Provider, x.EventId }).IsUnique();
        });

        builder.Entity<AuditLog>(e =>
        {
            e.Property(x => x.Action).HasMaxLength(120).IsRequired();
            e.Property(x => x.EntityType).HasMaxLength(80).IsRequired();
            e.Property(x => x.EntityId).HasMaxLength(120).IsRequired();
            e.Property(x => x.Details).HasColumnType("jsonb");
            e.HasIndex(x => x.Timestamp);
        });
    }
}
