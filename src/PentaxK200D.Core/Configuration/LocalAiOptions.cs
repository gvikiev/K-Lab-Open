namespace PentaxK200D.Core.Configuration;

/// <summary>The profile the photographer picked in Settings → Local AI analysis (ONNX ADR-12 item 2).</summary>
public enum LocalAiProfileChoice
{
    /// <summary>Chosen from the machine's measured capability.</summary>
    Auto,
    Light,
    Standard,
    Maximum
}

/// <summary>
/// ONNX plan v7 F-6: the local AI analysis settings, kept in their own file (<c>%AppData%\PentaxK200D\analysis-ai.json</c>) rather
/// than in the camera's <see cref="CameraConnectionOptions"/>. Without models nothing runs whatever these say (the scene phase
/// reports NotConfigured, silently).
/// </summary>
public sealed record LocalAiOptions
{
    public static LocalAiOptions Default { get; } = new();

    /// <summary>Master switch for the scene phase. Off until the photographer turns it on in Settings (FR v1.0 NFR-05,
    /// 21 Nov 2026: AI functions are opt-in).</summary>
    public bool Enabled { get; init; }

    public LocalAiProfileChoice Profile { get; init; } = LocalAiProfileChoice.Auto;

    /// <summary>Folder with <c>models.json</c> and the model files; null = <c>models\</c> next to the app.</summary>
    public string? ModelsFolder { get; init; }

    /// <summary>Also analyse strip frames in the background (only honoured by profiles that allow it).</summary>
    public bool BackgroundPass { get; init; } = true;
}
