using AcmeHR.Application.Attachments;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Attachments;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Attachments;

public class AttachmentServiceTests
{
    private static AttachmentService CreateService(ApplicationDbContext dbContext) =>
        new(dbContext, new LocalFileStorage(Options.Create(new FileStorageSettings
        {
            UploadsRootPath = Path.Combine(Path.GetTempPath(), "acmehr-attachment-tests", Guid.NewGuid().ToString()),
        })));

    private static UploadAttachmentRequest ValidPdf() =>
        new("evidence.pdf", "application/pdf", [1, 2, 3, 4]);

    [Fact]
    public async Task Upload_ToPolicy_NonHR_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var policy = new Policy { Id = Guid.NewGuid(), Title = "Safety Rules", Content = "...", PublishedByEmployeeId = hr.Id };
        dbContext.Policies.Add(policy);
        dbContext.SaveChanges();
        var service = CreateService(dbContext);

        var result = await service.UploadAsync(AttachmentEntityType.Policy, policy.Id, employee.Id, ValidPdf());

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Upload_ToPolicy_HR_SucceedsAndAnyoneCanView()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var policy = new Policy { Id = Guid.NewGuid(), Title = "Safety Rules", Content = "...", PublishedByEmployeeId = hr.Id };
        dbContext.Policies.Add(policy);
        dbContext.SaveChanges();
        var service = CreateService(dbContext);

        var uploaded = await service.UploadAsync(AttachmentEntityType.Policy, policy.Id, hr.Id, ValidPdf());
        Assert.True(uploaded.Succeeded);

