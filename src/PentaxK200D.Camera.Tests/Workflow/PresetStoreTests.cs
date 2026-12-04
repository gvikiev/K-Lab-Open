using PentaxK200D.Camera.Tests.Sessions;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;
using Xunit;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>18 Nov 2026 UX audit 4.3: the preset file.</summary>
public sealed class PresetStoreTests
{
    [Fact]
    public void NoFile_NoPresets()
    {
        using var dir = new TempDirectory();
        Assert.Empty(new PresetStore(dir.Combine("presets.json")).Load());
    }

    [Fact]
    public void ARoundTripKeepsSetFieldsAndLeavesUnsetOnesNull()
    {
        using var dir = new TempDirectory();
        var store = new PresetStore(dir.Combine("presets.json"));
        var stars = new ShootingPreset
        {
            Name = "Stars",
            ExposureMode = ExposureMode.Bulb,
            Aperture = "2.8",
            Iso = "1600",
            BulbDuration = "30",
            WhiteBalance = WhiteBalanceMode.Daylight,
            FileFormat = CaptureFileFormat.Pef,
            SaveJpegCompanion = true
        };

        Assert.True(store.TrySave([stars], out var error), error);
        var loaded = Assert.Single(store.Load());

        Assert.Equal(stars, loaded);
        Assert.Null(loaded.AeMetering);
        Assert.Null(loaded.ShutterSpeed);
    }

    [Fact]
    public void NamesAreUniqueCaseInsensitively_AndSorted()
    {
        using var dir = new TempDirectory();
        var store = new PresetStore(dir.Combine("presets.json"));
        File.WriteAllText(store.FilePath,
            """{ "schema": 1, "presets": [ { "name": "b" }, { "name": "A", "iso": "100" }, { "name": "a", "iso": "200" } ] }""");

        var presets = store.Load();

        Assert.Equal(["a", "b"], presets.Select(p => p.Name.ToLowerInvariant()));
        Assert.Equal("200", presets[0].Iso);
    }

    [Fact]
    public void ACorruptFileReadsAsEmptyAndIsMovedAside()
    {
        using var dir = new TempDirectory();
        var store = new PresetStore(dir.Combine("presets.json"));
        File.WriteAllText(store.FilePath, "{ nope");

        Assert.Empty(store.Load());
        Assert.False(File.Exists(store.FilePath));
        Assert.Single(Directory.GetFiles(dir.Path, "presets.json.corrupt-*"));
    }

    [Fact]
    public void UnknownTopLevelFieldsOfANewerVersionSurviveASave()
    {
        using var dir = new TempDirectory();
        var store = new PresetStore(dir.Combine("presets.json"));
        File.WriteAllText(store.FilePath, """{ "schema": 1, "presets": [], "futureField": { "x": 1 } }""");

        Assert.True(store.TrySave([new ShootingPreset { Name = "Copy stand", Iso = "100" }], out _));

        Assert.Contains("futureField", File.ReadAllText(store.FilePath));
        Assert.Single(store.Load());
    }
}
