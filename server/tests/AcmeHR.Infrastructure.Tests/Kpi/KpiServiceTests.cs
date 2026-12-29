using AcmeHR.Application.Common;
using AcmeHR.Application.Kpi;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Kpi;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Kpi;

public class KpiServiceTests
{
    private const string TestSignaturePngBase64 =
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    private static CreateKpiTemplateRequest SampleTemplateRequest() => new(
        "Engineering Foreman",
        [
            new CreateKpiTemplateCategoryRequest("SAFETY & HEALTH", [
                new CreateKpiTemplateItemRequest("Attend daily internal safety meeting (INVOCOM)", null),
                new CreateKpiTemplateItemRequest("Submit VFL", null),
            ]),
            new CreateKpiTemplateCategoryRequest("QUALITY & QUANTITY BLAST", [
                new CreateKpiTemplateItemRequest("Work Attendance (timesheet)", "Daily"),
                new CreateKpiTemplateItemRequest("Conduct emergency drills", "Weekly"),
            ]),
        ]);

    private static async Task<(KpiTemplate Template, Employee Employee, Employee Manager, Employee Officer, Employee Engineer, Employee Hr, KpiService Service, Persistence.ApplicationDbContext DbContext)>
        SeedAppraisalFixtureAsync()
    {
        var dbContext = TestDbContextFactory.Create();
        var service = new KpiService(dbContext);

        var hr = dbContext.AddEmployee(EmployeeRole.HR, "HR-1");
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager, "LM-1");
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        employee.ManagerId = manager.Id;
        var officer = dbContext.AddEmployee(EmployeeRole.Employee, "OFFICER-1");
        var engineer = dbContext.AddEmployee(EmployeeRole.Employee, "ENGINEER-1");
        await dbContext.SaveChangesAsync();

        var templateResult = await service.CreateTemplateAsync(SampleTemplateRequest());
        Assert.True(templateResult.Succeeded);

        var template = await dbContext.KpiTemplates.FindAsync(templateResult.Value!.Id);

