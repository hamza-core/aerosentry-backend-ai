namespace AeroSentry.Api.Services;

// The numbers of face enrolment and face recognition. Each one can be changed in appsettings.json under "Face".
public class FaceSettings
{
    private readonly IConfiguration _config;

    public FaceSettings(IConfiguration config)
    {
        _config = config;
    }

    // How alike two faces must be to count as the same enrolled person (0 to 1). From the learning scripts: 0.45 was the
    // value of the multi-face script. Different people scored 0.00 to 0.25 against each other and the same person 0.43 to
    // 0.86 on the project's own photos. A security list should rather miss a weak photo than let a stranger in.
    public double MatchThreshold
    {
        get { return _config.GetValue<double>("Face:MatchThreshold", 0.45); }
    }

    // The enrolment script needed a face wider than 100 px.
    public int MinEnrollFaceWidth
    {
        get { return _config.GetValue<int>("Face:MinEnrollFaceWidth", 100); }
    }

    // The pictures of one enrolment must look like one person: how alike each pair of them must be.
    public double MinPhotoSimilarity
    {
        get { return _config.GetValue<double>("Face:MinPhotoSimilarity", 0.30); }
    }

    // On an alarm, a face smaller than this is ignored: a tiny face gives unreliable numbers.
    public int MinRecognizeFaceWidth
    {
        get { return _config.GetValue<int>("Face:MinRecognizeFaceWidth", 60); }
    }

    // A person is only cleared when the same enrolled person matched in at least this many different frames.
    public int MinMatchingFrames
    {
        get { return _config.GetValue<int>("Face:MinMatchingFrames", 2); }
    }

    // Camera frames have small faces: look harder than the default 640.
    public int SurveillanceDetSize
    {
        get { return _config.GetValue<int>("Face:SurveillanceDetSize", 960); }
    }
}
