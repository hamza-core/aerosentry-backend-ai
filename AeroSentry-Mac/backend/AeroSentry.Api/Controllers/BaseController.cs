using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

// What most controllers share: you must be signed in, and who is calling.
// A controller action only calls a service and returns what it gets. When something is wrong, the SERVICE throws
// ApiException (see Helpers/ApiException.cs), which becomes the error reply.
[ApiController]
[Authorize]   // any signed-in user; actions that change data add Roles = "Admin"
public abstract class BaseController : ControllerBase
{
    // The id and role of the signed-in user, read from the checked login token.
    protected Guid CallerId
    {
        get { return Guid.Parse(User.FindFirstValue("sub")!); }
    }

    protected string CallerRole
    {
        get { return User.FindFirstValue("role")!; }
    }
}
