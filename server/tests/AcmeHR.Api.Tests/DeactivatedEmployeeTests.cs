using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AcmeHR.Application.Auth;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AcmeHR.Api.Tests;

public class DeactivatedEmployeeTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private const string Password = "Correct-Horse-1!";

    private async Task WithDatabaseAsync(Func<IServiceProvider, ApplicationDbContext, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    [Fact]
    public async Task Deactivating_StopsTheSessionLoginAndRefreshStraightAway()
    {
        var site = new Site { Id = Guid.NewGuid(), Name = "Mine", Location = "Limpopo" };
        await WithDatabaseAsync(async (services, dbContext) =>
        {
            await services.GetRequiredService<RoleManager<IdentityRole<Guid>>>()
                .CreateAsync(new IdentityRole<Guid>(nameof(EmployeeRole.Employee)));
            dbContext.Sites.Add(site);
            await dbContext.SaveChangesAsync();
        });

        var client = factory.CreateClient();
        var registered = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(
            "miner@example.com", Password, "Sam", "Miner", "EMP-1", "Driller", EmployeeRole.Employee, site.Id));
        var session = (await registered.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/employees/directory-lite")).StatusCode);

        await WithDatabaseAsync(async (_, dbContext) =>
        {
            var employee = await dbContext.Employees.SingleAsync(e => e.Id == session.EmployeeId);
            employee.IsActive = false;
            await dbContext.SaveChangesAsync();
        });

        // The token itself is still signed and in date; it's the employee who no longer has access.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/employees/directory-lite")).StatusCode);

        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("miner@example.com", Password));
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Contains("deactivated", await login.Content.ReadAsStringAsync());

        var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(session.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }
}
