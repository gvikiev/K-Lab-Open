using PentaxK200D.Camera.Services;

namespace PentaxK200D.Camera.Tests;

/// <summary>
/// Roadmap A1 / 2.2: the Bulb duration accepts plain seconds and M:SS, keeps the (0, 3600] s bounds, and never
/// turns bad input into a default duration (same rule as audit P1-1 for the other value parsers).
/// </summary>
public class BulbDurationParserTests
{
    [Theory]
    [InlineData("90", 90.0)]
    [InlineData("90.5", 90.5)]
    [InlineData("0.5", 0.5)]
    [InlineData("3600", 3600.0)]
    [InlineData(" 5 ", 5.0)]
    [InlineData("1:30", 90.0)]
    [InlineData("01:30", 90.0)]
    [InlineData("0:05", 5.0)]
    [InlineData("59:59", 3599.0)]
    [InlineData("60:00", 3600.0)]
    public void TryParse_AcceptsSecondsAndMinutesSeconds(string input, double expectedSeconds)
    {
        Assert.True(BulbDurationParser.TryParse(input, out var duration));
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), duration);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("0:00")]
    [InlineData("-5")]
    [InlineData("-1:30")]
    [InlineData("+5")]
    [InlineData("1e2")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("3600.1")]
    [InlineData("60:01")]
    [InlineData("61:00")]
    [InlineData("1:60")]
    [InlineData("1:75")]
    [InlineData("1:5")]
    [InlineData("1:300")]
    [InlineData("1:30.5")]
    [InlineData(":30")]
    [InlineData("1:")]
    [InlineData("1:30:00")]
    [InlineData("100:00")]
    [InlineData("1,5")]
    [InlineData("5s")]
    public void TryParse_RejectsInvalidInput(string? input)
    {
        Assert.False(BulbDurationParser.TryParse(input, out var duration));
        Assert.Equal(default, duration);
    }

    [Fact]
    public void TryParse_UsesInvariantCulture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // A comma-decimal culture must not change what "2.5" means or make "2,5" valid.
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ru-RU");
            Assert.True(BulbDurationParser.TryParse("2.5", out var duration));
            Assert.Equal(TimeSpan.FromSeconds(2.5), duration);
            Assert.False(BulbDurationParser.TryParse("2,5", out _));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }
}
