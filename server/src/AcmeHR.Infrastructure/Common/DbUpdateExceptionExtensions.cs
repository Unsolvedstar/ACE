using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AcmeHR.Infrastructure.Common;

public static class DbUpdateExceptionExtensions
{
    /// <summary>True if the database refused to save something because there is already one like it.</summary>
    public static bool IsDuplicate(this DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