        var viewed = await service.GetForEntityAsync(AttachmentEntityType.Policy, policy.Id, employee.Id);
        Assert.True(viewed.Succeeded);
        Assert.Single(viewed.Value!);
    }

    [Fact]
    public async Task Upload_ToCertificate_OwnerCannotUploadButCanView()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var owner = dbContext.AddEmployee(EmployeeRole.Employee);
        var otherEmployee = dbContext.AddEmployee(EmployeeRole.Employee);
        var cert = new Certificate
        {
            Id = Guid.NewGuid(), EmployeeId = owner.Id, Title = "First Aid",
            IssuedDate = DateOnly.FromDateTime(DateTime.UtcNow), ExpiryDate = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)),
            IssuedByEmployeeId = hr.Id,
        };
        dbContext.Certificates.Add(cert);
        dbContext.SaveChanges();
        var service = CreateService(dbContext);

        var ownerUpload = await service.UploadAsync(AttachmentEntityType.Certificate, cert.Id, owner.Id, ValidPdf());
        Assert.False(ownerUpload.Succeeded);

        var hrUpload = await service.UploadAsync(AttachmentEntityType.Certificate, cert.Id, hr.Id, ValidPdf());
        Assert.True(hrUpload.Succeeded);

        var ownerView = await service.GetForEntityAsync(AttachmentEntityType.Certificate, cert.Id, owner.Id);
        Assert.True(ownerView.Succeeded);

        var strangerView = await service.GetForEntityAsync(AttachmentEntityType.Certificate, cert.Id, otherEmployee.Id);
        Assert.False(strangerView.Succeeded);
    }

    [Fact]
    public async Task Upload_ToIncident_ReporterOrSafetyOfficerCanUpload_UnrelatedEmployeeCannot()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var unrelated = dbContext.AddEmployee(EmployeeRole.Employee);
        var incident = new IncidentReport
        {
            Id = Guid.NewGuid(), EmployeeId = reporter.Id, Title = "Spill", Description = "...",
            Severity = IncidentSeverity.Low, Location = "Shaft 1", OccurredAtUtc = DateTime.UtcNow,
        };
        dbContext.IncidentReports.Add(incident);
        dbContext.SaveChanges();
        var service = CreateService(dbContext);

        var reporterUpload = await service.UploadAsync(AttachmentEntityType.IncidentReport, incident.Id, reporter.Id, ValidPdf());
        Assert.True(reporterUpload.Succeeded);

        var safetyUpload = await service.UploadAsync(AttachmentEntityType.IncidentReport, incident.Id, safetyOfficer.Id, ValidPdf());
        Assert.True(safetyUpload.Succeeded);

        var unrelatedUpload = await service.UploadAsync(AttachmentEntityType.IncidentReport, incident.Id, unrelated.Id, ValidPdf());
        Assert.False(unrelatedUpload.Succeeded);
    }

    [Fact]
    public async Task Upload_ToLegalAppointment_RequesterOrSafetyOfficerCanUpload_UnrelatedEmployeeCannot()
    {
        using var dbContext = TestDbContextFactory.Create();
        var requester = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var unrelated = dbContext.AddEmployee(EmployeeRole.Employee);
        var appointment = new LegalAppointment
        {
            Id = Guid.NewGuid(), EmployeeId = requester.Id, AppointmentType = LegalAppointmentType.CompetentPerson,
            AppointedBy = "J. Smith, Mine Manager", Description = "Excavation",
            ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow), ValidTo = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)),
        };
        dbContext.LegalAppointments.Add(appointment);
        dbContext.SaveChanges();
        var service = CreateService(dbContext);

        var requesterUpload = await service.UploadAsync(AttachmentEntityType.LegalAppointment, appointment.Id, requester.Id, ValidPdf());
        Assert.True(requesterUpload.Succeeded);

        var requesterView = await service.GetForEntityAsync(AttachmentEntityType.LegalAppointment, appointment.Id, requester.Id);
        Assert.Equal("evidence.pdf", Assert.Single(requesterView.Value!).FileName);

        // The safety officer decides on the request, so has to see the file.
        var safetyView = await service.GetForEntityAsync(AttachmentEntityType.LegalAppointment, appointment.Id, safetyOfficer.Id);
        Assert.Equal("evidence.pdf", Assert.Single(safetyView.Value!).FileName);

        var safetyUpload = await service.UploadAsync(AttachmentEntityType.LegalAppointment, appointment.Id, safetyOfficer.Id, ValidPdf());
        Assert.True(safetyUpload.Succeeded);

        var unrelatedUpload = await service.UploadAsync(AttachmentEntityType.LegalAppointment, appointment.Id, unrelated.Id, ValidPdf());
        Assert.False(unrelatedUpload.Succeeded);

        var unrelatedView = await service.GetForEntityAsync(AttachmentEntityType.LegalAppointment, appointment.Id, unrelated.Id);
        Assert.False(unrelatedView.Succeeded);
    }

    [Fact]
    public async Task Upload_DisallowedContentType_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var policy = new Policy { Id = Guid.NewGuid(), Title = "Safety Rules", Content = "...", PublishedByEmployeeId = hr.Id };
        dbContext.Policies.Add(policy);
        dbContext.SaveChanges();
        var service = CreateService(dbContext);

        var result = await service.UploadAsync(
            AttachmentEntityType.Policy, policy.Id, hr.Id,
            new UploadAttachmentRequest("virus.exe", "application/x-msdownload", [1, 2, 3]));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Upload_EmptyFile_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var policy = new Policy { Id = Guid.NewGuid(), Title = "Safety Rules", Content = "...", PublishedByEmployeeId = hr.Id };
        dbContext.Policies.Add(policy);
        dbContext.SaveChanges();
        var service = CreateService(dbContext);

        var result = await service.UploadAsync(
            AttachmentEntityType.Policy, policy.Id, hr.Id,
            new UploadAttachmentRequest("empty.pdf", "application/pdf", []));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Upload_ThenDownload_RoundTripsFileContentCorrectly()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var policy = new Policy { Id = Guid.NewGuid(), Title = "Safety Rules", Content = "...", PublishedByEmployeeId = hr.Id };
        dbContext.Policies.Add(policy);
        dbContext.SaveChanges();
        var service = CreateService(dbContext);

        var uploaded = await service.UploadAsync(
            AttachmentEntityType.Policy, policy.Id, hr.Id,
            new UploadAttachmentRequest("doc.pdf", "application/pdf", [9, 8, 7, 6]));
        Assert.True(uploaded.Succeeded);

        var downloaded = await service.DownloadAsync(uploaded.Value!.Id, hr.Id);

        Assert.True(downloaded.Succeeded);
        Assert.Equal([9, 8, 7, 6], downloaded.Value!.Content);
        Assert.Equal("doc.pdf", downloaded.Value.FileName);
    }

    private static UploadAttachmentRequest Photo() =>
        new("handrail.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF, 1]);

    private static IncidentReport AddIncident(ApplicationDbContext dbContext, Guid reporterId)
    {
        var incident = new IncidentReport
        {
            Id = Guid.NewGuid(), EmployeeId = reporterId, Title = "Loose handrail", Description = "...",
            Severity = IncidentSeverity.Low, Location = "Shaft 1", OccurredAtUtc = DateTime.UtcNow,
        };
        dbContext.IncidentReports.Add(incident);
        dbContext.SaveChanges();
        return incident;
    }

    [Fact]
    public async Task Upload_TheSameIncidentPhotoAgain_ReturnsTheFirstOne()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var incident = AddIncident(dbContext, reporter.Id);
        var service = CreateService(dbContext);

        var first = await service.UploadAsync(AttachmentEntityType.IncidentReport, incident.Id, reporter.Id, Photo());
        var again = await service.UploadAsync(AttachmentEntityType.IncidentReport, incident.Id, reporter.Id, Photo());

        Assert.True(again.Succeeded);
        Assert.Equal(first.Value, again.Value);
        Assert.Single(dbContext.Attachments);
        var downloaded = await service.DownloadAsync(again.Value!.Id, reporter.Id);
        Assert.Equal(Photo().Content, downloaded.Value!.Content);
    }

    [Fact]
    public async Task Upload_IncidentPhotosThatDifferInAnyWay_AreAllKept()
    {
        using var dbContext = TestDbContextFactory.Create();
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var safetyOfficer = dbContext.AddEmployee(EmployeeRole.SafetyOfficer);
        var incident = AddIncident(dbContext, reporter.Id);
        var otherIncident = AddIncident(dbContext, reporter.Id);
        var service = CreateService(dbContext);
        var photo = Photo();

        await UploadAsync(incident, reporter, photo);
        await UploadAsync(otherIncident, reporter, photo);
        await UploadAsync(incident, safetyOfficer, photo);
        await UploadAsync(incident, reporter, photo with { FileName = "handrail-2.jpg" });
        await UploadAsync(incident, reporter, photo with { ContentType = "image/png" });
        await UploadAsync(incident, reporter, photo with { Content = [0xFF, 0xD8, 0xFF, 2] });

        Assert.Equal(6, dbContext.Attachments.Count());

        async Task UploadAsync(IncidentReport to, Employee by, UploadAttachmentRequest file) =>
            Assert.True((await service.UploadAsync(AttachmentEntityType.IncidentReport, to.Id, by.Id, file)).Succeeded);
    }

    [Fact]
    public async Task Upload_TheSameIncidentPhotoTwiceAtTheSameMoment_KeepsOne()
    {
        var databaseName = Guid.NewGuid().ToString();
        ApplicationDbContext Open(params WhenSaving[] interceptors) =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName)
                .AddInterceptors(interceptors)
                .Options);
        using var setup = Open();
        var reporter = setup.AddEmployee(EmployeeRole.Employee);
        var incident = AddIncident(setup, reporter.Id);
        AttachmentDto? saved = null;
        // Both find no earlier photo. The other one is then saved first, so the database refuses this one.
        var otherIsFirst = new WhenSaving(async () =>
        {
            using var other = Open();
            saved = (await CreateService(other).UploadAsync(
                AttachmentEntityType.IncidentReport, incident.Id, reporter.Id, Photo())).Value;
            throw new DbUpdateException("duplicate key value violates unique constraint \"PK_Attachments\"");
        });

        using var dbContext = Open(otherIsFirst);
        var result = await CreateService(dbContext).UploadAsync(
            AttachmentEntityType.IncidentReport, incident.Id, reporter.Id, Photo());

        Assert.True(result.Succeeded);
        Assert.Equal(saved, result.Value);
        Assert.Single(setup.Attachments);
    }

    [Fact]
    public async Task Upload_WhenAnIncidentPhotoCannotBeSaved_Fails()
    {
        using var dbContext = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(new WhenSaving(() => throw new DbUpdateException("The database is read-only.")))
            .Options);
        var reporter = dbContext.AddEmployee(EmployeeRole.Employee);
        var incident = AddIncident(dbContext, reporter.Id);

        // The phone deletes its copy as soon as it hears that the photo was saved.
        await Assert.ThrowsAsync<DbUpdateException>(() => CreateService(dbContext).UploadAsync(
            AttachmentEntityType.IncidentReport, incident.Id, reporter.Id, Photo()));
    }

    [Fact]
    public async Task Upload_TheSameFileAgainToAnotherKindOfRecord_KeepsBoth()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var policy = new Policy { Id = Guid.NewGuid(), Title = "Safety Rules", Content = "...", PublishedByEmployeeId = hr.Id };
        dbContext.Policies.Add(policy);
        dbContext.SaveChanges();
        var service = CreateService(dbContext);

        // For example to go back to an earlier version, which then has to be the newest one again.
        await service.UploadAsync(AttachmentEntityType.Policy, policy.Id, hr.Id, ValidPdf());
        await service.UploadAsync(AttachmentEntityType.Policy, policy.Id, hr.Id, ValidPdf());

        Assert.Equal(2, dbContext.Attachments.Count());
    }
}
