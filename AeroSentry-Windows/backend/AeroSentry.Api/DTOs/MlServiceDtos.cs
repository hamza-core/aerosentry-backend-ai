using System.Text.Json.Serialization;

namespace AeroSentry.Api.DTOs;

// ---- the parts of the ML JSON we use (names match the ML service exactly) ----
public class MlFrameResult
{
    [JsonPropertyName("frames_streamed")] public int FramesStreamed { get; set; }
    [JsonPropertyName("latest_probability")] public double LatestProbability { get; set; }
    [JsonPropertyName("alarm_active")] public bool AlarmActive { get; set; }
    [JsonPropertyName("alarm_raised")] public bool AlarmRaised { get; set; }
    [JsonPropertyName("people")] public List<MlPerson> People { get; set; } = new List<MlPerson>();
}

public class MlPerson
{
    [JsonPropertyName("track_id")] public int TrackId { get; set; }
    // [x1, y1, x2, y2], normalised 0-1
    [JsonPropertyName("box")] public double[] Box { get; set; } = Array.Empty<double>();
    [JsonPropertyName("confidence")] public double Confidence { get; set; }
    // The 17 body joints (COCO order: nose, eyes, ears, shoulders, elbows, wrists, hips, knees, ankles),
    // each [x, y, confidence] with x and y normalised 0-1.
    [JsonPropertyName("keypoints")] public List<double[]> Keypoints { get; set; } = new List<double[]>();
}

public class MlSummary
{
    [JsonPropertyName("frames_streamed")] public int FramesStreamed { get; set; }
    [JsonPropertyName("alarm_count")] public int AlarmCount { get; set; }
    [JsonPropertyName("max_probability")] public double MaxProbability { get; set; }
}
