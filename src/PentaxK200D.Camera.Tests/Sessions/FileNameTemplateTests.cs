using PentaxK200D.Camera.Sessions;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>FR v1.0 FR-TRF-04 (21 Nov 2026): the session's file-name prefix may be a template with tokens; a plain prefix
/// keeps its old meaning (Prefix_0001).</summary>
public sealed class FileNameTemplateTests
{
    private static readonly DateTime Now = new(2026, 11, 21, 10, 15, 30);

    [Theory]
    [InlineData("Slide", false)]
    [InlineData("", false)]
    [InlineData("{Session}_{N:0000}", true)]
    public void Only_a_prefix_with_a_brace_is_a_template(string prefix, bool expected) =>
        Assert.Equal(expected, FileNameTemplate.IsTemplate(prefix));

    [Theory]
    [InlineData("{Session}_{N:0000}_{Date}_{Time}")]
    [InlineData("{N}")]
    [InlineData("shot_{Date}_{Time}")]
    public void A_template_with_a_counter_or_a_time_is_valid(string template) =>
        Assert.Null(FileNameTemplate.Validate(template));

    [Theory]
    [InlineData("{Session}_{Foo}", "{Foo}")]
    [InlineData("{Session}_{Date}", "{N}")]
    [InlineData("{Session_{N}", "brace")]
    [InlineData("{N:00x}", "{N:00x}")]
    [InlineData("{Session}:{N:000}", "':'")]
    [InlineData("a..b_{N}", "'..'")]
    [InlineData("x/{N}", "'/'")]
    public void A_broken_template_says_what_is_wrong(string template, string mention) =>
        Assert.Contains(mention, FileNameTemplate.Validate(template), StringComparison.Ordinal);

    [Fact]
    public void The_counter_continues_from_the_files_already_in_the_folder_whatever_their_date()
    {
        using var dir = new TempDirectory();
        dir.WriteFile("Wedding_0003_20261120.PEF", DateTime.UtcNow);
        dir.WriteFile("Wedding_0007_20261120.JPG", DateTime.UtcNow);
        dir.WriteFile("Other_0050_20261120.JPG", DateTime.UtcNow);

        Assert.Equal("Wedding_0008_20261121", FileNameTemplate.Next(dir.Path, "{Session}_{N:0000}_{Date}", "Wedding", Now));
    }

    [Fact]
    public void A_frame_waiting_in_the_trash_keeps_its_number()
    {
        using var dir = new TempDirectory();
        dir.WriteFile(@".k200d-trash\batch\Wedding_0012.PEF", DateTime.UtcNow);

        Assert.Equal("Wedding_0013", FileNameTemplate.Next(dir.Path, "{Session}_{N:0000}", "Wedding", Now));
    }

    [Fact]
    public void Tokens_are_filled_and_the_session_name_is_made_safe_for_a_file_name()
    {
        using var dir = new TempDirectory();

        Assert.Equal("My_Shoot_20261121_101530", FileNameTemplate.Next(dir.Path, "{Session}_{Date}_{Time}", "My/Shoot", Now));
        Assert.Equal("1", FileNameTemplate.Next(dir.Path, "{N}", "x", Now));
    }
}
