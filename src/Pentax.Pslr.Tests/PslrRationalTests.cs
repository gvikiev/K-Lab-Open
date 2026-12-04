using Pentax.Pslr.Models;

namespace Pentax.Pslr.Tests;

public class PslrRationalTests
{
    [Fact]
    public void ToString_ZeroOverZero_IsAmbiguousMarker_NotZero()
    {
        // Audit P2-4: a genuinely zero value (e.g. "0/1") and "the camera didn't report anything for this
        // field" (0/0) used to both print as "0", which is indistinguishable from a real zero reading.
        Assert.Equal("?", new PslrRational(0, 0).ToString());
    }

    [Fact]
    public void ToString_WholeNumber_HasNoSlash()
    {
        Assert.Equal("30", new PslrRational(30, 1).ToString());
    }

    [Fact]
    public void ToString_Fraction_IsNominatorSlashDenominator()
    {
        Assert.Equal("1/250", new PslrRational(1, 250).ToString());
    }

    [Fact]
    public void ToDouble_ZeroDenominator_IsNull()
    {
        Assert.Null(new PslrRational(5, 0).ToDouble());
    }
}
