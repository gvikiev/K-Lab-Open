namespace PentaxK200D.Core.Models.Sessions;

/// <summary>
/// photo-sessions stage 5 (design §7, D8): the photographer's own mark on one frame of a session - a star rating and/or
/// "reject". Stored in the session's <c>.k200d\marks.json</c>, never in the photo file itself.
/// </summary>
/// <param name="RelativePath">Path of the frame's master file relative to the session folder (e.g. <c>IMGP0001.PEF</c>
/// or <c>_test\test_20261118_101500.jpg</c>).</param>
/// <param name="Rating">0 (no rating) to 5 stars.</param>
/// <param name="IsRejected">Marked as a reject ("brak").</param>
/// <param name="Label">FR v1.0 FR-SES-04 (21 Nov 2026): a colour label, as in most catalogues.</param>
public sealed record FrameMark(string RelativePath, int Rating, bool IsRejected, ColorLabel Label = ColorLabel.None)
{
    public const int MaxRating = 5;

    /// <summary>A mark that says nothing (no stars, not rejected, no colour) - such entries are not stored.</summary>
    public bool IsEmpty => Rating <= 0 && !IsRejected && Label == ColorLabel.None;
}

/// <summary>FR v1.0 FR-SES-04 (21 Nov 2026): the colour labels, with the keys most catalogues use (6 red .. 9 blue).</summary>
public enum ColorLabel
{
    None,
    Red,
    Yellow,
    Green,
    Blue,
    Purple
}
