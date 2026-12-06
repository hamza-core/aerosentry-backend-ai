namespace AeroSentry.Api.DTOs;

// Small data classes passed between the services (the apps never see them).

// A photo as it arrives from the app (also used to send a stored picture back).
public class PhotoUpload
{
    public byte[] Bytes { get; set; } = Array.Empty<byte>();
    public string ContentType { get; set; } = string.Empty;
}

// A person in a picture, as the wall model reports it: a track id (stays the same while the person is in view) and a box
// [x1, y1, x2, y2] as fractions of the picture.
public class TrackBox
{
    public int TrackId { get; set; }
    public double[] Box { get; set; } = Array.Empty<double>();
}

// One camera picture with the people the wall model found in it.
public class RecognitionFrame
{
    public byte[] Jpeg { get; set; } = Array.Empty<byte>();
    public List<TrackBox> People { get; set; } = new List<TrackBox>();
}

// Person = the trusted authorized person for the alarm's target (null if none). AllCleared = everyone at the wall is trusted.
public class AlarmRecognition
{
    public RecognizedPersonDto? Person { get; set; }
    public bool AllCleared { get; set; }
}

// A camera's still picture and its size.
public class CameraSnapshot
{
    public byte[] Image { get; set; } = Array.Empty<byte>();
    public int Width { get; set; }
    public int Height { get; set; }
}
