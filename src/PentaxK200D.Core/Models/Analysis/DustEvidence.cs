namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// ONNX plan v7 M5 / T5.4 (metrics 2.13): one candidate dust spot in one frame - a small, round, slightly darker patch on a smooth area,
/// in the camera's <b>native</b> sensor frame (dust sits on the sensor, so the native frame is where it stays put whatever the
/// orientation of the shot).
/// </summary>
/// <param name="X">Centre, fraction of the native width.</param>
/// <param name="Y">Centre, fraction of the native height.</param>
/// <param name="Radius">Radius, fraction of the native width.</param>
/// <param name="Contrast">Peak darkening against the surrounding area, 0-1 (0.05 = 5 % darker).</param>
public sealed record DustSpotCandidate(double X, double Y, double Radius, double Contrast);

/// <summary>
/// ONNX plan v7 M5 / T5.4 (metrics 2.13): what one frame can say about sensor dust. One frame never proves dust - a dark speck may be a
/// bird or a mark on a wall - so the frame only records its candidates, where a spot could have been seen at all, and a coarse picture
/// of the scene; <c>DustMapBuilder</c> decides across a session's frames.
/// </summary>
public sealed record DustEvidence
{
    /// <summary>Size of the <see cref="Searchable"/> grid over the native frame.</summary>
    public required int GridColumns { get; init; }

    public required int GridRows { get; init; }

    /// <summary>One byte per cell, row-major, native frame: 1 where the frame is smooth and mid-toned enough that a dust spot would show,
    /// 0 elsewhere (texture, deep shadow, clipped highlight).</summary>
    public required byte[] Searchable { get; init; }

    /// <summary>The candidate spots, strongest first (at most a few hundred).</summary>
    public IReadOnlyList<DustSpotCandidate> Candidates { get; init; } = [];

    /// <summary>8 x 8 mean brightness of the native frame (64 bytes): two frames with nearly the same signature show the same scene,
    /// and a speck that stays put in the same scene may be part of it.</summary>
    public required byte[] SceneSignature { get; init; }

    /// <summary>Native height / width, to measure distances on the sensor in one unit.</summary>
    public required double Aspect { get; init; }

    /// <summary>The recorded f-number (EXIF), copied here so a session can pick its stopped-down frames without the rest of the result;
    /// null when the file does not record one (a manual lens) - such a frame is not used.</summary>
    public double? FNumber { get; init; }

    /// <summary>Share of the frame where a spot would show (cells of <see cref="Searchable"/> set).</summary>
    public double SearchableShare => Searchable.Length == 0 ? 0 : Searchable.Count(b => b != 0) / (double)Searchable.Length;
}

/// <summary>Whether a session has enough frames to say anything about sensor dust.</summary>
public enum DustMapStatus
{
    /// <summary>Fewer than the minimum number of stopped-down frames - nothing is claimed either way.</summary>
    NotEnoughFrames,

    /// <summary>Enough frames; <see cref="DustMap.Spots"/> holds the confirmed spots, possibly none.</summary>
    Evaluated
}

/// <summary>A spot seen in the same place on the sensor across the session's stopped-down frames of different scenes.</summary>
/// <param name="X">Centre, fraction of the native width.</param>
/// <param name="Y">Centre, fraction of the native height.</param>
/// <param name="Radius">Mean radius, fraction of the native width.</param>
/// <param name="Contrast">Mean darkening, 0-1.</param>
/// <param name="Hits">Frames that showed it.</param>
/// <param name="Opportunities">Frames that could have shown it (stopped down, smooth there).</param>
/// <param name="Scenes">Different scenes among the frames that showed it.</param>
public sealed record DustSpot(double X, double Y, double Radius, double Contrast, int Hits, int Opportunities, int Scenes)
{
    public double Persistence => Opportunities == 0 ? 0 : (double)Hits / Opportunities;
}

/// <summary>ONNX plan v7 M5 / T5.4: the session's sensor-dust map (native sensor frame).</summary>
public sealed record DustMap
{
    public required DustMapStatus Status { get; init; }

    /// <summary>Stopped-down frames (f/<c>MinimumFNumber</c> or smaller aperture) the map was built from.</summary>
    public required int EligibleFrames { get; init; }

    /// <summary>All frames with dust evidence, eligible or not.</summary>
    public required int FramesWithEvidence { get; init; }

    public IReadOnlyList<DustSpot> Spots { get; init; } = [];

    /// <summary>One line for the photographer.</summary>
    public required string Summary { get; init; }
}
