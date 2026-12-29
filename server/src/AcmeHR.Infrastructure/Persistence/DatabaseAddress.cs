using Npgsql;

namespace AcmeHR.Infrastructure.Persistence;

internal static class DatabaseAddress
{
    /// <summary>
    /// Hosting companies such as Render hand out an address like postgres://user:password@host/database. The
    /// database driver only understands "Host=...;Database=...", so it is written that way.
    /// </summary>
    public static string? ToConnectionString(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("postgres" or "postgresql"))
        {
            return address;
        }

        var login = uri.UserInfo.Split(':', 2);
        var connection = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(login[0]),
            Password = Uri.UnescapeDataString(login.ElementAtOrDefault(1) ?? string.Empty),
        };

        if (uri.Port > 0)
        {
            connection.Port = uri.Port;
        }

        var sslMode = uri.Query.TrimStart('?').Split('&')
            .FirstOrDefault(option => option.StartsWith("sslmode=", StringComparison.OrdinalIgnoreCase))?.Split('=')[1];
        if (Enum.TryParse<SslMode>(sslMode?.Replace("-", string.Empty), ignoreCase: true, out var parsed))
        {
            connection.SslMode = parsed;
        }

        return connection.ConnectionString;
    }
}
