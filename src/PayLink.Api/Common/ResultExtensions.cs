using Microsoft.AspNetCore.Mvc;

using PayLink.SharedKernel;

namespace PayLink.Api.Common;

public static class ResultExtensions
{
    public static IActionResult ToProblem(this Result result, ControllerBase controller)
    {
        var status = result.Error.Code switch
        {
            "account.not_found" => StatusCodes.Status404NotFound,
            "auth.invalid_credentials" => StatusCodes.Status401Unauthorized,
            "account.blocked" => StatusCodes.Status403Forbidden,
            "account.duplicate" => StatusCodes.Status409Conflict,
            "account.role_not_allowed" => StatusCodes.Status400BadRequest,
            "topup.self_not_allowed" => StatusCodes.Status403Forbidden,        // NEW
            "agent.invalid" => StatusCodes.Status403Forbidden,        // NEW
            "agent.insufficient_funds" => StatusCodes.Status422UnprocessableEntity, // NEW
            "wallet.concurrency_conflict" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
        };

        return controller.Problem(
            title: result.Error.Code,
            detail: result.Error.Message,
            statusCode: status);
    }
}