using System.Net;
using System.Net.Http.Json;
using AcmeHR.Application.Auth;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace AcmeHR.Api.Tests;

public class FirstStartTests
{
    [Fact]
    public async Task FirstAccounts_AreCreatedOnce_AndCanSignIn()
    {
        using var factory = new CustomWebApplicationFactory().WithWebHostBuilder(
            builder => builder.UseSetting(DatabaseSeeder.BootstrapPasswordConfigKey, "Start!2026x"));

        for (var start = 0; start < 2; start++)
        {
            using var scope = factory.Services.CreateScope();
            await DatabaseSeeder.SeedAsync(scope.ServiceProvider);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(["EXEC-ADMIN-001", "HR-ADMIN-001"], dbContext.Employees.Select(e => e.EmployeeNumber).Order());
        }

        foreach (var email in new[] { "hr.admin@acmehr.local", "exec.admin@acmehr.local" })
        {
            var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "Start!2026x"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    // They used to be files inside the container. After every update, nothing that was protected could be read any more.
    [Fact]
    public void ProtectionKeys_AreKeptInTheDatabase()
    {
        using var factory = new CustomWebApplicationFactory();

        factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Protect("secret");

        using var scope = factory.Services.CreateScope();
        Assert.NotEmpty(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().DataProtectionKeys);
    }
}
