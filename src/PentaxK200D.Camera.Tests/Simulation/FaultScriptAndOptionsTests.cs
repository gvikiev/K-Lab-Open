using PentaxK200D.Camera.Simulation;

namespace PentaxK200D.Camera.Tests.Simulation;

public sealed class FaultScriptAndOptionsTests
{
    [Fact]
    public void Script_maps_call_numbers_and_ranges_to_faults()
    {
        var script = FaultScript.Parse("Disconnect@3, corrupt@5-6; statusfail@10 ,importfail@2-3");

        Assert.Null(script.ForCapture(1));
        Assert.Equal(FaultKind.Disconnect, script.ForCapture(3));
        Assert.Equal(FaultKind.Corrupt, script.ForCapture(5));
        Assert.Equal(FaultKind.Corrupt, script.ForCapture(6));
        Assert.Null(script.ForCapture(7));
        Assert.True(script.FailsStatus(10));
        Assert.False(script.FailsStatus(9));
        Assert.False(script.FailsImport(1));
        Assert.True(script.FailsImport(3));
        Assert.False(script.IsEmpty);
    }

    [Fact]
    public void The_first_matching_rule_wins_when_ranges_overlap()
    {
        var script = FaultScript.Parse("timeout@2-4,busy@3");
        Assert.Equal(FaultKind.Timeout, script.ForCapture(3));
    }

    [Fact]
    public void Flaky_is_a_probability_and_an_empty_script_is_empty()
    {
        Assert.Equal(0.25, FaultScript.Parse("flaky=0.25").FlakyProbability);
        Assert.True(FaultScript.None.IsEmpty);
        Assert.True(FaultScript.Parse("  ").IsEmpty);
    }

    [Theory]
    [InlineData("explode@1")]
    [InlineData("corrupt")]
    [InlineData("corrupt@")]
    [InlineData("corrupt@0")]
    [InlineData("corrupt@x")]
    [InlineData("corrupt@5-3")]
    [InlineData("flaky=2")]
    [InlineData("flaky=abc")]
    public void A_malformed_script_fails_loudly(string text) => Assert.Throws<FormatException>(() => FaultScript.Parse(text));

    [Fact]
    public void The_simulator_is_requested_only_explicitly()
    {
        Assert.False(SimulationOptions.IsRequested([], _ => null));
        Assert.False(SimulationOptions.IsRequested(["--other"], _ => "0"));
        Assert.True(SimulationOptions.IsRequested(["--SIMULATE-CAMERA"], _ => null));
        Assert.True(SimulationOptions.IsRequested([], n => n == SimulationOptions.EnvEnable ? "1" : null));
        Assert.True(SimulationOptions.IsRequested([], n => n == SimulationOptions.EnvEnable ? "TRUE" : null));
        Assert.False(SimulationOptions.IsRequested([], n => n == SimulationOptions.EnvEnable ? "yes" : null));
    }

    [Fact]
    public void Options_are_read_from_the_environment()
    {
        var env = new Dictionary<string, string>
        {
            [SimulationOptions.EnvImages] = @"C:\pics",
            [SimulationOptions.EnvFaults] = "disconnect@2",
            [SimulationOptions.EnvSpeed] = "0.25",
            [SimulationOptions.EnvSeed] = "42",
            [SimulationOptions.EnvPending] = "3"
        };
        var o = SimulationOptions.FromEnvironment(n => env.GetValueOrDefault(n));

        Assert.Equal(@"C:\pics", o.ImageFolder);
        Assert.Equal(FaultKind.Disconnect, o.Faults.ForCapture(2));
        Assert.Equal(0.25, o.SpeedFactor);
        Assert.Equal(42, o.Seed);
        Assert.Equal(3, o.InitialPendingFrames);

        var defaults = SimulationOptions.FromEnvironment(_ => null);
        Assert.Null(defaults.ImageFolder);
        Assert.Equal(1.0, defaults.SpeedFactor);
        Assert.True(defaults.Faults.IsEmpty);
    }

