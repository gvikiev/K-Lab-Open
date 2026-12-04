using System.Text.Json;
using PentaxK200D.Core.Configuration;
using Xunit;

namespace PentaxK200D.Camera.Tests;

/// <summary>The Capture page's "Autofocus before each shot" box is remembered in settings.json (beta audit 4 Dec 2026).</summary>
public sealed class AutoFocusSettingTests
{
    [Fact]
    public void NewAndOlderSettingsFilesStartWithAutofocusOn()
    {
        Assert.True(new CameraConnectionOptions().AutoFocusBeforeShot);

        // A settings.json written before the box was remembered does not mention it: it reads as on, as it always did.
        var older = JsonSerializer.Deserialize<CameraConnectionOptions>("""{ "TimeoutSeconds": 20, "OutputDirectory": "" }""");
        Assert.NotNull(older);
        Assert.True(older!.AutoFocusBeforeShot);
        Assert.Equal(20, older.TimeoutSeconds);
    }

    [Fact]
    public void AnAutofocusOffChoiceSurvivesTheRoundTrip()
    {
        var saved = JsonSerializer.Serialize(new CameraConnectionOptions { AutoFocusBeforeShot = false });
        var loaded = JsonSerializer.Deserialize<CameraConnectionOptions>(saved);

        Assert.NotNull(loaded);
        Assert.False(loaded!.AutoFocusBeforeShot);
    }
}
