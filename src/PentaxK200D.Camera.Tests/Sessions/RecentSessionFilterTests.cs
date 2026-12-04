using PentaxK200D.Camera.Sessions;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>Start window "Recent sessions": search, date groups and "Select all" (22 Nov 2026).</summary>
public sealed class RecentSessionFilterTests
{
    private sealed record Row(string Name, string Path, DateTimeOffset Opened, bool IsCurrent = false)
    {
        public bool IsSelected { get; set; }
    }

    // A fixed zone with no daylight saving, so the day boundaries do not depend on the machine running the tests.
    private static readonly TimeZoneInfo Kyiv = TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2");

    private static DateTimeOffset Local(int y, int mo, int d, int h, int mi) => new(y, mo, d, h, mi, 0, TimeSpan.FromHours(2));

    private static readonly DateTimeOffset Now = Local(2026, 11, 22, 15, 30);

    private static IReadOnlyList<RecentSessionGroup<Row>> Group(IEnumerable<Row> rows, string? query, DateTimeOffset? now = null) =>
        RecentSessionFilter.Group(rows, r => r.Name, r => r.Path, r => r.Opened, query, now ?? Now, Kyiv);

    [Theory]
    [InlineData(2026, 11, 22, 0, 0, RecentSessionAge.Today)]
    [InlineData(2026, 11, 22, 23, 59, RecentSessionAge.Today)]          // later today than "now" - still today
    [InlineData(2026, 11, 23, 9, 0, RecentSessionAge.Today)]            // clock went back: never "older"
    [InlineData(2026, 11, 21, 23, 59, RecentSessionAge.Yesterday)]
    [InlineData(2026, 11, 21, 0, 0, RecentSessionAge.Yesterday)]
    [InlineData(2026, 11, 20, 23, 59, RecentSessionAge.ThisWeek)]       // 2 days ago
    [InlineData(2026, 11, 16, 0, 0, RecentSessionAge.ThisWeek)]         // 6 days ago - last day of the 7
    [InlineData(2026, 11, 15, 23, 59, RecentSessionAge.ThisMonth)]      // 7 days ago
    [InlineData(2026, 10, 24, 0, 0, RecentSessionAge.ThisMonth)]        // 29 days ago
    [InlineData(2026, 10, 23, 23, 59, RecentSessionAge.Older)]          // 30 days ago
    [InlineData(2020, 1, 1, 12, 0, RecentSessionAge.Older)]
    public void Ages_follow_local_calendar_days(int y, int mo, int d, int h, int mi, RecentSessionAge expected) =>
        Assert.Equal(expected, RecentSessionFilter.AgeOf(Local(y, mo, d, h, mi), Now, Kyiv));

    [Fact]
    public void Midnight_moves_a_session_from_today_to_yesterday()
    {
        var opened = Local(2026, 11, 22, 23, 58);

        Assert.Equal(RecentSessionAge.Today, RecentSessionFilter.AgeOf(opened, Local(2026, 11, 22, 23, 59), Kyiv));
        Assert.Equal(RecentSessionAge.Yesterday, RecentSessionFilter.AgeOf(opened, Local(2026, 11, 23, 0, 0), Kyiv));
    }

    [Fact]
    public void Days_are_counted_in_the_given_zone_not_in_utc()
    {
        // 23:30 local on the 21st is 21:30 UTC; "now" 00:30 local on the 22nd is 22:30 UTC on the 21st.
        var opened = new DateTimeOffset(2026, 11, 21, 21, 30, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 11, 21, 22, 30, 0, TimeSpan.Zero);

        Assert.Equal(RecentSessionAge.Yesterday, RecentSessionFilter.AgeOf(opened, now, Kyiv));
        Assert.Equal(RecentSessionAge.Today, RecentSessionFilter.AgeOf(opened, now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Groups_are_newest_first_skip_empty_buckets_and_sort_newest_first_inside()
    {
        var rows = new[]
        {
            new Row("Old", @"D:\a", Local(2025, 1, 1, 10, 0)),
            new Row("Morning", @"D:\b", Local(2026, 11, 22, 9, 0)),
            new Row("Afternoon", @"D:\c", Local(2026, 11, 22, 14, 0)),
            new Row("Monday", @"D:\d", Local(2026, 11, 17, 10, 0)),
        };

        var groups = Group(rows, query: null);

        Assert.Equal([RecentSessionAge.Today, RecentSessionAge.ThisWeek, RecentSessionAge.Older], groups.Select(g => g.Age));
        Assert.Equal(["Afternoon", "Morning"], groups[0].Items.Select(r => r.Name));
        Assert.Equal(["Today", "This week", "Older"], groups.Select(g => g.Title));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_search_shows_everything(string? query)
    {
        var rows = new[] { new Row("A", @"D:\a", Now), new Row("B", @"D:\b", Local(2026, 11, 1, 10, 0)) };

        Assert.Equal(2, Group(rows, query).Sum(g => g.Items.Count));
    }

    [Fact]
    public void Search_matches_name_or_folder_ignoring_case_and_outer_blanks()
    {
        var rows = new[]
        {
            new Row("Stability run", @"C:\Temp\k200d-stab-7f0e", Now),
            new Row("CameraTest1", @"D:\PhotoSessions", Now),
            new Row("Kodachrome slides", @"E:\Scans\Slides", Now),
        };

        Assert.Equal(["Stability run"], Group(rows, "STAB").SelectMany(g => g.Items).Select(r => r.Name));
        Assert.Equal(["CameraTest1"], Group(rows, "  photosessions ").SelectMany(g => g.Items).Select(r => r.Name));
        Assert.Equal(["Kodachrome slides"], Group(rows, "slides").SelectMany(g => g.Items).Select(r => r.Name));
        Assert.Empty(Group(rows, "nothing like this"));
    }

    [Fact]
    public void Select_all_takes_only_the_filtered_rows_and_never_the_open_session()
    {
        var rows = new[]
        {
            new Row("Stability run", @"C:\Temp\k200d-stab-1", Now),
            new Row("Stability run", @"C:\Temp\k200d-stab-2", Local(2026, 10, 1, 10, 0)),
            new Row("Stability run (open)", @"C:\Temp\k200d-stab-3", Now, IsCurrent: true),
            new Row("Portraits", @"D:\Portraits", Now),
        };
        var visible = Group(rows, "stab");

        var toSelect = RecentSessionFilter.SelectableVisible(visible, r => !r.IsCurrent);

        Assert.Equal([@"C:\Temp\k200d-stab-1", @"C:\Temp\k200d-stab-2"], toSelect.Select(r => r.Path).Order());
        Assert.DoesNotContain(toSelect, r => r.Name == "Portraits");
    }

    [Fact]
    public void Select_all_state_is_checked_unchecked_or_mixed_over_the_visible_rows()
    {
        var a = new Row("A", @"D:\a", Now);
        var b = new Row("B", @"D:\b", Now);
        var hidden = new Row("Hidden", @"D:\x", Now) { IsSelected = false };
        var visible = Group([a, b, hidden], "D:\\a").Concat(Group([b], null)).ToList();

        bool? State() => RecentSessionFilter.SelectAllState(visible, r => true, r => r.IsSelected);

        Assert.False(State());
        a.IsSelected = true;
        Assert.Null(State());
        b.IsSelected = true;
        Assert.True(State());                                           // the unselected hidden row does not count
        Assert.False(RecentSessionFilter.SelectAllState(Group([], null), r => true, r => r.IsSelected));
    }
}