    [Fact]
    public void A_session_registry_file_is_used_only_when_given_as_a_full_path()
    {
        // sim-stability start reliability (25 Nov 2026): an automated run keeps its sessions out of the photographer's sessions.json.
        var file = Path.Combine(Path.GetTempPath(), "k200d-sim", "sessions.json");
        Assert.Equal(file, SimulationOptions.FromEnvironment(n => n == SimulationOptions.EnvRegistry ? $"  {file} " : null).SessionRegistryFile);
        Assert.Null(SimulationOptions.FromEnvironment(_ => null).SessionRegistryFile);
        var ex = Assert.Throws<FormatException>(() => SimulationOptions.FromEnvironment(n => n == SimulationOptions.EnvRegistry ? "sessions.json" : null));
        Assert.Contains(SimulationOptions.EnvRegistry, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_settings_file_is_used_only_when_given_as_a_full_path()
    {
        // Review of b5c6f40 (I2): an automated run must not write the photographer's settings.json (Create session remembers its parent).
        var file = Path.Combine(Path.GetTempPath(), "k200d-sim", "settings.json");
        Assert.Equal(file, SimulationOptions.FromEnvironment(n => n == SimulationOptions.EnvSettings ? file : null).SettingsFile);
        Assert.Null(SimulationOptions.FromEnvironment(_ => null).SettingsFile);
        var ex = Assert.Throws<FormatException>(() => SimulationOptions.FromEnvironment(n => n == SimulationOptions.EnvSettings ? @"rel\settings.json" : null));
        Assert.Contains(SimulationOptions.EnvSettings, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_app_data_folder_holds_every_user_file_of_the_run()
    {
        // 25 Nov 2026: automated runs also wrote the photographer's presets.json, photo-advice.json and analysis-ai.json - one folder
        // now stands for %AppData%\PentaxK200D for every file the app keeps there.
        var folder = Path.Combine(Path.GetTempPath(), "k200d-sim-profile");
        var options = SimulationOptions.FromEnvironment(n => n == SimulationOptions.EnvAppData ? $" {folder} " : null);

        Assert.Equal(folder, options.AppDataFolder);
        Assert.Equal(Path.Combine(folder, "settings.json"), options.SettingsFile);
        Assert.Equal(Path.Combine(folder, "sessions.json"), options.SessionRegistryFile);
        Assert.Equal(Path.Combine(folder, "presets.json"), options.UserFile("presets.json"));
        Assert.Equal(Path.Combine(folder, "photo-advice.json"), options.UserFile("photo-advice.json"));
    }

    [Fact]
    public void Without_an_app_data_folder_user_files_are_the_photographers_own()
    {
        var options = SimulationOptions.FromEnvironment(_ => null);
        Assert.Null(options.AppDataFolder);
        Assert.Null(options.UserFile("presets.json"));
    }

    [Fact]
    public void A_named_settings_or_registry_file_wins_over_the_app_data_folder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "k200d-sim-profile");
        var settings = Path.Combine(Path.GetTempPath(), "elsewhere", "settings.json");
        var options = SimulationOptions.FromEnvironment(n => n switch
        {
            SimulationOptions.EnvAppData => folder,
            SimulationOptions.EnvSettings => settings,
            _ => null
        });
        Assert.Equal(settings, options.SettingsFile);
        Assert.Equal(Path.Combine(folder, "sessions.json"), options.SessionRegistryFile);
    }

    [Fact]
    public void An_app_data_folder_must_be_a_full_path()
    {
        var ex = Assert.Throws<FormatException>(() => SimulationOptions.FromEnvironment(n => n == SimulationOptions.EnvAppData ? "profile" : null));
        Assert.Contains(SimulationOptions.EnvAppData, ex.Message, StringComparison.Ordinal);
        Assert.Contains("full folder path", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("1", true)]
    [InlineData("true", true)]
    public void Unattended_is_off_unless_asked_for(string? value, bool expected)
    {
        // Review of b5c6f40 (I1): handing the foreground back makes the app untypeable, so only an unattended run (sim-stability) asks for it.
        Assert.Equal(expected, SimulationOptions.FromEnvironment(n => n == SimulationOptions.EnvUnattended ? value : null).Unattended);
    }

    [Fact]
    public void A_malformed_unattended_value_throws_with_its_name()
    {
        var ex = Assert.Throws<FormatException>(() => SimulationOptions.FromEnvironment(n => n == SimulationOptions.EnvUnattended ? "yes" : null));
        Assert.Contains(SimulationOptions.EnvUnattended, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SimulationOptions.EnvSpeed, "-1")]
    [InlineData(SimulationOptions.EnvSpeed, "fast")]
    [InlineData(SimulationOptions.EnvPending, "-2")]
    [InlineData(SimulationOptions.EnvFaults, "nonsense")]
    public void A_malformed_variable_throws_with_its_name(string name, string value)
    {
        var ex = Assert.Throws<FormatException>(() => SimulationOptions.FromEnvironment(n => n == name ? value : null));
        Assert.True(ex.Message.Contains(name, StringComparison.Ordinal) || ex.Message.Contains("Fault script", StringComparison.Ordinal));
    }
}
