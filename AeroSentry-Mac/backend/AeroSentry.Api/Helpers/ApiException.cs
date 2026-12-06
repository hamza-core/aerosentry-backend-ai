namespace AeroSentry.Api.Helpers;

// How a service says "this request cannot be done": it throws this with the HTTP status code and a message.
//     throw new ApiException(404, "Wall not found");
// ApiExceptionFilter turns it into the error reply, so controllers and return types stay simple.
//   400 = bad input   401 = not signed in   403 = not allowed   404 = not found   409 = clash   503 = a service is down
public class ApiException : Exception
{
    public int StatusCode { get; }

    public ApiException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }
}
