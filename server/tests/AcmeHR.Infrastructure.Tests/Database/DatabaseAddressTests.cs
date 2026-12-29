using AcmeHR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace AcmeHR.Infrastructure.Tests.Database;

// Render and most other hosting companies hand out an address, and the database driver doesn't understand those.
public class DatabaseAddressTests
{
    [Fact]
    public void Address_BecomesAConnectionString()
    {
        var connection = new NpgsqlConnectionStringBuilder(
            DatabaseAddress.ToConnectionString("postgresql://acme_app:s3cret@dpg-abc123-a/acme_hr"));

        Assert.Equal("dpg-abc123-a", connection.Host);
        Assert.Equal(5432, connection.Port);
        Assert.Equal("acme_hr", connection.Database);
        Assert.Equal("acme_app", connection.Username);
        Assert.Equal("s3cret", connection.Password);
    }

    [Fact]
    public void Address_WithEverythingItCanHave_IsReadCompletely()
    {
        var connection = new NpgsqlConnectionStringBuilder(DatabaseAddress.ToConnectionString(
            "postgres://acme%40app:p%3Bw%2F%3Ard%25@db.example.com:6543/acme%20hr?application_name=x&sslmode=verify-full"));

        Assert.Equal("db.example.com", connection.Host);
        Assert.Equal(6543, connection.Port);
        Assert.Equal("acme hr", connection.Database);
        Assert.Equal("acme@app", connection.Username);
        Assert.Equal("p;w/:rd%", connection.Password);
        Assert.Equal(SslMode.VerifyFull, connection.SslMode);
    }

    [Theory]
    [InlineData("Host=localhost;Port=5432;Database=acme_hr;Username=postgres;Password=postgres://x")]
    [InlineData("")]
    [InlineData(null)]
    public void AnythingElse_StaysAsItIs(string? connectionString)
    {
        Assert.Equal(connectionString, DatabaseAddress.ToConnectionString(connectionString));
    }

    [Fact]
    public void AddressInTheSettings_IsConvertedByTheApp()
    {
        var settings = new ConfigurationBuilder()
            .AddInMemoryCollection([new("ConnectionStrings:Default", "postgres://acme_app:s3cret@db.example.com/acme_hr")])
            .Build();
        using var services = new ServiceCollection().AddInfrastructure(settings).BuildServiceProvider();
        using var scope = services.CreateScope();

        var connection = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.GetConnectionString();

        Assert.Equal("db.example.com", new NpgsqlConnectionStringBuilder(connection).Host);
    }
}
