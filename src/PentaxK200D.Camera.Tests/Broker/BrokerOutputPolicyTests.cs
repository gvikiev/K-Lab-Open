using PentaxK200D.Camera.Broker;
using PentaxK200D.Camera.Tests.Sessions;
using Xunit;

namespace PentaxK200D.Camera.Tests.Broker;

/// <summary>18 Nov 2026 audit, section 7: what the elevated camera helper refuses to write into.</summary>
public sealed class BrokerOutputPolicyTests
{
    private static readonly string[] Protected = [@"C:\Windows", @"C:\Program Files", @"C:\ProgramData"];

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\System32\drivers")]
    [InlineData(@"c:\program files\Pentax")]
    [InlineData(@"C:\ProgramData\x")]
    public void SystemFolders_AreRefused(string folder) =>
        Assert.NotNull(BrokerOutputPolicy.Check(folder, Protected));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"relative\folder")]
    [InlineData(@"C:\")]
    [InlineData(@"\\?\C:\Photos")]
    public void InvalidOrRootPaths_AreRefused(string? folder) =>
        Assert.NotNull(BrokerOutputPolicy.Check(folder, Protected));

    [Fact]
    public void AnOrdinaryUserFolder_IsAllowed()
    {
        using var dir = new TempDirectory();
        Assert.Null(BrokerOutputPolicy.Check(dir.Combine("2026-11-18 Slides"), Protected));
    }

    [Fact]
    public void ASimilarlyNamedSibling_IsNotTakenForTheSystemFolder() =>
        Assert.Null(BrokerOutputPolicy.Check(@"C:\WindowsPhotos\Session", Protected));

    [Fact]
    public void AShortNameOfAProtectedFolder_IsRefused()
    {
        // Review 20 Nov 2026: C:\PROGRA~3 is ProgramData, but the string compare did not know that.
        using var dir = new TempDirectory();
        var longPath = Directory.CreateDirectory(dir.Combine("A Long Protected Folder Name")).FullName;
        var buffer = new System.Text.StringBuilder(1024);
        if (GetShortPathName(longPath, buffer, buffer.Capacity) == 0 || buffer.ToString() == longPath)
        {
            return; // 8.3 names are switched off on this volume: nothing to test
        }

        var shortPath = buffer.ToString();
        Assert.Null(BrokerOutputPolicy.Check(Path.Combine(shortPath, "session"), [dir.Combine("elsewhere")]));
        var refusal = BrokerOutputPolicy.Check(Path.Combine(shortPath, "session"), [longPath]);
        Assert.NotNull(refusal);
        Assert.Contains("system folder", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void AFolderTheHelperCannotSee_IsRefusedWithTheReason()
    {
        // Review 20 Nov 2026: a mapped network drive is visible to the user's probe but not to the elevated helper.
        var unused = Enumerable.Range('D', 'Z' - 'D' + 1).Select(c => $"{(char)c}:\\")
            .First(root => !Directory.Exists(root));

        var refusal = BrokerOutputPolicy.CheckVisibleToHelper(Path.Combine(unused, "Shoots"));

        Assert.NotNull(refusal);
        Assert.Contains("mapped", refusal, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ANetworkPathTheHelperCannotReach_IsNotBlamedOnADriveMapping()
    {
        // Review 21 Nov 2026: a \\server\share path was told to "use the network path" - which it already was.
        var reason = BrokerOutputPolicy.NotVisibleReason(@"\\nas\photos\Shoots");

        Assert.DoesNotContain("mapped", reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sign-in", reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Credential Manager", reason, StringComparison.Ordinal);
        Assert.Contains("local folder", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ADriveLetterTheHelperCannotSee_StillPointsAtTheMapping() =>
        Assert.Contains("mapped", BrokerOutputPolicy.NotVisibleReason(@"Z:\Shoots"), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void AnExistingFolder_IsVisibleToTheHelper()
    {
        using var dir = new TempDirectory();
        Assert.Null(BrokerOutputPolicy.CheckVisibleToHelper(dir.Path));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "GetShortPathNameW")]
    private static extern uint GetShortPathName(string longPath, System.Text.StringBuilder shortPath, int bufferLength);

    [Fact]
    public void AJunctionOnThePath_IsRefused()
    {
        using var dir = new TempDirectory();
        var target = Directory.CreateDirectory(dir.Combine("target")).FullName;
        var link = dir.Combine("link");
        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Creating a symbolic link needs Developer Mode or elevation; nothing to test without it.
            return;
        }

        Assert.NotNull(BrokerOutputPolicy.Check(Path.Combine(link, "session"), Protected));
    }
}

/// <summary>Review 20 Nov 2026: the folder was checked for links before the exposure but written after it (minutes for Bulb);
/// the elevated helper now re-checks right before each file is written.</summary>
public sealed class ElevatedWriteLinkCheckTests
{
    [Fact]
    public async Task AFolderSwappedForALinkAfterTheCheck_IsNotWrittenThrough()
    {
        using var dir = new TempDirectory();
        var target = Directory.CreateDirectory(dir.Combine("target")).FullName;
        var link = dir.Combine("session");
        if (!TryCreateDirectoryLink(link, target))
        {
            return; // no symbolic-link or junction rights here: nothing to test
        }

        await Assert.ThrowsAsync<IOException>(() =>
            PentaxK200D.Camera.Services.PentaxPslrCameraService.WriteCapturedFileAsync(link, "IMGP0001", "jpg", [1, 2, 3], CancellationToken.None, refuseLinks: true));
        Assert.Empty(Directory.GetFiles(target));
    }

    [Fact]
    public async Task AnOrdinaryFolder_IsStillWritten()
    {
        using var dir = new TempDirectory();
        var path = await PentaxK200D.Camera.Services.PentaxPslrCameraService.WriteCapturedFileAsync(
            dir.Path, "IMGP0001", "jpg", [1, 2, 3], CancellationToken.None, refuseLinks: true);

        Assert.True(File.Exists(path));
    }

    private static bool TryCreateDirectoryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        // A junction needs no special right.
        var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false
        });
        mklink?.WaitForExit(10000);
        return Directory.Exists(link);
    }
}
