using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AcmeHR.Infrastructure.Tests;

public static class TestDbContextFactory
{
    private const string SharedSiteName = "Test Site";

    public static ApplicationDbContext Create()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            // It has no transactions, but the services that use one can be tested all the same.
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new ApplicationDbContext(options);
    }

    public static Site AddSite(this ApplicationDbContext dbContext, string name)
    {
        var site = new Site { Id = Guid.NewGuid(), Name = name, Location = "Test Location" };
        dbContext.Sites.Add(site);
        dbContext.SaveChanges();

        return site;
    }

    /// <summary>Everyone works at the same site, unless the test says otherwise.</summary>
    public static Employee AddEmployee(
        this ApplicationDbContext dbContext, EmployeeRole role, string? employeeNumber = null, Site? site = null)
    {
        site ??= dbContext.Sites.FirstOrDefault(s => s.Name == SharedSiteName) ?? dbContext.AddSite(SharedSiteName);

        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            EmployeeNumber = employeeNumber ?? $"EMP-{Guid.NewGuid():N}"[..12],
            FirstName = "Test",
            LastName = role.ToString(),
            JobTitle = "Test Role",
            Role = role,
            SiteId = site.Id,
        };

        dbContext.Employees.Add(employee);
        dbContext.SaveChanges();

        return employee;
    }
}
