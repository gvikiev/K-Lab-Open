using PentaxK200D.Camera.Services;

namespace PentaxK200D.Camera.Tests;

/// <summary>FR v1.0 FR-DIA-03 (21 Nov 2026): the popup says what happened and what to do; SCSI status bytes, sense data and
/// Win32 numbers stay in the log.</summary>
public sealed class CameraErrorTextTests
{
    [Theory]
    [InlineData("SCSI pass-through failed (Win32 error 31). This usually means the process isn't running with administrator rights, or the camera was disconnected.")]
    [InlineData("SCSI command failed with status 0x02 (sense: 700006000000000A00000000290000000000).")]
    [InlineData("Short SCSI transfer: 12 of 16 bytes.")]
    public void A_transport_failure_becomes_a_check_the_cable_message(string raw)
    {
        var text = CameraErrorText.ForPhotographer(raw);

        Assert.Contains("USB", text, StringComparison.Ordinal);
        Assert.Contains("cable", text, StringComparison.Ordinal);
        AssertNoCodes(text);
    }

    [Theory]
    [InlineData("Camera rejected the command: Busy (S1=0x82).")]
    [InlineData("Camera rejected command Set ISO: S1=0x81.")]
    public void A_status_byte_refusal_becomes_a_camera_is_busy_message(string raw)
    {
        var text = CameraErrorText.ForPhotographer(raw);

        Assert.Contains("refused", text, StringComparison.Ordinal);
        AssertNoCodes(text);
    }

    [Theory]
    [InlineData("Camera rejected command Set ISO: S1=0x81.")]
    [InlineData("Camera rejected command set shutter speed: S1=0x83.")]
    public void A_refused_setting_says_the_value_may_not_be_allowed_at_this_dial_position(string raw)
    {
        // Review 22 Nov 2026: Apply refusals got the "camera is busy" text only, while a value the dial position or the lens
        // does not allow is just as likely.
        var text = CameraErrorText.ForPhotographer(raw);

        Assert.Contains("refused the setting", text, StringComparison.Ordinal);
        Assert.Contains("mode dial", text, StringComparison.Ordinal);
        Assert.Contains("lens", text, StringComparison.Ordinal);
        AssertNoCodes(text);
    }

    // Field run 1 Dec 2026: S1=0x82 on the autofocus half-press after ~2 s of searching, five times, then focus in 0.3 s - "no focus", not "busy".
    [Fact]
    public void A_refused_autofocus_press_says_the_camera_could_not_focus_not_that_it_is_busy()
    {
        var raw = "Camera rejected command [10 05] (Shutter): S1=0x82. " + CameraErrorText.AutofocusPressMarker;

        var text = CameraErrorText.ForPhotographer(raw);

        Assert.Contains("did not focus", text, StringComparison.Ordinal);
        Assert.DoesNotContain("busy", text, StringComparison.Ordinal);
        AssertNoCodes(text);
        // The classifier still reads it as a refusal (the message starts with "Camera rejected command").
        Assert.Equal(CameraFailureKind.Refused, CameraFailureClassifier.Classify(raw));
    }

    [Fact]
    public void A_refused_shot_keeps_the_camera_is_busy_message()
    {
        Assert.Equal(CameraErrorText.RefusedText, CameraErrorText.ForPhotographer("Camera rejected the command: Busy (S1=0x82)."));
    }

    [Fact]
    public void Access_denied_points_at_the_camera_helpers_prompt_not_at_running_the_app_as_administrator()
    {
        var text = CameraErrorText.ForPhotographer(
            "Access denied to the camera (Windows error 5). Run K-Lab as Administrator - SCSI pass-through requires elevation.");

        Assert.Contains("camera helper", text, StringComparison.Ordinal);
        AssertNoCodes(text);
    }

    [Theory]
    [InlineData("No Pentax camera found. Check that it's connected, powered on, and set to USB Connection = PC (Mass Storage) in the camera's Set-up menu - not PTP.")]
    [InlineData("Shutter fired, but no new buffer became occupied (camera may have rejected the shot).")]
    [InlineData("Invalid ISO '12' (expected 100-3200).")]
    public void A_message_already_written_for_people_is_shown_as_it_is(string raw) =>
        Assert.Equal(raw, CameraErrorText.ForPhotographer(raw));

    [Fact]
    public void A_mapped_message_keeps_the_original_service_prefix_out_and_mentions_the_log() =>
        Assert.Contains("Log page", CameraErrorText.ForPhotographer("SCSI command failed with status 0x02 (sense: 00)."), StringComparison.Ordinal);

    private static void AssertNoCodes(string text)
    {
        Assert.DoesNotContain("0x", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("S1=", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Win32", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SCSI", text, StringComparison.Ordinal);
    }
}
