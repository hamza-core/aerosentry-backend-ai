using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace AeroSentry.Api.Helpers;

// Runs when a controller (or a service it called) throws. An ApiException becomes the same JSON error the API has
// always sent ("ProblemDetails": title and status). Every other exception is left alone (a real bug = 500).
public class ApiExceptionFilter : IExceptionFilter
{
    private readonly ProblemDetailsFactory _problems;

    public ApiExceptionFilter(ProblemDetailsFactory problems)
    {
        _problems = problems;
    }

    public void OnException(ExceptionContext context)
    {
        var error = context.Exception as ApiException;
        var sql = context.Exception as SqlException ?? context.Exception.InnerException as SqlException;
        if (error == null && sql != null)
        {
            error = sql.Number switch
            {
                51100 => new ApiException(400, sql.Message),
                51104 => new ApiException(404, sql.Message),
                51109 => new ApiException(409, sql.Message),
                _ => null
            };
        }
        if (error == null)
        {
            return;
        }

        var problem = _problems.CreateProblemDetails(context.HttpContext, statusCode: error.StatusCode, title: error.Message);
        context.Result = new ObjectResult(problem) { StatusCode = error.StatusCode };
        context.ExceptionHandled = true;
    }
}
