namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Vision features stage 4: the body points of the person with the main face (MediaPipe Pose, 33 points, in its order) in
/// native-frame fractions - a point may lie outside the frame. <see cref="Visibility"/> is the model's 0-1 estimate that a point is
/// seen. An additive field of <see cref="DetectedRegion"/>.
/// </summary>
public sealed record BodyPose(float Presence, IReadOnlyList<NativePoint> Points, float[] Visibility)
{
    public const int Count = 33;

    public const int Nose = 0;
    public const int LeftShoulder = 11;
    public const int RightShoulder = 12;
    public const int LeftElbow = 13;
    public const int RightElbow = 14;
    public const int LeftWrist = 15;
    public const int RightWrist = 16;
    public const int LeftHip = 23;
    public const int RightHip = 24;
    public const int LeftKnee = 25;
    public const int RightKnee = 26;
    public const int LeftAnkle = 27;
    public const int RightAnkle = 28;

    /// <summary>Wrists and the three knuckles of each hand.</summary>
    public static readonly int[] Hands = [15, 16, 17, 18, 19, 20, 21, 22];

    /// <summary>Shoulders, elbows, wrists, hips, knees, ankles.</summary>
    public static readonly int[] MainJoints = [11, 12, 13, 14, 15, 16, 23, 24, 25, 26, 27, 28];

    public bool Has(int index) => index >= 0 && index < Points.Count && index < Visibility.Length;
}

/// <summary>Vision features stage 4: facts about the pose of the person with the main face.</summary>
public sealed record PoseMeasurement
{
    /// <summary>Share of the twelve main joints seen inside the frame.</summary>
    public double Completeness { get; init; }

    /// <summary>The shoulder line in the native frame, degrees from +x towards +y (right shoulder to left, in pixels); null unless
    /// both shoulders are seen.</summary>
    public double? ShoulderDegrees { get; init; }

    /// <summary>The nearest seen hand point to the face's centre, in face heights; null when no hand is seen.</summary>
    public double? HandToFace { get; init; }

    /// <summary>Elbows, wrists, hips, knees and ankles lying on a frame edge - the frame cuts the body at a joint.</summary>
    public int JointsAtEdge { get; init; }

    public MetricConfidence Confidence { get; init; }
}
