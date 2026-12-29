using AcmeHR.Application.Attachments;
using AcmeHR.Application.Leave;
using AcmeHR.Application.Timesheet;
using AcmeHR.Application.WorkShift;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Common;
using AcmeHR.Infrastructure.Dashboard;
using AcmeHR.Infrastructure.Leave;
using AcmeHR.Infrastructure.Notifications;
using AcmeHR.Infrastructure.Persistence;
using AcmeHR.Infrastructure.Timesheet;
using AcmeHR.Infrastructure.WorkShift;

namespace AcmeHR.Infrastructure.Tests.Requests;

/// <summary>
/// Line managers see and decide about the requests of their direct reports and of their own site, and not about
/// those of people at other sites, whose reasons and sick notes are none of their business.
/// </summary>
public sealed class LineManagerScopeTests : IDisposable
{
    private const string RefusedForOtherSite = "Only a line manager of this employee's own site can review this request.";
    private const string SignaturePngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    private readonly ApplicationDbContext _dbContext = TestDbContextFactory.Create();
    private readonly NotificationService _notifications;
    private readonly Site _otherSite;
    private readonly Employee _manager;
    private readonly Employee _otherManager;
    private readonly Employee _colleague;
    private readonly Employee _elsewhere;

    public LineManagerScopeTests()
    {
        _notifications = new NotificationService(_dbContext);
        _otherSite = _dbContext.AddSite("Other Site");
        _manager = _dbContext.AddEmployee(EmployeeRole.LineManager);
        _colleague = _dbContext.AddEmployee(EmployeeRole.Employee);
        _otherManager = _dbContext.AddEmployee(EmployeeRole.LineManager, site: _otherSite);
        _elsewhere = _dbContext.AddEmployee(EmployeeRole.Employee, site: _otherSite);
    }

    public void Dispose() => _dbContext.Dispose();

    private List<Guid> LookedAfterBy(Employee manager) => _dbContext.EmployeesLookedAfterBy(manager).ToList();

    [Fact]
    public void OwnSite_ButNobodyFromAnother()
    {
        // The other manager is the only one at their site, so somebody else has to decide about their requests.
        Assert.Equivalent(new[] { _colleague.Id, _otherManager.Id }, LookedAfterBy(_manager), strict: true);
        Assert.Equivalent(new[] { _elsewhere.Id, _manager.Id }, LookedAfterBy(_otherManager), strict: true);
    }

    [Fact]
    public async Task DirectReportAtAnotherSite_IsLookedAfterByBothManagers()
    {
        _elsewhere.ManagerId = _manager.Id;
        await _dbContext.SaveChangesAsync();

        Assert.Contains(_elsewhere.Id, LookedAfterBy(_manager));
        Assert.Contains(_elsewhere.Id, LookedAfterBy(_otherManager));
    }

    // Otherwise their requests would stay pending for ever.
    [Fact]
    public async Task SiteWithoutAnActiveLineManager_IsLookedAfterByAllOfThem()
    {
        _otherManager.IsActive = false;
        await _dbContext.SaveChangesAsync();

        Assert.Contains(_elsewhere.Id, LookedAfterBy(_manager));
    }

    [Fact]
    public async Task OnlyLineManagersLookAfterAnyone()
    {
        var hr = _dbContext.AddEmployee(EmployeeRole.HR);

        Assert.False(await _dbContext.LooksAfterAsync(hr, _colleague.Id, default));
        Assert.True(await _dbContext.LooksAfterAsync(_manager, _colleague.Id, default));
    }

    [Fact]
    public async Task Leave_OfAnotherSite_IsNotListedNorDecidedNorReadable()
    {
        var hr = _dbContext.AddEmployee(EmployeeRole.HR);
        var service = new LeaveService(_dbContext, _notifications);
        var files = TestServices.Attachments(_dbContext);
        var leave = (await service.SubmitAsync(_elsewhere.Id, new SubmitLeaveRequest(
            LeaveType.Sick, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 3), "Operation", "0820000000"))).Value!;
        await files.UploadAsync(
            AttachmentEntityType.LeaveRequest, leave.Id, _elsewhere.Id, new UploadAttachmentRequest("note.pdf", "application/pdf", [1]));
        var approval = new ReviewLeaveRequest(true, null, SignaturePngBase64);

        Assert.Empty(await service.GetPendingLineManagerApprovalsAsync(_manager.Id));
        Assert.Equal(RefusedForOtherSite, (await service.LineManagerReviewAsync(leave.Id, _manager.Id, approval)).Error);
        Assert.False((await files.GetForEntityAsync(AttachmentEntityType.LeaveRequest, leave.Id, _manager.Id)).Succeeded);

        Assert.Single(await service.GetPendingLineManagerApprovalsAsync(_otherManager.Id));
        Assert.Single((await files.GetForEntityAsync(AttachmentEntityType.LeaveRequest, leave.Id, _otherManager.Id)).Value!);
        Assert.True((await service.LineManagerReviewAsync(leave.Id, _otherManager.Id, approval)).Succeeded);
        Assert.True((await service.HRReviewAsync(leave.Id, hr.Id, approval)).Succeeded);

