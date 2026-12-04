namespace PentaxK200D.Core.Models;

/// <summary>What became of one setting the app sent, or meant to send (capture-process redesign, stage D). The K200D answers
/// S1 = OK to writes it then ignores (field run 21 Nov 2026), so only the status read afterwards says what happened.</summary>
public enum SettingOutcomeKind
{
    /// <summary>The status reports the value that was sent.</summary>
    Applied,

    /// <summary>The camera kept a nearby value of its own grid (EV +0.3 written, +0.5 stored - TRACE).</summary>
    Rounded,

    /// <summary>Sent and taken with S1 = OK, but the status still reports something else (the dial's mode decides it).</summary>
    Ignored,

    /// <summary>The camera answered the write with a refusal (S1 = 0x81-0x83).</summary>
    Refused,

    /// <summary>Not sent at all: the camera's current state does not let the app set it (the reason says why).</summary>
    Skipped
}

/// <param name="Field">"Shutter", "ISO", "EV", ... - the UI's own words.</param>
/// <param name="Sent">The value the photographer asked for.</param>
/// <param name="Reported">What the status reports afterwards; null when it carries no such value.</param>
/// <param name="Reason">For <see cref="SettingOutcomeKind.Skipped"/>/<see cref="SettingOutcomeKind.Ignored"/>: why.</param>
public sealed record SettingOutcome(string Field, string Sent, string? Reported, SettingOutcomeKind Kind, string? Reason = null)
{
    /// <summary>True for the outcomes worth telling the photographer about (everything but a plain success).</summary>
    public bool IsNotable => Kind != SettingOutcomeKind.Applied;

    /// <summary>"EV +0.3 → +0.5 (rounded to the camera's step)", "Shutter 1/125: not sent - ...".</summary>
    public string Describe() => Kind switch
    {
        SettingOutcomeKind.Applied => $"{Field} {Sent}",
        SettingOutcomeKind.Rounded => $"{Field} {Sent} → {Reported} (rounded to the camera's step)",
        SettingOutcomeKind.Ignored => $"{Field}: sent {Sent}, the camera reports {Reported ?? "no change"}" + (Reason is null ? "." : $" - {Reason}"),
        SettingOutcomeKind.Refused => $"{Field} {Sent}: refused by the camera" + (Reason is null ? "." : $" ({Reason})."),
        _ => $"{Field} {Sent}: not sent" + (Reason is null ? "." : $" - {Reason}")
    };
}
