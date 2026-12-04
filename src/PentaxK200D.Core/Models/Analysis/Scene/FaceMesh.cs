namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Vision features, stage 1 (docs/superpowers/specs/2026-11-27-vision-features-design.md): what the face landmark model added to a
/// detected face. Only the points the app measures are kept (<see cref="FaceMeshPoints.Kept"/>), in native-frame fractions like
/// every detection; <see cref="Blendshapes"/> are the 52 expression scores 0-1 (<see cref="FaceBlendshapes"/>), null without the
/// expression model. An additive field of <see cref="DetectedRegion"/>.
/// </summary>
public sealed record FaceMesh(float Presence, IReadOnlyList<NativePoint> Points, float[]? Blendshapes = null)
{
    /// <summary>Points over the face with the direction each piece of surface turns to, for reading the light; null from older
    /// passes.</summary>
    public FaceSurface? Surface { get; init; }

    /// <summary>The kept point with the landmark model's index <paramref name="meshIndex"/>; null when it was not kept.</summary>
    public NativePoint? Point(int meshIndex)
    {
        var at = Array.IndexOf(FaceMeshPoints.Kept, meshIndex);
        return at >= 0 && at < Points.Count ? Points[at] : null;
    }

    /// <summary>The score at <paramref name="index"/> of <see cref="FaceBlendshapes"/>; null without the expression model.</summary>
    public double? Blendshape(int index) => Blendshapes is { } scores && index >= 0 && index < scores.Length ? scores[index] : null;
}

/// <summary>
/// Vision features: samples of the face's shape. <see cref="Normals"/> holds two values per point - how far the surface there turns
/// towards the right of the upright face (as seen) and upwards, each -1..1; the rest of the unit normal points at the camera.
/// </summary>
public sealed record FaceSurface(IReadOnlyList<NativePoint> Points, float[] Normals);

/// <summary>The landmark model's indices the app uses (MediaPipe face mesh, 478 points). "Right" and "left" are the subject's own.</summary>
public static class FaceMeshPoints
{
    public const int RightEyeOuter = 33;
    public const int RightEyeInner = 133;
    public const int RightEyeTop = 159;
    public const int RightBrow = 105;
    public const int LeftEyeInner = 362;
    public const int LeftEyeOuter = 263;
    public const int LeftEyeTop = 386;
    public const int LeftBrow = 334;
    public const int Forehead = 151;
    public const int Chin = 152;
    public const int NoseTip = 1;
    public const int RightCheek = 50;
    public const int LeftCheek = 280;
    public const int MouthRight = 61;
    public const int MouthLeft = 291;

    /// <summary>The order of <see cref="FaceMesh.Points"/>.</summary>
    public static readonly int[] Kept =
    [
        RightEyeOuter, RightEyeInner, RightEyeTop, RightBrow, LeftEyeInner, LeftEyeOuter, LeftEyeTop, LeftBrow,
        Forehead, Chin, NoseTip, RightCheek, LeftCheek, MouthRight, MouthLeft,
    ];
}

/// <summary>Indices into the 52 expression scores (MediaPipe's order, face_blendshapes_graph.cc).</summary>
public static class FaceBlendshapes
{
    public const int Count = 52;
    public const int EyeBlinkLeft = 9;
    public const int EyeBlinkRight = 10;
    public const int JawOpen = 25;
    public const int MouthSmileLeft = 44;
    public const int MouthSmileRight = 45;
}
