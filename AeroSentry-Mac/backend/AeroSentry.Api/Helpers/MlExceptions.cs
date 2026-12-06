namespace AeroSentry.Api.Helpers;

// The errors MlClient throws. DetectionService turns them into ApiException (400 or 503).
public class MlException : Exception
{
    public MlException(string message, Exception? inner = null) : base(message, inner) { }
}

// ML service not reachable, timed out, or its models are not loaded (-> 503).
public class MlUnavailableException : MlException
{
    public MlUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}

// ML service refused the input: bad JPEG or bad wall boundaries (-> 400).
public class MlRejectedException : MlException
{
    public MlRejectedException(string message) : base(message) { }
}

// ML service does not know this session id (it was restarted, or the session was stopped).
public class MlSessionNotFoundException : MlException
{
    public MlSessionNotFoundException() : base("ML session not found") { }
}
