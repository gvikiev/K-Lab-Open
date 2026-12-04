using PentaxK200D.Core.Localization;

namespace PentaxK200D.Camera.Sessions;

/// <summary>Age bucket of a session in the start window's "Recent sessions" list, by the local calendar day it was
/// last opened. Declared newest first - the order the groups are shown in.</summary>
public enum RecentSessionAge
{
    /// <summary>Opened today (or, with a clock that went back, "in the future").</summary>
    Today,

    /// <summary>Opened on the previous calendar day.</summary>
    Yesterday,

    /// <summary>Opened 2 to 6 days ago - the rest of the last 7 days.</summary>
    ThisWeek,

    /// <summary>Opened 7 to 29 days ago - the rest of the last 30 days.</summary>
    ThisMonth,

    /// <summary>Opened 30 or more days ago.</summary>
    Older
}

/// <summary>One non-empty group of the list: its bucket and its items, newest first.</summary>
public sealed record RecentSessionGroup<T>(RecentSessionAge Age, IReadOnlyList<T> Items)
{
    public string Title => RecentSessionFilter.TitleOf(Age);
}

/// <summary>
/// Search, date groups and "Select all" for the start window's "Recent sessions" list (photo-sessions start window,
/// 22 Nov 2026). Kept out of WPF so the day boundaries and the filter are unit-tested; the App only binds the result.
/// Generic over the row type, with accessors, so the App's view-model rows are grouped as they are.
/// </summary>
public static class RecentSessionFilter
{
    public static string TitleOf(RecentSessionAge age) => age switch
    {
        RecentSessionAge.Today => Loc.T("Today"),
        RecentSessionAge.Yesterday => Loc.T("Yesterday"),
        RecentSessionAge.ThisWeek => Loc.T("This week"),
        RecentSessionAge.ThisMonth => Loc.T("This month"),
        _ => Loc.T("Older")
    };

    /// <summary>The bucket of <paramref name="lastOpened"/> seen from <paramref name="now"/>, both converted to
    /// <paramref name="zone"/> (the local zone in the app) and compared by calendar day, so 23:59 yesterday is
    /// "Yesterday" at 00:01 today.</summary>
    public static RecentSessionAge AgeOf(DateTimeOffset lastOpened, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var openedDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(lastOpened, zone).DateTime);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var daysAgo = today.DayNumber - openedDay.DayNumber;
        return daysAgo switch
        {
            <= 0 => RecentSessionAge.Today,
            1 => RecentSessionAge.Yesterday,
            < 7 => RecentSessionAge.ThisWeek,
            < 30 => RecentSessionAge.ThisMonth,
            _ => RecentSessionAge.Older
        };
    }

    /// <summary>True when <paramref name="query"/> is blank, or occurs (ignoring case) in the session's name or its
    /// folder path. Leading/trailing blanks of the query are ignored.</summary>
    public static bool Matches(string? name, string? path, string? query)
    {
        var q = query?.Trim();
        if (string.IsNullOrEmpty(q))
        {
            return true;
        }

        return (name?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
               || (path?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    /// <summary>The items matching <paramref name="query"/>, in date groups newest group first, newest item first
    /// inside each group. Empty groups are left out; ties keep their input order.</summary>
    public static IReadOnlyList<RecentSessionGroup<T>> Group<T>(
        IEnumerable<T> items,
        Func<T, string?> name,
        Func<T, string?> path,
        Func<T, DateTimeOffset> lastOpened,
        string? query,
        DateTimeOffset now,
        TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items
            .Where(item => Matches(name(item), path(item), query))
            .Select((item, index) => (item, index, opened: lastOpened(item)))
            .GroupBy(x => AgeOf(x.opened, now, zone))
            .OrderBy(g => g.Key)
            .Select(g => new RecentSessionGroup<T>(
                g.Key,
                g.OrderByDescending(x => x.opened).ThenBy(x => x.index).Select(x => x.item).ToList()))
            .ToList();
    }

    /// <summary>What "Select all" selects: every item shown after the filter that may be selected (the session open in
    /// the main window may not).</summary>
    public static IReadOnlyList<T> SelectableVisible<T>(IEnumerable<RecentSessionGroup<T>> groups, Func<T, bool> canSelect) =>
        groups.SelectMany(g => g.Items).Where(canSelect).ToList();

    /// <summary>State of the "Select all" box: true when every selectable shown item is selected, false when none is
    /// (or nothing is selectable), null when some are.</summary>
    public static bool? SelectAllState<T>(IEnumerable<RecentSessionGroup<T>> groups, Func<T, bool> canSelect, Func<T, bool> isSelected)
    {
        var selectable = SelectableVisible(groups, canSelect);
        var selected = selectable.Count(isSelected);
        return selected == 0 ? false : selected == selectable.Count ? true : null;
    }
}
