using PentaxK200D.Camera.Sessions;
using PentaxK200D.Core.Models.Analysis;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>ONNX plan v7 T6.9 (ADR-13 item 3): "This is intentional" for one shot or for the session - the immutable model and the
/// session's <c>.k200d\advice-suppressions.json</c>.</summary>
public sealed class AdviceSuppressionStoreTests
{
    private static readonly DateTime Written = new(2026, 11, 22, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_shot_suppression_hides_the_rule_for_that_shot_only_and_a_session_one_for_all()
    {
        var s = AdviceSuppressions.None
            .Hide("composition.horizon-tilt", AdviceSuppressionScope.Frame, "A.JPG")
            .Hide("colour.cast", AdviceSuppressionScope.Session, null);

        Assert.Equal(["colour.cast", "composition.horizon-tilt"], s.RulesFor("a.jpg").Order());
        Assert.Equal(["colour.cast"], s.RulesFor("B.JPG"));
        Assert.Equal(["colour.cast"], s.RulesFor(null));          // a test shot: the session's rules only
        Assert.Equal(AdviceSuppressionScope.Frame, s.ScopeOf("composition.horizon-tilt", "A.JPG"));
        Assert.Equal(AdviceSuppressionScope.Session, s.ScopeOf("colour.cast", "A.JPG"));
        Assert.Null(s.ScopeOf("composition.horizon-tilt", "B.JPG"));
        Assert.Equal(2, s.Count);
    }

    [Fact]
    public void Hiding_twice_changes_nothing_and_a_shot_scope_needs_a_key()
    {
        var once = AdviceSuppressions.None.Hide("x", AdviceSuppressionScope.Session, null);

        Assert.Same(once, once.Hide("x", AdviceSuppressionScope.Session, null));
        Assert.Throws<ArgumentException>(() => once.Hide("y", AdviceSuppressionScope.Frame, null));
        Assert.Same(once, once.Hide("y", AdviceSuppressionScope.Always, null));   // "always" lives in the global settings
    }

    [Fact]
    public void Suppressions_round_trip_and_shots_that_are_gone_are_dropped()
    {
        using var dir = new TempDirectory();
        dir.WriteFile("a.jpg", Written);
        var s = AdviceSuppressions.None
            .Hide("composition.horizon-tilt", AdviceSuppressionScope.Frame, SessionMarksStore.Key(dir.Path, dir.Combine("a.jpg")))
            .Hide("light.sky-clipping", AdviceSuppressionScope.Frame, "GONE.JPG")
            .Hide("colour.cast", AdviceSuppressionScope.Session, null);

        Assert.True(AdviceSuppressionStore.TrySave(dir.Path, s, out var error), error);
        var read = AdviceSuppressionStore.Load(dir.Path);

        Assert.Equal(["colour.cast"], read.SessionRules);
        var frame = Assert.Single(read.FrameRules);
        Assert.Equal("A.JPG", frame.Key);
        Assert.Equal(["composition.horizon-tilt"], frame.Value);
    }

    [Fact]
    public void A_missing_file_hides_nothing_and_a_corrupt_one_is_moved_aside()
    {
        using var dir = new TempDirectory();
        Assert.True(AdviceSuppressionStore.Load(dir.Path).IsEmpty);

        Directory.CreateDirectory(dir.Combine(".k200d"));
        File.WriteAllText(AdviceSuppressionStore.FilePath(dir.Path), "{ not json");

        Assert.True(AdviceSuppressionStore.Load(dir.Path).IsEmpty);
        Assert.False(File.Exists(AdviceSuppressionStore.FilePath(dir.Path)));
        Assert.NotEmpty(Directory.GetFiles(dir.Combine(".k200d"), "advice-suppressions.json.corrupt-*"));
    }
}
