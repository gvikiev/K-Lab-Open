using PentaxK200D.Camera.Sessions;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>photo-sessions stage 2 review 7.3: "Delete folder to Recycle Bin" must never take the default root, another
/// session or a Windows shell folder with it.</summary>
public sealed class SessionFolderDeletionGuardTests
{
    private static readonly string[] None = [];

    private static string? Reason(string target, string? defaultRoot = null, string[]? sessions = null, string[]? shell = null) =>
        SessionFolderDeletionGuard.GetRefusalReason(target, defaultRoot, sessions ?? None, shell ?? None);

    [Fact]
    public void OrdinarySessionFolder_IsAllowed()
    {
        Assert.Null(Reason(@"D:\Photo\2026-11-17 Slides", @"D:\Photo", [@"D:\Photo\2026-11-16 Moon"], [@"C:\Users\me\Pictures"]));
    }

    [Theory]
    [InlineData(@"D:\")]
    [InlineData(@"D:")]
    [InlineData(@"relative\folder")]
    public void DriveRootOrRelativePath_IsRefused(string target)
    {
        Assert.NotNull(Reason(target));
    }

    [Theory]
    [InlineData(@"D:\Photo")]
    [InlineData(@"D:\Photo\")]
    [InlineData(@"d:\PHOTO")]
    [InlineData(@"D:\")]
    public void DefaultRootOrItsParent_IsRefused(string target)
    {
        Assert.NotNull(Reason(target, defaultRoot: @"D:\Photo"));
    }

    [Fact]
    public void ParentOfAnotherSession_IsRefused()
    {
        Assert.NotNull(Reason(@"D:\Archive", sessions: [@"D:\Archive\2026-11-16 Moon"]));
        Assert.NotNull(Reason(@"D:\Archive\2026-11-16 Moon", sessions: [@"D:\Archive\2026-11-16 Moon"]));
    }

    [Fact]
    public void NamePrefixIsNotAParent()
    {
        // D:\Photo is not a parent of D:\Photos (trailing-separator comparison).
        Assert.Null(Reason(@"D:\Photo", defaultRoot: @"D:\Photos", sessions: [@"D:\Photos\x"], shell: [@"D:\PhotosShell"]));
        Assert.False(SessionFolderDeletionGuard.IsSameOrParent(@"D:\Photo", @"D:\Photos"));
        Assert.True(SessionFolderDeletionGuard.IsSameOrParent(@"D:\Photo", @"D:\Photo\x"));
    }

    [Fact]
    public void ShellFolderOrItsParent_IsRefused()
    {
        string[] shell = [@"C:\Users\me\Pictures"];
        Assert.NotNull(Reason(@"C:\Users\me\Pictures", shell: shell));
        Assert.NotNull(Reason(@"C:\Users\me", shell: shell));
        Assert.Null(Reason(@"C:\Users\me\Pictures\2026-11-17 Slides", shell: shell));
    }

    [Fact]
    public void KnownShellFolders_IncludesPicturesAndProfile()
    {
        var folders = SessionFolderDeletionGuard.KnownShellFolders();
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), folders);
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), folders);
    }
}
