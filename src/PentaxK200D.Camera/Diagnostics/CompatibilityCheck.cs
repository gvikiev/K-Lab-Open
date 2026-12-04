using System.Globalization;
using System.Text;
using PentaxK200D.Camera.Services;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Diagnostics;

public enum CheckOutcome
{
    Pass,

    /// <summary>Works, but worth fixing (little free space, …).</summary>
    Warn,

    /// <summary>Stops the app from working with the camera; the item says what to do.</summary>
    Fail,

    /// <summary>A fact for support, not judged.</summary>
    Info
}

/// <summary>One line of the compatibility report.</summary>
public sealed record CheckItem(string Name, CheckOutcome Outcome, string Detail, string? Advice = null);

/// <summary>
/// FR v1.0 FR-CON-08 (21 Nov 2026): the compatibility check's rules - each turns facts the app gathered into a pass, a warning
/// or a failure with what to do - and the report text. Pure: the app gathers the facts (one status read through the usual
/// camera path, file-system probes), nothing here touches a device. The camera rules use the same message prefixes as
/// <see cref="CameraFailureClassifier"/> and <see cref="CameraErrorText"/>.
/// </summary>
public static class CompatibilityCheck
{
    private const long Mb = 1024L * 1024;

    public static CheckItem Windows(Version osVersion, bool is64BitOs)
    {
        ArgumentNullException.ThrowIfNull(osVersion);
        var name = osVersion.Build >= 22000 ? "Windows 11" : osVersion.Major >= 10 ? "Windows 10" : $"Windows {osVersion.Major}.{osVersion.Minor}";
        var detail = string.Create(CultureInfo.InvariantCulture, $"{name} ({osVersion}), {(is64BitOs ? "64-bit" : "32-bit")}");
        if (osVersion.Major < 10)
        {
            return new CheckItem("Windows", CheckOutcome.Fail, detail, "The app needs Windows 10 or 11.");
        }

        return is64BitOs
            ? new CheckItem("Windows", CheckOutcome.Pass, detail)
            : new CheckItem("Windows", CheckOutcome.Fail, detail, "The app is built for 64-bit Windows.");
    }

    /// <summary>The status read of the check (or the error it threw) as a camera verdict with an action.</summary>
    public static CheckItem Camera(CameraStatus? status, string? error)
    {
        if (status is { IsConnected: true })
        {
            var parts = new[] { status.CameraModel ?? "model not recognised", status.FirmwareVersion is { } fw ? "firmware " + fw : null, status.ExposureMode is { } mode ? "mode " + mode : null };
            return new CheckItem("Camera", CheckOutcome.Pass, "Answers: " + string.Join(", ", parts.Where(p => p is not null)));
        }

        var message = error ?? status?.RawText ?? string.Empty;
        if (message.StartsWith("Access denied to the camera", StringComparison.OrdinalIgnoreCase))
        {
            return new CheckItem("Camera", CheckOutcome.Fail, "Windows refused access to the camera.",
                "Answer Yes when Windows asks about the camera helper (Refresh asks again). If no prompt appears, close other programs that use the camera's drive.");
        }

        if (message.StartsWith("The camera's drive is in use", StringComparison.OrdinalIgnoreCase))
        {
            return new CheckItem("Camera", CheckOutcome.Fail, "Another program holds the camera's drive.",
                "Close Explorer windows, photo importers or backup tools that show the camera's drive, then run the check again.");
        }

        if (message.StartsWith("No Pentax camera found", StringComparison.OrdinalIgnoreCase) || message.Length == 0)
        {
            return new CheckItem("Camera", CheckOutcome.Fail, "No Pentax camera was found.",
                "Switch the camera on, connect it with a USB cable (directly, not through a hub if possible), and set Set-up -> USB Connection to [PC] (Mass Storage), not PTP. Then run the check again.");
        }

        return CameraFailureClassifier.Classify(message) == CameraFailureKind.LinkLost
            ? new CheckItem("Camera", CheckOutcome.Fail, "The camera stopped answering over USB.", "Check the cable at both ends and the batteries, then run the check again.")
            : new CheckItem("Camera", CheckOutcome.Warn, "The camera answered with a problem: " + CameraErrorText.ForPhotographer(message), "Close the camera's menu or playback and run the check again.");
    }

    /// <summary>A folder the app writes to: present, writable, room for frames (500 MB is a warning, as a RAW session fills it fast).</summary>
    public static CheckItem Folder(string name, string? path, bool exists, bool writable, long? freeBytes)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new CheckItem(name, CheckOutcome.Info, "not set");
        }

        if (!exists)
        {
            return new CheckItem(name, CheckOutcome.Fail, $"{path} does not exist.", "Choose an existing folder (is the drive connected?).");
        }

        if (!writable)
        {
            return new CheckItem(name, CheckOutcome.Fail, $"{path} cannot be written.", "Choose a folder you can write to, outside Program Files and system folders.");
        }

        var space = freeBytes is { } free ? string.Create(CultureInfo.InvariantCulture, $", {free / (double)(1024 * Mb):0.0} GB free") : ", free space unknown (network folder?)";
        return freeBytes is { } f && f < 500 * Mb
            ? new CheckItem(name, CheckOutcome.Warn, path + space, "Free some space: a RAW session needs about 20 MB per frame.")
            : new CheckItem(name, CheckOutcome.Pass, path + space);
    }

    public static string Report(IReadOnlyList<CheckItem> items, DateTimeOffset at, string appVersion)
    {
        ArgumentNullException.ThrowIfNull(items);
        var problems = items.Count(i => i.Outcome == CheckOutcome.Fail);
        var warnings = items.Count(i => i.Outcome == CheckOutcome.Warn);
        var text = new StringBuilder();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"K-Lab {appVersion} - compatibility check, {at:yyyy-MM-dd HH:mm:ss zzz}"));
        text.AppendLine(problems == 0 && warnings == 0
            ? "Everything needed is in place."
            : string.Create(CultureInfo.InvariantCulture, $"{problems} problem{(problems == 1 ? string.Empty : "s")}, {warnings} warning{(warnings == 1 ? string.Empty : "s")}."));
        text.AppendLine();
        foreach (var item in items)
        {
            var tag = item.Outcome switch { CheckOutcome.Pass => "PASS", CheckOutcome.Warn => "WARN", CheckOutcome.Fail => "FAIL", _ => "INFO" };
            text.Append('[').Append(tag).Append("] ").Append(item.Name).Append(": ").AppendLine(item.Detail);
            if (!string.IsNullOrWhiteSpace(item.Advice))
            {
                text.Append("       -> ").AppendLine(item.Advice);
            }
        }

        return text.ToString();
    }
}