        // The signed form says why they were away.
        Assert.False((await service.GenerateSignedDocumentAsync(leave.Id, _manager.Id)).Succeeded);
        Assert.True((await service.GenerateSignedDocumentAsync(leave.Id, _otherManager.Id)).Succeeded);
        Assert.True((await service.GenerateSignedDocumentAsync(leave.Id, _elsewhere.Id)).Succeeded);
    }

    [Fact]
    public async Task Leave_StaysReadableForTheManagerWhoDecided_AfterAMoveToAnotherSite()
    {
        var hr = _dbContext.AddEmployee(EmployeeRole.HR);
        var service = new LeaveService(_dbContext, _notifications);
        var approval = new ReviewLeaveRequest(true, null, SignaturePngBase64);
        var leave = (await service.SubmitAsync(_colleague.Id, new SubmitLeaveRequest(
            LeaveType.Annual, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 3), "Trip", "0820000000"))).Value!;
        await service.LineManagerReviewAsync(leave.Id, _manager.Id, approval);
        await service.HRReviewAsync(leave.Id, hr.Id, approval);

        _colleague.SiteId = _otherSite.Id;
        await _dbContext.SaveChangesAsync();

        Assert.True((await service.GenerateSignedDocumentAsync(leave.Id, _manager.Id)).Succeeded);
    }

    [Fact]
    public async Task ShiftChange_OfAnotherSite_IsNotListedNorDecided()
    {
        var service = new WorkShiftService(_dbContext, _notifications);
        var shift = (await service.SubmitAsync(_elsewhere.Id, new SubmitShiftChangeRequest(
            new DateOnly(2026, 9, 1), ShiftType.Night, "Family commitment", null))).Value!;
        var approval = new ReviewShiftChangeRequest(true, null);

        Assert.Empty(await service.GetPendingLineManagerApprovalsAsync(_manager.Id));
        Assert.Equal(RefusedForOtherSite, (await service.LineManagerReviewAsync(shift.Id, _manager.Id, approval)).Error);

        Assert.Single(await service.GetPendingLineManagerApprovalsAsync(_otherManager.Id));
        Assert.True((await service.LineManagerReviewAsync(shift.Id, _otherManager.Id, approval)).Succeeded);
    }

    [Fact]
    public async Task TimesheetCorrection_OfAnotherSite_IsNotListedNorDecided()
    {
        var service = new TimesheetService(_dbContext, _notifications);
        var entry = (await service.ClockInAsync(_elsewhere.Id)).Value!;
        var correction = (await service.SubmitCorrectionAsync(_elsewhere.Id, new SubmitTimesheetCorrectionRequest(
            entry.Id, entry.ClockInUtc.AddHours(-1), null, "Forgot to clock in"))).Value!;
        var approval = new ReviewTimesheetCorrectionRequest(true, null);

        Assert.Empty(await service.GetPendingCorrectionApprovalsAsync(_manager.Id));
        Assert.Equal(RefusedForOtherSite, (await service.ReviewCorrectionAsync(correction.Id, _manager.Id, approval)).Error);

        Assert.Single(await service.GetPendingCorrectionApprovalsAsync(_otherManager.Id));
        Assert.True((await service.ReviewCorrectionAsync(correction.Id, _otherManager.Id, approval)).Succeeded);
    }

    // They can see that it's waiting, but somebody else has to decide.
    [Fact]
    public async Task OwnRequest_StaysListed()
    {
        var service = new LeaveService(_dbContext, _notifications);
        await service.SubmitAsync(_manager.Id, new SubmitLeaveRequest(
            LeaveType.Annual, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 3), "Trip", "0820000000"));

        Assert.Single(await service.GetPendingLineManagerApprovalsAsync(_manager.Id));
    }

    // It counts what is waiting for them, and lists what they may see.
    [Fact]
    public async Task Dashboard_OfALineManager_IsAboutTheirOwnPeople()
    {
        var leaveService = new LeaveService(_dbContext, _notifications);
        var shiftService = new WorkShiftService(_dbContext, _notifications);
        foreach (var employee in new[] { _manager, _colleague, _elsewhere })
        {
            await leaveService.SubmitAsync(employee.Id, new SubmitLeaveRequest(
                LeaveType.Annual, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 3), "Trip", "0820000000"));
            await shiftService.SubmitAsync(employee.Id, new SubmitShiftChangeRequest(
                new DateOnly(2026, 9, 1), ShiftType.Night, "Family commitment", null));
        }

        var summary = await new DashboardService(_dbContext).GetSummaryAsync(_manager.Id);

        Assert.Equal(1, summary.PendingLeaveCount);
        Assert.Equivalent(
            new[] { _manager.FullName, _colleague.FullName }, summary.RecentShiftRequests.Select(r => r.EmployeeName), strict: true);
    }

    [Theory]
    [InlineData(EmployeeRole.HR, 1)]
    [InlineData(EmployeeRole.Employee, 2)]
    [InlineData(EmployeeRole.Executive, 2)]
    public async Task Dashboard_CountsWhatHRHasToDecide_AndForOthersTheirOwnRequests(EmployeeRole role, int expected)
    {
        var viewer = _dbContext.AddEmployee(role);
        var service = new LeaveService(_dbContext, _notifications);
        async Task SubmitAsync(Employee employee, bool approvedByManager)
        {
            var leave = await service.SubmitAsync(employee.Id, new SubmitLeaveRequest(
                LeaveType.Annual, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 3), "Trip", "0820000000"));
            if (approvedByManager)
            {
                await service.LineManagerReviewAsync(leave.Value!.Id, _manager.Id, new ReviewLeaveRequest(true, null, SignaturePngBase64));
            }
        }

        await SubmitAsync(viewer, approvedByManager: false);
        await SubmitAsync(viewer, approvedByManager: true);
        await SubmitAsync(_colleague, approvedByManager: false);
        await SubmitAsync(_colleague, approvedByManager: true);

        Assert.Equal(expected, (await new DashboardService(_dbContext).GetSummaryAsync(viewer.Id)).PendingLeaveCount);
    }
}
