using PentaxK200D.Camera.Tests.Sessions;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>FR v1.0 FR-AUT-03/04 (21 Nov 2026): an ISO bracket per sequence set, and presets that travel between computers as
/// a JSON file without overwriting what is already there.</summary>
public sealed class PresetExchangeAndIsoBracketTests
{
    [Fact]
    public void An_iso_bracket_lists_the_sensitivities_in_the_order_given()
    {
        Assert.True(IsoBracketing.TryParse("100, 400 1600", out var values, out var error), error);
        Assert.Equal(["100", "400", "1600"], values);
    }

    [Theory]
    [InlineData("50")]
    [InlineData("6400")]
    [InlineData("100, abc")]
    [InlineData("")]
    public void An_iso_the_K200D_cannot_take_is_refused(string text)
    {
        Assert.False(IsoBracketing.TryParse(text, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Exported_presets_read_back_the_same()
    {
        using var dir = new TempDirectory();
        var file = dir.Combine("presets-export.json");
        ShootingPreset[] presets = [new() { Name = "Night", Iso = "1600", ExposureMode = ExposureMode.Manual }, new() { Name = "Day", Iso = "100" }];

        Assert.True(PresetStore.TryExport(file, presets, out var error), error);
        var read = PresetStore.ReadExport(file, out error);

        Assert.Null(error);
        Assert.Equal(["Day", "Night"], read.Select(p => p.Name));
        Assert.Equal(ExposureMode.Manual, read.Single(p => p.Name == "Night").ExposureMode);
    }

    [Fact]
    public void A_file_that_is_not_a_preset_export_says_so()
    {
        using var dir = new TempDirectory();
        var file = dir.Combine("other.json");
        File.WriteAllText(file, "{\"schema\":99}");

        Assert.Empty(PresetStore.ReadExport(file, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Importing_never_replaces_a_preset_of_the_same_name()
    {
        ShootingPreset[] existing = [new() { Name = "Night", Iso = "800" }];
        ShootingPreset[] imported = [new() { Name = "night", Iso = "1600" }, new() { Name = "Macro", Iso = "100" }];

        var (merged, renamed) = PresetStore.Merge(existing, imported);

        Assert.Equal(3, merged.Count);
        Assert.Equal("800", merged.Single(p => p.Name == "Night").Iso);
        Assert.Equal("1600", merged.Single(p => p.Name == "night (imported)").Iso);
        Assert.Equal(1, renamed);
    }
}
