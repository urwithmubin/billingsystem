using Platform.Modules.Core.Numbering;
using Platform.SharedKernel.Numbering;

namespace Platform.Tests;

public sealed class NumberPatternTests
{
    [Theory]
    [InlineData("INV/{FY}/{BRANCH}/{SEQ}", "HO", "INV/2026-27/HO/{SEQ}")]
    [InlineData("INV/{FY}/{BRANCH}/{SEQ}", null, "INV/2026-27/{SEQ}")]
    [InlineData("PO-{CUSTOMER}-{YY}{MM}-{SEQ}", null, "PO-2612-{SEQ}")]
    public void Empty_tokens_drop_their_separator(string pattern, string? branch, string expected)
    {
        var context = new NumberingContext(new DateOnly(2026, 12, 2), null, "DEMO", branch, "2026-27");
        Assert.Equal(expected, NumberPattern.RenderScope(pattern, context));
    }
}
