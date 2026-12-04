using PentaxK200D.Camera.Workflow;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>FR v1.0 FR-CAP-02 / FR-APP-03 (21 Nov 2026): the shutter, Test Shot and AF keys can be changed - never onto a key
/// the page already uses (ratings, labels, reject, region, strip keys) and never two actions on one key.</summary>
public sealed class HotkeyRulesTests
{
    [Theory]
    [InlineData("Space", "T", "F")]
    [InlineData("enter", "q", "F5")]
    public void Ordinary_choices_are_accepted(string capture, string test, string af) =>
        Assert.Null(HotkeyRules.Validate(capture, test, af));

    [Theory]
    [InlineData("Space", "Space", "F", "same key")]
    [InlineData("5", "T", "F", "ratings")]
    [InlineData("X", "T", "F", "reject")]
    [InlineData("Space", "R", "F", "region")]
    [InlineData("Space", "T", "Delete", "can't")]
    [InlineData("Space", "T", "Ctrl+F", "can't")]
    [InlineData("F10", "T", "F", "F10")]
    public void A_key_the_page_needs_or_a_double_use_is_refused(string capture, string test, string af, string mention) =>
        Assert.Contains(mention, HotkeyRules.Validate(capture, test, af), StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData(" t ", "T")]
    [InlineData("space", "Space")]
    [InlineData("f12", "F12")]
    public void Keys_are_written_one_way(string typed, string normal) =>
        Assert.Equal(normal, HotkeyRules.Normalize(typed));
}
