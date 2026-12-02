namespace Platform.SharedKernel.Domain;

/// <summary>
/// A request that is well-formed but breaks a business rule (not enough stock, closed period, over-billing).
/// Returned to the client as 422 with the message as the problem title, and the field when one applies.
/// </summary>
public class BusinessRuleException(string message, string? field = null) : Exception(message)
{
    public string? Field { get; } = field;
}
