using PentaxK200D.Camera.Library;
using PentaxK200D.Camera.Sessions;
using PentaxK200D.Camera.Tests.Sessions;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Tests.Library;

/// <summary>Review RV-O3 / RV-O4: where the cache of a session and of a plain folder lives.</summary>
public sealed class PhotoSourceTests
{
    private const string Root = @"C:\Lib";

    [Fact]
    public void Same_folder_spelled_differently_maps_to_one_cache()
    {
        var a = LibraryFolderLayout.CacheFolderFor(@"C:\X\Shots", Root);
        Assert.Equal(a, LibraryFolderLayout.CacheFolderFor(@"c:\x\shots\", Root));
        Assert.Equal(a, LibraryFolderLayout.CacheFolderFor(@"C:\X\.\Shots", Root));
    }

    [Fact]
    public void Different_folders_map_to_different_caches() =>
        Assert.NotEqual(LibraryFolderLayout.CacheFolderFor(@"C:\X\Shots", Root), LibraryFolderLayout.CacheFolderFor(@"C:\X\Other", Root));

    [Fact]
    public void A_folder_source_cache_is_under_the_library_root()
    {
        var source = new FolderPhotoSource(@"C:\X\Shots", "Shots", Root);
        Assert.StartsWith(Root, source.CacheFolder);
        Assert.False(source.IsSession);
        Assert.Equal(16, Path.GetFileName(source.CacheFolder).Length);
        Assert.StartsWith(source.CacheFolder, source.AnalysisFolder);
        Assert.StartsWith(source.CacheFolder, source.MarksFilePath);
    }

    [Fact]
    public void A_session_source_cache_is_the_dot_k200d_folder()
    {
        var source = new SessionPhotoSource(@"C:\X\Session", "Session");
        Assert.Equal(@"C:\X\Session\.k200d", source.CacheFolder);
        Assert.True(source.IsSession);
    }

    [Fact]
    public void Marks_saved_to_a_library_cache_load_back_keyed_by_the_frames_folder()
    {
        using var frames = new TempDirectory();
        using var library = new TempDirectory();
        var photo = frames.WriteFile("a.jpg", DateTime.UtcNow);
        var source = new FolderPhotoSource(frames.Path, "frames", library.Path);

        Assert.True(SessionMarksStore.TrySaveTo(source.MarksFilePath, [new FrameMark("a.jpg", 4, false)], out var error), error);
        var marks = SessionMarksStore.LoadFrom(frames.Path, source.MarksFilePath);

        Assert.Equal(4, marks[SessionMarksStore.Key(frames.Path, photo)].Rating);
        Assert.Single(Directory.GetFileSystemEntries(frames.Path));
    }

    [Fact]
    public void A_folder_with_session_json_opens_as_a_session_any_other_as_a_library_folder()
    {
        // Final review I2: Review and Rules decide session vs plain folder the same way, so they share one cache.
        using var session = new TempDirectory();
        using var plain = new TempDirectory();
        File.WriteAllText(session.Combine(SessionFolderLayout.SessionFileName), "{}");

        var asSession = PhotoSource.ForFolder(session.Path + "\\", Root);
        var asFolder = PhotoSource.ForFolder(plain.Path, Root);

        Assert.IsType<SessionPhotoSource>(asSession);
        Assert.Equal(session.Path, asSession.FolderPath);
        Assert.Equal(Path.GetFileName(session.Path), asSession.DisplayName);
        Assert.Equal(new FolderPhotoSource(plain.Path, Path.GetFileName(plain.Path), Root), asFolder);
    }
}
