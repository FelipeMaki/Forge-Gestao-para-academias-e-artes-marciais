using System.Net;
using System.Text.Json;

namespace Forge.Api.Tests;

public sealed class StudentsAndClassesTests
{
    [Fact]
    public async Task Student_crud_validates_input_filters_and_deactivates_related_records()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var planId = await TestData.PlanIdAsync(admin);
        var jiuJitsu = await TestData.ModalityIdAsync(admin, "Jiu-Jitsu");
        var boxe = await TestData.ModalityIdAsync(admin, "Boxe");

        // Validation
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/students", TestData.StudentPayload("Ana Clara Souza", "123", "ana@forge.test", planId, jiuJitsu, 10)),
            HttpStatusCode.BadRequest, "invalid phone");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/students", TestData.StudentPayload("A", "(11) 98765-0101", "ana@forge.test", planId, jiuJitsu, 10)),
            HttpStatusCode.BadRequest, "short name");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/students", TestData.StudentPayload("Ana Clara Souza", "(11) 98765-0101", "not-an-email", planId, jiuJitsu, 10)),
            HttpStatusCode.BadRequest, "invalid email");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/students", TestData.StudentPayload("Ana Clara Souza", "(11) 98765-0101", "ana@forge.test", planId, jiuJitsu, 32)),
            HttpStatusCode.BadRequest, "invalid due day");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/students", TestData.StudentPayload("Ana Clara Souza", "(11) 98765-0101", "ana@forge.test", planId, Guid.NewGuid(), 10)),
            HttpStatusCode.BadRequest, "unknown modality");

        // Create
        var created = await TestData.CreateStudentAsync(admin, "Ana Clara Souza", "(11) 98765-0101", "Ana@Forge.Test", planId, jiuJitsu, 10, true, graduation: "Faixa Azul");
        var studentId = created.GetProperty("id").GetGuid();
        Assert.Equal("+5511987650101", created.GetProperty("phone").GetString());
        Assert.Equal("ana@forge.test", created.GetProperty("email").GetString());
        Assert.Equal("Active", created.GetProperty("status").GetString());
        Assert.True(created.GetProperty("whatsAppOptIn").GetBoolean());
        Assert.Equal("Faixa Azul", created.GetProperty("modalities")[0].GetProperty("graduation").GetString());
        Assert.Equal("Musculação Mensal", created.GetProperty("subscription").GetProperty("planName").GetString());
        Assert.Equal(129.90m, created.GetProperty("subscription").GetProperty("monthlyPrice").GetDecimal());
        Assert.Equal(10, created.GetProperty("subscription").GetProperty("dueDay").GetInt32());

        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/students", TestData.StudentPayload("Outra Ana", "(11) 98765-0102", "ANA@forge.test", planId, jiuJitsu, 10)),
            HttpStatusCode.Conflict, "duplicate email case-insensitive");

        // Validation error body carries a message
        var badPhone = await admin.PostAsync("/api/students", TestData.StudentPayload("Ana Clara Souza", "123", "ana@forge.test", planId, jiuJitsu, 10));
        Assert.Contains("telefone", (await badPhone.Content.ReadAsStringAsync()).ToLowerInvariant());

        // Second student, inactive and without plan/modalities
        var second = await TestData.CreateStudentAsync(admin, "Bruno Ferreira Lima", "11 98765-0102", null, null, null, null, false, status: "Inactive");
        var secondId = second.GetProperty("id").GetGuid();
        Assert.Equal("+5511987650102", second.GetProperty("phone").GetString());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("subscription").ValueKind);
        Assert.Equal("Inactive", second.GetProperty("status").GetString());

        // List, search and filters
        var all = await admin.JsonAsync(await admin.GetAsync("/api/students?pageSize=50"));
        Assert.Equal(2, all.GetProperty("total").GetInt32());

        var byName = await admin.JsonAsync(await admin.GetAsync("/api/students?search=ana"));
        Assert.Equal(1, byName.GetProperty("total").GetInt32());
        Assert.Equal("Ana Clara Souza", byName.GetProperty("items")[0].GetProperty("fullName").GetString());

        var byPhone = await admin.JsonAsync(await admin.GetAsync("/api/students?search=987650101"));
        Assert.Equal(1, byPhone.GetProperty("total").GetInt32());

        var byStatus = await admin.JsonAsync(await admin.GetAsync("/api/students?status=active"));
        Assert.Equal(1, byStatus.GetProperty("total").GetInt32());

        var inactive = await admin.JsonAsync(await admin.GetAsync("/api/students?status=inactive"));
        Assert.Equal("Bruno Ferreira Lima", inactive.GetProperty("items")[0].GetProperty("fullName").GetString());

        var byModality = await admin.JsonAsync(await admin.GetAsync($"/api/students?modalityId={jiuJitsu}"));
        Assert.Equal(1, byModality.GetProperty("total").GetInt32());

        var byBoxe = await admin.JsonAsync(await admin.GetAsync($"/api/students?modalityId={boxe}"));
        Assert.Equal(0, byBoxe.GetProperty("total").GetInt32());

        var paged = await admin.JsonAsync(await admin.GetAsync("/api/students?page=2&pageSize=1"));
        Assert.Equal(2, paged.GetProperty("total").GetInt32());
        Assert.Single(paged.GetProperty("items").EnumerateArray());

        // Class enrollment links student and class
        var classResponse = await admin.PostAsync("/api/classes", TestData.ClassPayload("Jiu-Jitsu Teste", jiuJitsu, 5));
        await ForgeClient.AssertSuccessAsync(classResponse, "create class");
        var classId = (await admin.JsonAsync(classResponse)).GetProperty("id").GetGuid();
        var enroll = await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId });
        await ForgeClient.AssertStatusAsync(enroll, HttpStatusCode.OK, "enroll student");

        var studentDetail = await admin.JsonAsync(await admin.GetAsync($"/api/students/{studentId}"));
        Assert.Equal(1, studentDetail.GetProperty("classes").GetArrayLength());
        Assert.Equal("Jiu-Jitsu Teste", studentDetail.GetProperty("classes")[0].GetProperty("className").GetString());
        var classDetail = await admin.JsonAsync(await admin.GetAsync($"/api/classes/{classId}"));
        Assert.Equal(1, classDetail.GetProperty("enrolledCount").GetInt32());

        // Deactivate: cancels subscription and class enrollment
        var deactivate = await admin.PutAsync($"/api/students/{studentId}", TestData.StudentPayload(
            "Ana Clara Souza", "(11) 98765-0101", "ana@forge.test", null, jiuJitsu, 10, false, "Inactive", "Faixa Azul"));
        await ForgeClient.AssertStatusAsync(deactivate, HttpStatusCode.OK, "deactivate student");
        var deactivated = await admin.JsonAsync(deactivate);
        Assert.Equal("Inactive", deactivated.GetProperty("status").GetString());
        Assert.False(deactivated.GetProperty("whatsAppOptIn").GetBoolean());
        Assert.Equal(JsonValueKind.Null, deactivated.GetProperty("subscription").ValueKind);
        Assert.Equal(0, deactivated.GetProperty("classes").GetArrayLength());

        var classAfter = await admin.JsonAsync(await admin.GetAsync($"/api/classes/{classId}"));
        Assert.Equal(0, classAfter.GetProperty("enrolledCount").GetInt32());

        // DELETE is idempotent (soft delete)
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/students/{studentId}"), HttpStatusCode.NoContent, "delete inactive student");
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/students/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "delete unknown student");

        // Reactivate with a new plan
        var reactivate = await admin.PutAsync($"/api/students/{studentId}", TestData.StudentPayload(
            "Ana Clara Souza", "(11) 98765-0101", "ana@forge.test", planId, jiuJitsu, 15, true, "Active", "Faixa Roxa"));
        await ForgeClient.AssertStatusAsync(reactivate, HttpStatusCode.OK, "reactivate student");
        var reactivated = await admin.JsonAsync(reactivate);
        Assert.Equal("Active", reactivated.GetProperty("status").GetString());
        Assert.True(reactivated.GetProperty("whatsAppOptIn").GetBoolean());
        Assert.Equal(15, reactivated.GetProperty("subscription").GetProperty("dueDay").GetInt32());
        Assert.Equal("Faixa Roxa", reactivated.GetProperty("modalities")[0].GetProperty("graduation").GetString());

        await ForgeClient.AssertStatusAsync(await admin.GetAsync($"/api/students/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "unknown student detail");
    }

    [Fact]
    public async Task Classes_enforce_schedule_validation_capacity_and_enrollment_rules()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();
        var planId = await TestData.PlanIdAsync(admin);
        var muayThai = await TestData.ModalityIdAsync(admin, "Muay Thai");

        var ana = await TestData.CreateStudentAsync(admin, "Ana Clara Souza", "+5511987650111", "ana@forge.test", planId, muayThai, 10);
        var bruno = await TestData.CreateStudentAsync(admin, "Bruno Ferreira Lima", "+5511987650112", "bruno@forge.test", planId, muayThai, 10);
        var inactive = await TestData.CreateStudentAsync(admin, "Carla Inativa", "+5511987650113", "carla@forge.test", null, null, null, false, status: "Inactive");
        var anaId = ana.GetProperty("id").GetGuid();
        var brunoId = bruno.GetProperty("id").GetGuid();
        var inactiveId = inactive.GetProperty("id").GetGuid();

        // Validation
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/classes", new { name = "Sem Horário", modalityId = muayThai, capacity = 10, isActive = true, schedules = Array.Empty<object>() }),
            HttpStatusCode.BadRequest, "class without schedules");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/classes", TestData.ClassPayload("Horário Invertido", muayThai, 10, 1, "20:00", "19:00")),
            HttpStatusCode.BadRequest, "class with end before start");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/classes", new
            {
                name = "Horário Duplicado", modalityId = muayThai, capacity = 10, isActive = true,
                schedules = new[]
                {
                    new { dayOfWeek = 1, startTime = "19:00", endTime = "20:00" },
                    new { dayOfWeek = 1, startTime = "19:00", endTime = "21:00" },
                },
            }),
            HttpStatusCode.BadRequest, "class with duplicated schedule");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/classes", TestData.ClassPayload("Dia Inválido", muayThai, 10, 9)),
            HttpStatusCode.BadRequest, "class with invalid weekday");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/classes", TestData.ClassPayload("Sem Modalidade", Guid.NewGuid(), 10)),
            HttpStatusCode.BadRequest, "class with unknown modality");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/classes", TestData.ClassPayload("Capacidade Zero", muayThai, 0)),
            HttpStatusCode.BadRequest, "class with zero capacity");
        await ForgeClient.AssertStatusAsync(
            await admin.PostAsync("/api/classes", new { name = "Instrutor Fantasma", modalityId = muayThai, instructorId = Guid.NewGuid(), capacity = 10, isActive = true, schedules = new[] { new { dayOfWeek = 1, startTime = "08:00", endTime = "09:00" } } }),
            HttpStatusCode.BadRequest, "class with unknown instructor");

        // Create capacity 1
        var createResponse = await admin.PostAsync("/api/classes", TestData.ClassPayload("Muay Thai Iniciante", muayThai, 1, 3, "19:00", "20:00"));
        await ForgeClient.AssertStatusAsync(createResponse, HttpStatusCode.Created, "create class");
        var classJson = await admin.JsonAsync(createResponse);
        var classId = classJson.GetProperty("id").GetGuid();
        Assert.Equal("Muay Thai", classJson.GetProperty("modalityName").GetString());
        Assert.Equal(0, classJson.GetProperty("enrolledCount").GetInt32());
        Assert.Equal("19:00", classJson.GetProperty("schedules")[0].GetProperty("startTime").GetString());

        // Capacity enforcement
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId = anaId }), HttpStatusCode.OK, "enroll first student");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId = anaId }), HttpStatusCode.Conflict, "duplicate enrollment");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId = brunoId }), HttpStatusCode.Conflict, "enroll beyond capacity");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId = inactiveId }), HttpStatusCode.BadRequest, "enroll inactive student");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId = Guid.NewGuid() }), HttpStatusCode.NotFound, "enroll unknown student");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/classes/{Guid.NewGuid()}/enrollments", new { studentId = anaId }), HttpStatusCode.NotFound, "enroll in unknown class");

        var classDetail = await admin.JsonAsync(await admin.GetAsync($"/api/classes/{classId}"));
        Assert.Equal(1, classDetail.GetProperty("enrolledCount").GetInt32());
        Assert.Equal("Ana Clara Souza", classDetail.GetProperty("students")[0].GetProperty("fullName").GetString());

        // Cannot reduce capacity below current enrollments
        await ForgeClient.AssertStatusAsync(
            await admin.PutAsync($"/api/classes/{classId}", TestData.ClassPayload("Muay Thai Iniciante", muayThai, 2, 4, "18:00", "19:30")),
            HttpStatusCode.OK, "update class capacity and schedule");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId = brunoId }), HttpStatusCode.OK, "enroll second student");

        var shrink = await admin.PutAsync($"/api/classes/{classId}", TestData.ClassPayload("Muay Thai Iniciante", muayThai, 1, 4, "18:00", "19:30"));
        await ForgeClient.AssertStatusAsync(shrink, HttpStatusCode.BadRequest, "shrink capacity below enrollments");
        Assert.Contains("matriculados", (await shrink.Content.ReadAsStringAsync()).ToLowerInvariant());

        var updatedClass = await admin.JsonAsync(await admin.GetAsync($"/api/classes/{classId}"));
        Assert.Equal(2, updatedClass.GetProperty("enrolledCount").GetInt32());
        Assert.Equal("Thursday", updatedClass.GetProperty("schedules")[0].GetProperty("dayOfWeek").GetString());
        Assert.Equal("18:00", updatedClass.GetProperty("schedules")[0].GetProperty("startTime").GetString());
        Assert.Equal("19:30", updatedClass.GetProperty("schedules")[0].GetProperty("endTime").GetString());

        // Unenroll frees a seat and re-enrollment reactivates the same record
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/classes/{classId}/enrollments/{anaId}"), HttpStatusCode.NoContent, "unenroll student");
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/classes/{classId}/enrollments/{anaId}"), HttpStatusCode.NoContent, "unenroll idempotent");
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/classes/{classId}/enrollments/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "unenroll unknown student");

        var afterUnenroll = await admin.JsonAsync(await admin.GetAsync($"/api/classes/{classId}"));
        Assert.Equal(1, afterUnenroll.GetProperty("enrolledCount").GetInt32());
        Assert.Equal("Bruno Ferreira Lima", afterUnenroll.GetProperty("students")[0].GetProperty("fullName").GetString());

        // Re-enrollment reactivates Ana's previous record and fills the class again (capacity 2)
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId = anaId }), HttpStatusCode.OK, "re-enroll student");
        var afterReenroll = await admin.JsonAsync(await admin.GetAsync($"/api/classes/{classId}"));
        Assert.Equal(2, afterReenroll.GetProperty("enrolledCount").GetInt32());
        Assert.Equal(2, afterReenroll.GetProperty("students").GetArrayLength());

        var diego = await TestData.CreateStudentAsync(admin, "Diego Santos Alves", "+5511987650114", "diego@forge.test", planId, muayThai, 10);
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId = diego.GetProperty("id").GetGuid() }), HttpStatusCode.Conflict, "class is full again");

        // Inactive class rejects enrollments
        await ForgeClient.AssertStatusAsync(
            await admin.PutAsync($"/api/classes/{classId}", TestData.ClassPayload("Muay Thai Iniciante", muayThai, 3, 4, "18:00", "19:30", isActive: false)),
            HttpStatusCode.OK, "deactivate class");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync($"/api/classes/{classId}/enrollments", new { studentId = anaId }), HttpStatusCode.BadRequest, "enroll in inactive class");

        // Filters and list
        var activeList = await admin.JsonAsync(await admin.GetAsync("/api/classes?status=active"));
        Assert.Equal(0, activeList.GetArrayLength());
        var inactiveList = await admin.JsonAsync(await admin.GetAsync("/api/classes?status=inactive&search=muay"));
        Assert.Equal(1, inactiveList.GetArrayLength());
        var byModality = await admin.JsonAsync(await admin.GetAsync($"/api/classes?modalityId={muayThai}"));
        Assert.Equal(1, byModality.GetArrayLength());
        await ForgeClient.AssertStatusAsync(await admin.GetAsync($"/api/classes/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "unknown class");
    }

    [Fact]
    public async Task Catalog_and_gym_settings_admin_crud_respect_validation()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();

        // Modalities
        var newModality = await admin.PostAsync("/api/modalities", new { name = "Kickboxing", type = "MartialArt", color = "#123456", sortOrder = 7, isActive = true });
        await ForgeClient.AssertStatusAsync(newModality, HttpStatusCode.Created, "create modality");
        var modalityId = (await admin.JsonAsync(newModality)).GetProperty("id").GetGuid();
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/modalities", new { name = "kickboxing", type = "MartialArt", color = "#123456", sortOrder = 8, isActive = true }), HttpStatusCode.Conflict, "duplicate modality");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/modalities", new { name = "Boxe Chinês", type = "MartialArt", color = "red", sortOrder = 8, isActive = true }), HttpStatusCode.BadRequest, "invalid color");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync($"/api/modalities/{modalityId}", new { name = "Kickboxing K1", type = "MartialArt", color = "#654321", sortOrder = 7, isActive = true }), HttpStatusCode.OK, "update modality");

        // Plans
        var newPlan = await admin.PostAsync("/api/plans", new { name = "Plano Anual", description = "Cobrança mensal com fidelidade.", monthlyPrice = 199.90m, isActive = true });
        await ForgeClient.AssertStatusAsync(newPlan, HttpStatusCode.Created, "create plan");
        var createdPlan = await admin.JsonAsync(newPlan);
        var planId = createdPlan.GetProperty("id").GetGuid();
        Assert.Equal(199.90m, createdPlan.GetProperty("monthlyPrice").GetDecimal());
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/plans", new { name = "Plano Anual", monthlyPrice = 199.90m, isActive = true }), HttpStatusCode.Conflict, "duplicate plan");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/plans", new { name = "Plano Zero", monthlyPrice = 0m, isActive = true }), HttpStatusCode.BadRequest, "zero price");
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/plans", new { name = "Plano Centavos", monthlyPrice = 10.999m, isActive = true }), HttpStatusCode.BadRequest, "more than two decimals");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync($"/api/plans/{planId}", new { name = "Plano Anual Plus", description = "Atualizado", monthlyPrice = 209.90m, isActive = true }), HttpStatusCode.OK, "update plan");

        // Instructors
        var instructor = await admin.PostAsync("/api/instructors", new { name = "Mestre Teste", phone = "(11) 98765-0001", email = "mestre@forge.test", isActive = true });
        await ForgeClient.AssertStatusAsync(instructor, HttpStatusCode.Created, "create instructor");
        var instructorJson = await admin.JsonAsync(instructor);
        Assert.Equal("+5511987650001", instructorJson.GetProperty("phone").GetString());
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/instructors", new { name = "Mestre Teste", email = "email-invalido", isActive = true }), HttpStatusCode.BadRequest, "invalid instructor email");
        await ForgeClient.AssertStatusAsync(await admin.PutAsync($"/api/instructors/{instructorJson.GetProperty("id").GetGuid()}", new { name = "Mestre Atualizado", phone = (string?)null, email = (string?)null, isActive = true }), HttpStatusCode.OK, "update instructor");

        // Gym settings change the default due day for new students
        var gymUpdate = await admin.PutAsync("/api/settings/gym", new
        {
            name = "Forge Unidade Centro",
            legalName = "Forge Academia Ltda.",
            document = "12.345.678/0001-90",
            phone = "(11) 98765-0000",
            email = "contato@forge.test",
            address = "Rua Principal, 100",
            city = "São Paulo",
            state = "sp",
            zipCode = "01000-000",
            defaultDueDay = 7,
        });
        await ForgeClient.AssertStatusAsync(gymUpdate, HttpStatusCode.OK, "update gym settings");
        var gym = await admin.JsonAsync(gymUpdate);
        Assert.Equal("Forge Unidade Centro", gym.GetProperty("name").GetString());
        Assert.Equal("SP", gym.GetProperty("state").GetString());
        Assert.Equal("+5511987650000", gym.GetProperty("phone").GetString());
        Assert.Equal(7, gym.GetProperty("defaultDueDay").GetInt32());

        await ForgeClient.AssertStatusAsync(
            await admin.PutAsync("/api/settings/gym", new { name = "Forge", email = "invalido", defaultDueDay = 10 }),
            HttpStatusCode.BadRequest, "gym settings invalid email");
        await ForgeClient.AssertStatusAsync(
            await admin.PutAsync("/api/settings/gym", new { name = "Forge", defaultDueDay = 32 }),
            HttpStatusCode.BadRequest, "gym settings invalid due day");

        var jiuJitsu = await TestData.ModalityIdAsync(admin, "Jiu-Jitsu");
        var student = await TestData.CreateStudentAsync(admin, "Aluno Vencimento Padrão", "+5511987650123", null, planId, jiuJitsu, null);
        Assert.Equal(7, student.GetProperty("subscription").GetProperty("dueDay").GetInt32());

        // Billing settings start without Pix and expose a preview QR Code only after configuration.
        var billingDefaults = await admin.JsonAsync(await admin.GetAsync("/api/settings/billing"));
        Assert.False(billingDefaults.GetProperty("configured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, billingDefaults.GetProperty("pixKeyType").ValueKind);
        Assert.Equal(JsonValueKind.Null, billingDefaults.GetProperty("pixKey").ValueKind);
        Assert.Equal(JsonValueKind.Null, billingDefaults.GetProperty("pixHolderName").ValueKind);
        Assert.Equal(JsonValueKind.Null, billingDefaults.GetProperty("pixCity").ValueKind);
        Assert.Equal(JsonValueKind.Null, billingDefaults.GetProperty("preview").ValueKind);

        await TestData.ConfigurePixAsync(admin, "email", "financeiro@forge.test", "Forge Academia", "São Paulo");
        var billing = await admin.JsonAsync(await admin.GetAsync("/api/settings/billing"));
        Assert.True(billing.GetProperty("configured").GetBoolean());
        Assert.Equal("email", billing.GetProperty("pixKeyType").GetString());
        Assert.Equal("financeiro@forge.test", billing.GetProperty("pixKey").GetString());
        Assert.Equal("Forge Academia", billing.GetProperty("pixHolderName").GetString());
        Assert.Equal("São Paulo", billing.GetProperty("pixCity").GetString());
        var preview = billing.GetProperty("preview");
        Assert.StartsWith("000201", preview.GetProperty("payload").GetString());
        Assert.Contains("financeiro@forge.test", preview.GetProperty("payload").GetString());
        Assert.StartsWith("data:image/png;base64,", preview.GetProperty("qrCodeDataUrl").GetString());
    }

    [Fact]
    public async Task Catalog_delete_removes_only_unused_items_and_preserves_history()
    {
        using var factory = new ForgeApiFactory();
        var admin = await new ForgeClient(factory).LoginAdminAsync();

        var modality = await admin.PostAsync("/api/modalities", new { name = "Kickboxing Descartável", type = "MartialArt", color = "#334455", sortOrder = 11, isActive = true });
        await ForgeClient.AssertStatusAsync(modality, HttpStatusCode.Created, "create disposable modality");
        var modalityId = (await admin.JsonAsync(modality)).GetProperty("id").GetGuid();

        var plan = await admin.PostAsync("/api/plans", new { name = "Plano Descartável", description = (string?)null, monthlyPrice = 59.90m, isActive = true });
        await ForgeClient.AssertStatusAsync(plan, HttpStatusCode.Created, "create disposable plan");
        var planId = (await admin.JsonAsync(plan)).GetProperty("id").GetGuid();

        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/modalities/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "delete unknown modality");
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/plans/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "delete unknown plan");

        // Unused records can be deleted; a second delete returns 404.
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/modalities/{modalityId}"), HttpStatusCode.NoContent, "delete unused modality");
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/modalities/{modalityId}"), HttpStatusCode.NotFound, "delete modality twice");
        var remainingModalities = await admin.JsonAsync(await admin.GetAsync("/api/modalities"));
        Assert.DoesNotContain(remainingModalities.EnumerateArray(), m => m.GetProperty("id").GetGuid() == modalityId);

        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/plans/{planId}"), HttpStatusCode.NoContent, "delete unused plan");
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/plans/{planId}"), HttpStatusCode.NotFound, "delete plan twice");
        var remainingPlans = await admin.JsonAsync(await admin.GetAsync("/api/plans"));
        Assert.DoesNotContain(remainingPlans.EnumerateArray(), p => p.GetProperty("id").GetGuid() == planId);

        // Records referenced by students/subscriptions keep their history.
        var jiuJitsu = await TestData.ModalityIdAsync(admin, "Jiu-Jitsu");
        var usedPlanId = await TestData.PlanIdAsync(admin);
        var student = await TestData.CreateStudentAsync(admin, "Aluna Catálogo Preservado", "+5511987650124", null, usedPlanId, jiuJitsu, 10);
        Assert.Equal("Active", student.GetProperty("status").GetString());
        var studentId = student.GetProperty("id").GetGuid();

        var conflictModality = await admin.DeleteAsync($"/api/modalities/{jiuJitsu}");
        await ForgeClient.AssertStatusAsync(conflictModality, HttpStatusCode.Conflict, "delete modality linked to student");
        Assert.Contains("vinculada", (await admin.JsonAsync(conflictModality)).GetProperty("message").GetString());

        var conflictPlan = await admin.DeleteAsync($"/api/plans/{usedPlanId}");
        await ForgeClient.AssertStatusAsync(conflictPlan, HttpStatusCode.Conflict, "delete plan linked to subscription");
        Assert.Contains("vinculado", (await admin.JsonAsync(conflictPlan)).GetProperty("message").GetString());

        var studentAfter = await admin.JsonAsync(await admin.GetAsync($"/api/students/{studentId}"));
        Assert.Equal(usedPlanId, studentAfter.GetProperty("subscription").GetProperty("planId").GetGuid());
        Assert.Contains((await admin.JsonAsync(await admin.GetAsync("/api/modalities"))).EnumerateArray(), m => m.GetProperty("id").GetGuid() == jiuJitsu);
        Assert.Contains((await admin.JsonAsync(await admin.GetAsync("/api/plans"))).EnumerateArray(), p => p.GetProperty("id").GetGuid() == usedPlanId);

        // A modality referenced only by a class is protected as well.
        var classModality = await admin.PostAsync("/api/modalities", new { name = "Muay Thai Catálogo", type = "MartialArt", color = "#445566", sortOrder = 12, isActive = true });
        await ForgeClient.AssertStatusAsync(classModality, HttpStatusCode.Created, "create class-only modality");
        var classModalityId = (await admin.JsonAsync(classModality)).GetProperty("id").GetGuid();
        await ForgeClient.AssertStatusAsync(await admin.PostAsync("/api/classes", TestData.ClassPayload("Turma Catálogo", classModalityId)), HttpStatusCode.Created, "create class using modality");
        await ForgeClient.AssertStatusAsync(await admin.DeleteAsync($"/api/modalities/{classModalityId}"), HttpStatusCode.Conflict, "delete modality linked to class");

        var audit = await admin.JsonAsync(await admin.GetAsync("/api/audit?limit=100"));
        var actions = audit.EnumerateArray().Select(a => a.GetProperty("action").GetString()).ToList();
        Assert.Contains("modality.delete", actions);
        Assert.Contains("plan.delete", actions);
    }
}
