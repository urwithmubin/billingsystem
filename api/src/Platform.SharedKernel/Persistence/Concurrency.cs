using Microsoft.EntityFrameworkCore;
using Platform.SharedKernel.Domain;

namespace Platform.SharedKernel.Persistence;

public static class Concurrency
{
    /// <summary>
    /// Uses the row version the client last read, so a save over someone else's newer edit fails with
    /// <see cref="DbUpdateConcurrencyException"/> (returned to the client as 409).
    /// </summary>
    public static void Expect(DbContext db, AuditableEntity entity, uint? clientRowVersion)
    {
        if (clientRowVersion is { } version)
        {
            db.Entry(entity).Property(nameof(AuditableEntity.RowVersion)).OriginalValue = version;
        }
    }
}
