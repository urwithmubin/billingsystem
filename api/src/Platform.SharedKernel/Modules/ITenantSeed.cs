namespace Platform.SharedKernel.Modules;

/// <summary>
/// Default data a module creates for every new tenant (roles, numbering rules, units, taxes). Runs inside the
/// new tenant's scope during provisioning; entities are added to the context and saved by the provisioner.
/// </summary>
public interface ITenantSeed
{
    Task SeedAsync(CancellationToken ct);
}
