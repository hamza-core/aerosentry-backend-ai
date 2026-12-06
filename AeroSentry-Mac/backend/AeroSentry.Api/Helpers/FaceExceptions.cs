namespace AeroSentry.Api.Helpers;

// The errors FaceClient throws.
public class FaceException : Exception
{
    public FaceException(string message, Exception? inner = null) : base(message, inner) { }
}

// The face service is not running, did not answer in time, or its model is still loading (-> 503).
public class FaceUnavailableException : FaceException
{
    public FaceUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}

// The face service could not read the upload as a picture (-> 400).
public class FaceRejectedException : FaceException
{
    public FaceRejectedException(string message) : base(message) { }
}
