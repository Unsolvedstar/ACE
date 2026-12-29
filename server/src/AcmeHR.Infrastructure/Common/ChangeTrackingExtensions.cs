using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Common;

internal static class ChangeTrackingExtensions
{
    /// <summary>
    /// Forgets changes that couldn't be saved. Otherwise they would be tried again, and fail again, with
    /// everything that is saved after them.
    /// </summary>
    public static void DiscardUnsavedChanges(this DbContext dbContext)
    {
        foreach (var entry in dbContext.ChangeTracker.Entries().ToList())
        {
            if (entry.State == EntityState.Added)
            {
                entry.State = EntityState.Detached;
            }
            else if (entry.State != EntityState.Unchanged)
            {
                entry.CurrentValues.SetValues(entry.OriginalValues);
                entry.State = EntityState.Unchanged;
            }
        }
    }
}
