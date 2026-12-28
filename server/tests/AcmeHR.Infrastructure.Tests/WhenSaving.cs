using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AcmeHR.Infrastructure.Tests;

/// <summary>Runs something at the moment that changes are about to be saved.</summary>
internal sealed class WhenSaving(Func<Task> action) : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await action();
        return result;
    }
}
