using PentaxK200D.Camera.Library;

namespace PentaxK200D.Camera.Tests.Library;

public sealed class LibraryFolderLayoutTests
{
    [Fact]
    public void Without_the_variable_the_root_is_the_photographers_library()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PentaxK200D", "library");
        Assert.Equal(expected, LibraryFolderLayout.RootFrom(_ => null));
        Assert.Equal(expected, LibraryFolderLayout.RootFrom(_ => "  "));
    }

    [Fact]
    public void The_variable_moves_the_library_to_a_throw_away_folder()
    {
        // 25 Nov 2026: every simulator run that opened a temporary folder in Review left a cache under the photographer's
        // %LocalAppData%\PentaxK200D\library - an automated run keeps them in its own folder.
        var folder = Path.Combine(Path.GetTempPath(), "k200d-sim", "library");
        Assert.Equal(folder, LibraryFolderLayout.RootFrom(n => n == LibraryFolderLayout.RootVariable ? $" {folder} " : null));
    }

    [Fact]
    public void A_relative_library_folder_is_refused_loudly()
    {
        var ex = Assert.Throws<FormatException>(() => LibraryFolderLayout.RootFrom(n => n == LibraryFolderLayout.RootVariable ? "library" : null));
        Assert.Contains(LibraryFolderLayout.RootVariable, ex.Message, StringComparison.Ordinal);
    }
}
