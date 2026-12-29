using AcmeHR.Application.Employees;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Employees;
using AcmeHR.Infrastructure.Identity;
using Moq;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Employees;

public class EmployeeDirectoryServiceTests
{
    [Fact]
    public async Task SetActiveStatus_OwnAccount_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetActiveStatusAsync(hr.Id, hr.Id, new SetEmployeeActiveStatusRequest(false));

        Assert.False(result.Succeeded);
        Assert.Equal("You cannot change your own active status.", result.Error);
    }

    [Fact]
    public async Task SetActiveStatus_OtherEmployee_UpdatesIsActive()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetActiveStatusAsync(employee.Id, hr.Id, new SetEmployeeActiveStatusRequest(false));

        Assert.True(result.Succeeded);
        Assert.False(result.Value!.IsActive);
    }

    [Fact]
    public async Task SetActiveStatus_Deactivating_EndsOnlyThatEmployeesSessions()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        RefreshToken OpenSession(Guid userId, string hash)
        {
            var token = new RefreshToken { Id = Guid.NewGuid(), UserId = userId, TokenHash = hash, ExpiresAtUtc = DateTime.UtcNow.AddDays(14) };
            dbContext.RefreshTokens.Add(token);
            return token;
        }
        var phone = OpenSession(employee.UserId, "phone");
        var laptop = OpenSession(employee.UserId, "laptop");
        var hrSession = OpenSession(hr.UserId, "hr");
        dbContext.SaveChanges();
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        await service.SetActiveStatusAsync(employee.Id, hr.Id, new SetEmployeeActiveStatusRequest(false));
        // Coming back must not revive the old sessions either.
        await service.SetActiveStatusAsync(employee.Id, hr.Id, new SetEmployeeActiveStatusRequest(true));

        Assert.False(phone.IsActive);
        Assert.False(laptop.IsActive);
        Assert.True(hrSession.IsActive);
    }

    [Fact]
    public async Task SetManager_ValidEmployeeNumber_AssignsManager()
    {
        using var dbContext = TestDbContextFactory.Create();
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager, "LM-1");
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetManagerAsync(employee.Id, new SetEmployeeManagerRequest("LM-1"));

        Assert.True(result.Succeeded);
        Assert.Equal(manager.Id, result.Value!.ManagerId);
        Assert.Equal(manager.FullName, result.Value.ManagerName);
    }

    [Fact]
    public async Task SetManager_UnknownEmployeeNumber_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetManagerAsync(employee.Id, new SetEmployeeManagerRequest("DOES-NOT-EXIST"));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task SetManager_SelfAsManager_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var employee = dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetManagerAsync(employee.Id, new SetEmployeeManagerRequest("EMP-1"));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task SetManager_EmptyValue_ClearsManager()
    {
        using var dbContext = TestDbContextFactory.Create();
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager, "LM-1");
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        employee.ManagerId = manager.Id;
        dbContext.SaveChanges();
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetManagerAsync(employee.Id, new SetEmployeeManagerRequest(null));

        Assert.True(result.Succeeded);
        Assert.Null(result.Value!.ManagerId);
    }

    [Fact]
    public async Task GetPaged_ReturnsEveryEmployee()
    {
        using var dbContext = TestDbContextFactory.Create();
        dbContext.AddEmployee(EmployeeRole.HR);
        dbContext.AddEmployee(EmployeeRole.Employee);
        dbContext.AddEmployee(EmployeeRole.LineManager);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.GetPagedAsync(new EmployeeDirectoryQuery(null, null, null));

        Assert.Equal(3, result.Items.Count);
        Assert.Equal(3, result.TotalCount);
    }

    [Fact]
    public async Task GetPaged_FiltersByRoleAndSearch()
    {
        using var dbContext = TestDbContextFactory.Create();
        dbContext.AddEmployee(EmployeeRole.HR, "HR-1");
        dbContext.AddEmployee(EmployeeRole.Employee, "EMP-1");
        dbContext.AddEmployee(EmployeeRole.LineManager, "LM-1");
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var roleFiltered = await service.GetPagedAsync(new EmployeeDirectoryQuery(null, EmployeeRole.HR, null));
        Assert.Equal(1, roleFiltered.TotalCount);
        Assert.Equal(EmployeeRole.HR, roleFiltered.Items[0].Role);

        var searchFiltered = await service.GetPagedAsync(new EmployeeDirectoryQuery("LM-1", null, null));
        Assert.Equal(1, searchFiltered.TotalCount);
        Assert.Equal("LM-1", searchFiltered.Items[0].EmployeeNumber);
    }

    [Fact]
    public async Task GetPaged_RespectsPageSize()
    {
        using var dbContext = TestDbContextFactory.Create();
        dbContext.AddEmployee(EmployeeRole.HR);
        dbContext.AddEmployee(EmployeeRole.Employee);
        dbContext.AddEmployee(EmployeeRole.LineManager);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.GetPagedAsync(new EmployeeDirectoryQuery(null, null, null, Page: 1, PageSize: 2));

        Assert.Equal(2, result.Items.Count);
        Assert.Equal(3, result.TotalCount);
        Assert.Equal(1, result.Page);
        Assert.Equal(2, result.PageSize);
    }

    [Fact]
    public async Task SetRole_OwnAccount_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetRoleAsync(hr.Id, hr.Id, new SetEmployeeRoleRequest(EmployeeRole.Executive));

        Assert.False(result.Succeeded);
        Assert.Equal("You cannot change your own role.", result.Error);
    }

    [Fact]
    public async Task SetRole_SameRole_SucceedsAsNoOp()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetRoleAsync(employee.Id, hr.Id, new SetEmployeeRoleRequest(EmployeeRole.Employee));

        Assert.True(result.Succeeded);
        Assert.Equal(EmployeeRole.Employee, result.Value!.Role);
    }

    [Fact]
    public async Task SetRole_NoLinkedAccount_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetRoleAsync(employee.Id, hr.Id, new SetEmployeeRoleRequest(EmployeeRole.SafetyOfficer));

        Assert.False(result.Succeeded);
        Assert.Equal("No account is linked to this employee.", result.Error);
    }

    [Fact]
    public async Task SetRole_ValidChange_SyncsIdentityRolesAndUpdatesEmployee()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var appUser = new AppUser { Id = employee.UserId, Email = "promoted@example.com" };

        var userManagerMock = MockUserManagerFactory.Create();
        userManagerMock.Setup(m => m.FindByIdAsync(employee.UserId.ToString())).ReturnsAsync(appUser);
        var service = new EmployeeDirectoryService(dbContext, userManagerMock.Object);

        var result = await service.SetRoleAsync(employee.Id, hr.Id, new SetEmployeeRoleRequest(EmployeeRole.SafetyOfficer));

        Assert.True(result.Succeeded);
        Assert.Equal(EmployeeRole.SafetyOfficer, result.Value!.Role);
        userManagerMock.Verify(m => m.RemoveFromRoleAsync(appUser, "Employee"), Times.Once);
        userManagerMock.Verify(m => m.AddToRoleAsync(appUser, "SafetyOfficer"), Times.Once);
    }

    [Fact]
    public async Task SetRole_ExecutiveApprovingOwnPendingRequest_Succeeds()
    {
        using var dbContext = TestDbContextFactory.Create();
        var executive = dbContext.AddEmployee(EmployeeRole.Executive);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        employee.RequestedRole = EmployeeRole.SafetyOfficer;
        dbContext.SaveChanges();
        var appUser = new AppUser { Id = employee.UserId, Email = "promoted@example.com" };

        var userManagerMock = MockUserManagerFactory.Create();
        userManagerMock.Setup(m => m.FindByIdAsync(employee.UserId.ToString())).ReturnsAsync(appUser);
        var service = new EmployeeDirectoryService(dbContext, userManagerMock.Object);

        var result = await service.SetRoleAsync(employee.Id, executive.Id, new SetEmployeeRoleRequest(EmployeeRole.SafetyOfficer));

        Assert.True(result.Succeeded);
        Assert.Equal(EmployeeRole.SafetyOfficer, result.Value!.Role);
        Assert.Null(result.Value.RequestedRole);
    }

    [Fact]
    public async Task SetRole_ExecutiveArbitraryReassignment_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var executive = dbContext.AddEmployee(EmployeeRole.Executive);
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetRoleAsync(employee.Id, executive.Id, new SetEmployeeRoleRequest(EmployeeRole.SafetyOfficer));

        Assert.False(result.Succeeded);
        Assert.Equal("Executives may only approve an employee's pending requested role.", result.Error);
    }

    [Fact]
    public async Task SetManager_NumberInAnotherCase_FindsTheSamePerson()
    {
        using var dbContext = TestDbContextFactory.Create();
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager, "LM-1");
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetManagerAsync(employee.Id, new SetEmployeeManagerRequest("lm-1"));

        Assert.Equal(manager.Id, result.Value!.ManagerId);
    }

    // Their requests would wait for someone who can't sign in any more.
    [Fact]
    public async Task SetManager_SomeoneWhoLeft_IsRefused()
    {
        using var dbContext = TestDbContextFactory.Create();
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager, "LM-1");
        manager.IsActive = false;
        var employee = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.SetManagerAsync(employee.Id, new SetEmployeeManagerRequest("LM-1"));

        Assert.Equal("The account of Test LineManager has been deactivated.", result.Error);
        Assert.Null(employee.ManagerId);
    }

    [Fact]
    public async Task GetDirectReports_LeavesOutWhoeverLeft()
    {
        using var dbContext = TestDbContextFactory.Create();
        var manager = dbContext.AddEmployee(EmployeeRole.LineManager);
        var here = dbContext.AddEmployee(EmployeeRole.Employee);
        var gone = dbContext.AddEmployee(EmployeeRole.Employee);
        here.ManagerId = gone.ManagerId = manager.Id;
        gone.IsActive = false;
        dbContext.SaveChanges();
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        Assert.Equal(here.Id, Assert.Single(await service.GetDirectReportsAsync(manager.Id)).Id);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(int.MaxValue, 0)]
    public async Task GetPaged_PageThatDoesNotExist_IsNoError(int page, int expectedItems)
    {
        using var dbContext = TestDbContextFactory.Create();
        dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new EmployeeDirectoryService(dbContext, MockUserManagerFactory.Create().Object);

        var result = await service.GetPagedAsync(new EmployeeDirectoryQuery(null, null, null, page, 1000));

        Assert.Equal(expectedItems, result.Items.Count);
        Assert.Equal(1, result.TotalCount);
    }
}
