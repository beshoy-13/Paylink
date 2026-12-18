using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

using PayLink.Payments;

namespace PayLink.Api.Infrastructure;

internal sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is IdempotencyConflictException conflict)
        {
            logger.LogInformation(conflict, "Idempotency conflict for account {AccountId}", conflict.AccountId);
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Idempotency conflict",
                    Detail = conflict.Message
                },
                ct);
            return true;
        }

        logger.LogError(exception, "Unhandled exception");
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(
            new ProblemDetails { Status = 500, Title = "Unexpected error", Detail = exception.ToString() } , ct);
        return true;
    }
}