        return (template!, employee, manager, officer, engineer, hr, service, dbContext);
    }

    [Fact]
    public async Task CreateTemplate_SnapshotsCategoriesAndItemsInOrder()
    {
        var dbContext = TestDbContextFactory.Create();
        var service = new KpiService(dbContext);

        var result = await service.CreateTemplateAsync(SampleTemplateRequest());

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Value!.Categories.Count);
        Assert.Equal("SAFETY & HEALTH", result.Value.Categories[0].Name);
        Assert.Equal(2, result.Value.Categories[0].Items.Count);
        Assert.Equal("Daily", result.Value.Categories[1].Items[0].SubGroupLabel);
    }

    [Fact]
    public async Task CreateAppraisal_SnapshotsAllTemplateItems()
    {
        var (template, employee, _, officer, engineer, _, service, _) = await SeedAppraisalFixtureAsync();

        var result = await service.CreateAppraisalAsync(
            employee.Id,
            new CreateKpiAppraisalRequest("EMP-1", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null));

        Assert.True(result.Succeeded);
        Assert.Equal(4, result.Value!.Items.Count);
        Assert.Equal("InProgress", result.Value.Status);
    }

    [Fact]
    public async Task CreateAppraisal_UnknownEmployeeNumber_Fails()
    {
        var (template, employee, _, _, _, _, service, _) = await SeedAppraisalFixtureAsync();

        var result = await service.CreateAppraisalAsync(
            employee.Id,
            new CreateKpiAppraisalRequest("DOES-NOT-EXIST", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task SubmitCheckpointScores_ByEmployeesManager_UpdatesRollup()
    {
        var (template, employee, manager, _, _, _, service, _) = await SeedAppraisalFixtureAsync();

        var created = await service.CreateAppraisalAsync(
            employee.Id,
            new CreateKpiAppraisalRequest("EMP-1", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null));
        var itemIds = created.Value!.Items.Select(i => i.Id).ToList();

        var scoreEntries = itemIds.Select(id => new KpiItemScoreEntry(id, 3, "Great")).ToList();
        var result = await service.SubmitCheckpointScoresAsync(
            created.Value.Id, manager.Id, new SubmitCheckpointScoresRequest(1, scoreEntries));

        Assert.True(result.Succeeded);
        Assert.Equal(100.0, result.Value!.OverallScorePercent);
    }

    [Fact]
    public async Task SubmitCheckpointScores_ByUnrelatedEmployee_Fails()
    {
        var (template, employee, _, _, _, _, service, dbContext) = await SeedAppraisalFixtureAsync();
        var stranger = dbContext.AddEmployee(EmployeeRole.Employee, "STRANGER-1");
        await dbContext.SaveChangesAsync();

        var created = await service.CreateAppraisalAsync(
            employee.Id,
            new CreateKpiAppraisalRequest("EMP-1", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null));
        var itemId = created.Value!.Items[0].Id;

        var result = await service.SubmitCheckpointScoresAsync(
            created.Value.Id, stranger.Id, new SubmitCheckpointScoresRequest(1, [new KpiItemScoreEntry(itemId, 2, null)]));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task SignOff_FullTwoStageFlow_ReachesFinalized()
    {
        var (template, employee, _, officer, engineer, _, service, _) = await SeedAppraisalFixtureAsync();

        var created = await service.CreateAppraisalAsync(
            employee.Id,
            new CreateKpiAppraisalRequest("EMP-1", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null));

        var officerSign = await service.SignAsBlastingOfficerAsync(
            created.Value!.Id, officer.Id, new SignKpiAppraisalRequest(TestSignaturePngBase64));
        Assert.True(officerSign.Succeeded);
        Assert.Equal("PendingBlastingEngineerSignOff", officerSign.Value!.Status);

        var engineerSign = await service.SignAsBlastingEngineerAsync(
            created.Value.Id, engineer.Id, new SignKpiAppraisalRequest(TestSignaturePngBase64));
        Assert.True(engineerSign.Succeeded);
        Assert.Equal("Finalized", engineerSign.Value!.Status);
        Assert.NotNull(engineerSign.Value.FinalizedAtUtc);
    }

    private static async Task<Guid> CreateAppraisalAsync(KpiService service, KpiTemplate template, Employee creator)
    {
        var created = await service.CreateAppraisalAsync(
            creator.Id,
            new CreateKpiAppraisalRequest("EMP-1", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null));
        return created.Value!.Id;
    }

    [Fact]
    public async Task SignOff_ByTheAssignedPeople_NamesThemAsTheSigners()
    {
        var (template, _, _, officer, engineer, hr, service, _) = await SeedAppraisalFixtureAsync();
        var appraisalId = await CreateAppraisalAsync(service, template, hr);

        await service.SignAsBlastingOfficerAsync(appraisalId, officer.Id, new SignKpiAppraisalRequest(TestSignaturePngBase64));
        var signed = await service.SignAsBlastingEngineerAsync(appraisalId, engineer.Id, new SignKpiAppraisalRequest(TestSignaturePngBase64));

        Assert.Equal(officer.FullName, signed.Value!.BlastingOfficerSignedByName);
        Assert.Equal(engineer.FullName, signed.Value.BlastingEngineerSignedByName);
        Assert.NotNull(officer.SignatureImageData); // their first drawing is kept for next time
        var summary = Assert.Single(await service.GetAllAppraisalsAsync());
        Assert.Equal(
            [$"{officer.FullName} (Blasting Officer)", $"{engineer.FullName} (Blasting Engineer)"], summary.SignedOffBy);
    }

    [Fact]
    public async Task SignOff_ByHRInSomeonesPlace_IsRecordedAsHRAndNeverTouchesTheirSignature()
    {
        var (template, _, _, officer, engineer, hr, service, dbContext) = await SeedAppraisalFixtureAsync();
        hr.FirstName = "Naledi";
        byte[] engineersOwnSignature = [1, 2, 3];
        engineer.SignatureImageData = engineersOwnSignature;
        await dbContext.SaveChangesAsync();
        var appraisalId = await CreateAppraisalAsync(service, template, hr);

        var officerStage = await service.SignAsBlastingOfficerAsync(appraisalId, hr.Id, new SignKpiAppraisalRequest(TestSignaturePngBase64));
        var engineerStage = await service.SignAsBlastingEngineerAsync(appraisalId, hr.Id, new SignKpiAppraisalRequest(null));

        Assert.True(officerStage.Succeeded);
        Assert.True(engineerStage.Succeeded);
        Assert.Equal(hr.FullName, engineerStage.Value!.BlastingOfficerSignedByName);
        Assert.Equal(hr.FullName, engineerStage.Value.BlastingEngineerSignedByName);
        // The assigned names don't change, so it stays clear who should have signed.
        Assert.Equal(officer.FullName, engineerStage.Value.BlastingOfficerName);

        // HR's drawing belongs to HR. The officer still has none on file; the engineer keeps their own.
        Assert.NotNull(hr.SignatureImageData);
        Assert.Null(officer.SignatureImageData);
        Assert.Equal(engineersOwnSignature, engineer.SignatureImageData);

        var stored = await dbContext.KpiAppraisals.FindAsync(appraisalId);
        Assert.Equal(hr.SignatureImageData, stored!.BlastingOfficerSignatureImageData);
        Assert.Equal(hr.SignatureImageData, stored.BlastingEngineerSignatureImageData);
        Assert.Equal(hr.Id, stored.BlastingOfficerSignedByEmployeeId);
        Assert.Equal(hr.Id, stored.BlastingEngineerSignedByEmployeeId);

        var summary = Assert.Single(await service.GetAllAppraisalsAsync());
        Assert.Equal(
            [
                $"{hr.FullName} on behalf of {officer.FullName} (Blasting Officer)",
                $"{hr.FullName} on behalf of {engineer.FullName} (Blasting Engineer)",
            ],
            summary.SignedOffBy);
        Assert.True((await service.GenerateAppraisalPdfAsync(appraisalId, hr.Id)).Succeeded);
    }

    [Fact]
    public async Task SignOff_ByHROnTheirOwnAppraisal_IsRefusedInSomeoneElsesPlace()
    {
        var (template, _, _, _, _, hr, service, _) = await SeedAppraisalFixtureAsync();
        var created = await service.CreateAppraisalAsync(
            hr.Id, new CreateKpiAppraisalRequest("HR-1", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null));

        var result = await service.SignAsBlastingOfficerAsync(
            created.Value!.Id, hr.Id, new SignKpiAppraisalRequest(TestSignaturePngBase64));

        Assert.False(result.Succeeded);
        Assert.Null(hr.SignatureImageData);
    }

    [Fact]
    public async Task SignOff_FromBeforeSignersWereRecorded_StillShowsTheAssignedName()
    {
        var (template, _, _, officer, _, hr, service, dbContext) = await SeedAppraisalFixtureAsync();
        var appraisalId = await CreateAppraisalAsync(service, template, hr);
        var stored = await dbContext.KpiAppraisals.FindAsync(appraisalId);
        stored!.BlastingOfficerSignedAtUtc = DateTime.UtcNow.AddMonths(-3);
        await dbContext.SaveChangesAsync();

        var detail = await service.GetAppraisalByIdAsync(appraisalId, hr.Id);
        Assert.Null(detail.Value!.BlastingOfficerSignedByName);
        Assert.Equal([$"{officer.FullName} (Blasting Officer)"], Assert.Single(await service.GetAllAppraisalsAsync()).SignedOffBy);
    }

    [Fact]
    public async Task SignAsBlastingOfficer_ByWrongEmployee_Fails()
    {
        var (template, employee, _, _, _, _, service, dbContext) = await SeedAppraisalFixtureAsync();
        var stranger = dbContext.AddEmployee(EmployeeRole.Employee, "STRANGER-2");
        await dbContext.SaveChangesAsync();

        var created = await service.CreateAppraisalAsync(
            employee.Id,
            new CreateKpiAppraisalRequest("EMP-1", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null));

        var result = await service.SignAsBlastingOfficerAsync(
            created.Value!.Id, stranger.Id, new SignKpiAppraisalRequest(null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task SignAsBlastingEngineer_BeforeOfficerSigns_Fails()
    {
        var (template, employee, _, _, engineer, _, service, _) = await SeedAppraisalFixtureAsync();

        var created = await service.CreateAppraisalAsync(
            employee.Id,
            new CreateKpiAppraisalRequest("EMP-1", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null));

        var result = await service.SignAsBlastingEngineerAsync(
            created.Value!.Id, engineer.Id, new SignKpiAppraisalRequest(null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task UpdateTemplate_ReplacesItsItemsAndLeavesAppraisalsAsTheyWere()
    {
        var (template, _, _, _, _, hr, service, dbContext) = await SeedAppraisalFixtureAsync();
        var appraisalId = await CreateAppraisalAsync(service, template, hr);

        var updated = await service.UpdateTemplateAsync(template.Id, new CreateKpiTemplateRequest(
            "Senior Engineering Foreman",
            [new CreateKpiTemplateCategoryRequest("PRODUCTION", [new CreateKpiTemplateItemRequest("Meet the drilling target", null)])]));

        Assert.True(updated.Succeeded, updated.Error);
        var saved = (await service.GetTemplateByIdAsync(template.Id)).Value!;
        Assert.Equal("Senior Engineering Foreman", saved.Designation);
        Assert.Equal("Meet the drilling target", Assert.Single(Assert.Single(saved.Categories).Items).Description);
        Assert.Equal(1, dbContext.KpiTemplateItems.Count());

        var appraisal = (await service.GetAppraisalByIdAsync(appraisalId, hr.Id)).Value!;
        Assert.Equal(
            ["Attend daily internal safety meeting (INVOCOM)", "Submit VFL", "Work Attendance (timesheet)", "Conduct emergency drills"],
            appraisal.Items.Select(i => i.Description));
    }

    [Fact]
    public async Task CreateAppraisal_EmployeeNumbersCanBeTypedInAnyCase()
    {
        var (template, employee, _, _, _, hr, service, _) = await SeedAppraisalFixtureAsync();

        var result = await service.CreateAppraisalAsync(hr.Id, new CreateKpiAppraisalRequest(
            " emp-1 ", template.Id, "2026", null, "officer-1", "Engineer-1", null, null, null, null));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(employee.Id, result.Value!.EmployeeId);
    }

    [Fact]
    public async Task CreateAppraisal_WithATemplateOrPeopleNoLongerInUse_IsRefused()
    {
        var (template, employee, _, officer, engineer, hr, service, dbContext) = await SeedAppraisalFixtureAsync();
        async Task<string?> RefusalAsync()
        {
            var result = await service.CreateAppraisalAsync(hr.Id, new CreateKpiAppraisalRequest(
                "EMP-1", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null));
            Assert.Empty(dbContext.KpiAppraisals);
            return result.Error;
        }

        foreach (var (person, refusal) in new[]
        {
            (employee, "The account of Test Employee has been deactivated."),
            (officer, "The account of Test Employee has been deactivated, so they can't sign as Blasting Officer."),
            (engineer, "The account of Test Employee has been deactivated, so they can't sign as Blasting Engineer."),
        })
        {
            person.IsActive = false;
            await dbContext.SaveChangesAsync();
            Assert.Equal(refusal, await RefusalAsync());
            person.IsActive = true;
        }

        await service.DeactivateTemplateAsync(template.Id);
        Assert.Equal("This KPI template is no longer in use.", await RefusalAsync());
    }

    [Theory]
    [InlineData("EMP-1", "ENGINEER-1", "Test Employee can't sign their own appraisal as Blasting Officer.")]
    [InlineData("OFFICER-1", "emp-1", "Test Employee can't sign their own appraisal as Blasting Engineer.")]
    public async Task CreateAppraisal_WithTheEmployeeThemselvesAsSigner_IsRefused(string officer, string engineer, string refusal)
    {
        var (template, _, _, _, _, hr, service, _) = await SeedAppraisalFixtureAsync();

        var result = await service.CreateAppraisalAsync(
            hr.Id, new CreateKpiAppraisalRequest("EMP-1", template.Id, "2026", null, officer, engineer, null, null, null, null));

        Assert.Equal(refusal, result.Error);
    }

    [Fact]
    public async Task Scoring_YourOwnAppraisal_IsRefusedEvenForHR()
    {
        var (template, _, _, _, _, hr, service, _) = await SeedAppraisalFixtureAsync();
        var own = (await service.CreateAppraisalAsync(hr.Id, new CreateKpiAppraisalRequest(
            "HR-1", template.Id, "2026", null, "OFFICER-1", "ENGINEER-1", null, null, null, null))).Value!;

        var scores = await service.SubmitCheckpointScoresAsync(
            own.Id, hr.Id, new SubmitCheckpointScoresRequest(1, [new KpiItemScoreEntry(own.Items[0].Id, 3, null)]));
        var flags = await service.SetItemFlagsAsync(
            own.Id, hr.Id, new SetItemFlagsRequest([new KpiItemFlagEntry(own.Items[0].Id, true, true)]));

        Assert.Equal("You cannot score your own appraisal.", scores.Error);
        Assert.Equal("You cannot score your own appraisal.", flags.Error);
    }

    [Fact]
    public async Task Scoring_WithoutAScore_TakesTheEarlierOneAway()
    {
        var (template, _, manager, _, _, hr, service, _) = await SeedAppraisalFixtureAsync();
        var appraisalId = await CreateAppraisalAsync(service, template, hr);
        var itemId = (await service.GetAppraisalByIdAsync(appraisalId, hr.Id)).Value!.Items[0].Id;
        Task<Result<KpiAppraisalDetailDto>> ScoreAsync(int? score, string? comment) => service.SubmitCheckpointScoresAsync(
            appraisalId, manager.Id, new SubmitCheckpointScoresRequest(1, [new KpiItemScoreEntry(itemId, score, comment)]));

        Assert.Equal(50, (await ScoreAsync(2, null)).Value!.OverallScorePercent);

        var takenAway = (await ScoreAsync(null, "Not assessed yet")).Value!;
        Assert.Null(takenAway.OverallScorePercent);
        Assert.Null(takenAway.Items[0].Checkpoint1Score);
        Assert.Equal("Not assessed yet", takenAway.Items[0].Checkpoint1Comment);
    }

    // The officer signed for the scores as they were then.
    [Fact]
    public async Task Scoring_AfterTheOfficerSigned_AsksForTheirSignatureAgain()
    {
        var (template, _, manager, officer, engineer, hr, service, dbContext) = await SeedAppraisalFixtureAsync();
        var appraisalId = await CreateAppraisalAsync(service, template, hr);
        var itemId = (await service.GetAppraisalByIdAsync(appraisalId, hr.Id)).Value!.Items[0].Id;
        Task<Result<KpiAppraisalDetailDto>> ScoreAsync(int score) => service.SubmitCheckpointScoresAsync(
            appraisalId, manager.Id, new SubmitCheckpointScoresRequest(1, [new KpiItemScoreEntry(itemId, score, null)]));
        await ScoreAsync(2);
        await service.SignAsBlastingOfficerAsync(appraisalId, officer.Id, new SignKpiAppraisalRequest(TestSignaturePngBase64));

        // Saving the same score once more doesn't change what they signed for.
        Assert.Equal("PendingBlastingEngineerSignOff", (await ScoreAsync(2)).Value!.Status);

        var changed = (await ScoreAsync(3)).Value!;
        Assert.Equal("InProgress", changed.Status);
        Assert.Null(changed.BlastingOfficerSignedAtUtc);
        Assert.Null(changed.BlastingOfficerSignedByName);
        Assert.Null((await dbContext.KpiAppraisals.FindAsync(appraisalId))!.BlastingOfficerSignatureImageData);
        Assert.False((await service.SignAsBlastingEngineerAsync(
            appraisalId, engineer.Id, new SignKpiAppraisalRequest(TestSignaturePngBase64))).Succeeded);

        await service.SignAsBlastingOfficerAsync(appraisalId, officer.Id, new SignKpiAppraisalRequest(null));
        var flagged = await service.SetItemFlagsAsync(
            appraisalId, manager.Id, new SetItemFlagsRequest([new KpiItemFlagEntry(itemId, true, false)]));
        Assert.Equal("InProgress", flagged.Value!.Status);
    }

    [Fact]
    public async Task SignOff_WithSomethingThatIsNoPicture_IsRefusedAndNotKept()
    {
        var (template, _, _, officer, _, hr, service, _) = await SeedAppraisalFixtureAsync();
        var appraisalId = await CreateAppraisalAsync(service, template, hr);

        var result = await service.SignAsBlastingOfficerAsync(
            appraisalId, officer.Id, new SignKpiAppraisalRequest(Convert.ToBase64String([1, 2, 3])));

        Assert.Equal("The signature image could not be read.", result.Error);
        Assert.Null(officer.SignatureImageData);
    }
}
