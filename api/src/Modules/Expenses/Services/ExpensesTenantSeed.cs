using Platform.Modules.Expenses.Domain;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Expenses.Services;

/// <summary>Common expense categories for a new tenant; tenants can rename or deactivate them.</summary>
public sealed class ExpensesTenantSeed(PlatformDbContext db) : ITenantSeed
{
    public Task SeedAsync(CancellationToken ct)
    {
        foreach (var (code, name, project) in new[]
                 {
                     ("TRAVEL", "Travel and fares", false), ("HOTEL", "Hotel and lodging", false), ("FOOD", "Meals", false),
                     ("CONVEY", "Local conveyance", false), ("SITE", "Site expenses", true), ("MATERIAL", "Material purchase", true),
                     ("SUBCON", "Subcontractor and labour", true), ("OFFICE", "Office and admin", false), ("MISC", "Miscellaneous", false),
                 })
        {
            db.Add(new ExpenseCategory { Code = code, Name = name, RequiresProject = project });
        }

        return Task.CompletedTask;
    }
}
