using System.Security.Principal;
using PentaxK200D.Camera.Broker;
using Xunit;

namespace PentaxK200D.Camera.Tests.Broker;

/// <summary>
/// Release audit 27.11.2026 B1: the camera helper's pipe admits the APP's user (passed as <c>--user &lt;SID&gt;</c>),
/// not the helper's own - on a standard account the helper runs as the administrator who answered the UAC prompt.
/// </summary>
public sealed class BrokerLaunchArgumentsTests
{
    private const string Pipe = "PentaxK200D.CameraBroker.1234.abcdef";
    private const string UserSid = "S-1-5-21-1004336348-1177238915-682003330-1001";

    [Fact]
    public void Build_CarriesThePipeTheParentAndTheUser()
    {
        var arguments = BrokerLaunchArguments.Build(Pipe, 1234, UserSid);

        Assert.Equal($"--pipe {Pipe} --parent 1234 --user {UserSid}", arguments);
    }

    [Fact]
    public void ForThisProcess_PassesTheCurrentUsersSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var arguments = BrokerLaunchArguments.ForThisProcess(Pipe);

        Assert.Contains($"--user {identity.User!.Value}", arguments);
        Assert.Contains($"--parent {Environment.ProcessId}", arguments);
    }

    [Fact]
    public void Parse_AcceptsWhatBuildWrites()
    {
        var args = BrokerLaunchArguments.Build(Pipe, 1234, UserSid).Split(' ');

        var launch = BrokerLaunchArguments.Parse(args, out var error);

        Assert.Null(error);
        Assert.NotNull(launch);
        Assert.Equal(Pipe, launch.PipeName);
        Assert.Equal(1234, launch.ParentId);
        Assert.Equal(UserSid, launch.UserSid);
    }

    [Fact]
    public void Parse_AcceptsAnEntraIdUser()
    {
        // Azure AD / Entra ID accounts are S-1-12-1-..., not S-1-5-21-...; they are real users too.
        const string entra = "S-1-12-1-1234567890-1234567890-1234567890-1234567890";

        var launch = BrokerLaunchArguments.Parse(["--pipe", Pipe, "--parent", "1", "--user", entra], out var error);

        Assert.Null(error);
        Assert.Equal(entra, launch!.UserSid);
    }

    [Fact]
    public void Parse_WithoutUser_RefusesWithAClearMessage()
    {
        var launch = BrokerLaunchArguments.Parse(["--pipe", Pipe, "--parent", "1234"], out var error);

        Assert.Null(launch);
        Assert.Contains("--user", error);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("S-1-5-32-544")] // BUILTIN\Administrators
    [InlineData("S-1-5-32-545")] // BUILTIN\Users
    [InlineData("S-1-1-0")]      // Everyone
    [InlineData("S-1-5-11")]     // Authenticated Users
    [InlineData("S-1-5-18")]     // SYSTEM
    [InlineData("S-1-5-4")]      // INTERACTIVE
    public void Parse_RefusesAUserThatIsNotAnAccount(string sid)
    {
        var launch = BrokerLaunchArguments.Parse(["--pipe", Pipe, "--parent", "1234", "--user", sid], out var error);

        Assert.Null(launch);
        Assert.NotNull(error);
    }

    [Fact]
    public void Parse_KeepsControlCharactersOfABadUserOutOfTheLogText()
    {
        // B1 review: the refusal text goes into the helper's log; a forged --user must not add log lines.
        var launch = BrokerLaunchArguments.Parse(
            ["--pipe", Pipe, "--parent", "1234", "--user", "bad\r\n2026-11-27 forged line\t\u001b[0m"], out var error);

        Assert.Null(launch);
        Assert.NotNull(error);
        Assert.DoesNotContain(error, char.IsControl);
        Assert.Contains("bad", error);
        Assert.Contains("forged line", error);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a\r\nb", "ab")]
    [InlineData("\u0000x\u007f\u0085y\t", "xy")]
    public void ForLog_StripsControlCharacters(string raw, string expected)
    {
        Assert.Equal(expected, BrokerLaunchArguments.ForLog(raw));
    }

    [Theory]
    [InlineData("--pipe", "OtherApp.Pipe", "--parent", "1")]
    [InlineData("--pipe", Pipe, "--parent", "0")]
    [InlineData("--pipe", Pipe, "--parent", "x")]
    public void Parse_KeepsRefusingABadPipeOrParent(string a, string b, string c, string d)
    {
        var launch = BrokerLaunchArguments.Parse([a, b, c, d, "--user", UserSid], out var error);

        Assert.Null(launch);
        Assert.NotNull(error);
    }

    [Fact]
    public void PipeSddl_AdmitsOnlyTheAppUserAndSystem_AndDeniesNetworkLogonsFirst()
    {
        Assert.Equal($"D:P(D;;GA;;;NU)(A;;GA;;;{UserSid})(A;;GA;;;SY)", BrokerLaunchArguments.PipeSddl(UserSid));
    }

    [Fact]
    public void CheckParentUser_RefusesAParentRunningAsSomeoneElse()
    {
        Assert.Null(BrokerLaunchArguments.CheckParentUser(UserSid, UserSid));
        Assert.Null(BrokerLaunchArguments.CheckParentUser(UserSid, parentUserSid: null)); // token not readable: the pid check stays
        Assert.NotNull(BrokerLaunchArguments.CheckParentUser(UserSid, "S-1-5-21-1004336348-1177238915-682003330-500"));
    }
}
