using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using PayLink.Api.Common;
using PayLink.Fraud;

namespace PayLink.Api.Controllers.Fraud;

[ApiController]
[Authorize(Roles = "Admin,Support")]
[Route("api/v1/accounts/{accountId:guid}/fraud-status")]
public class FraudStatusController : ControllerBase
{
    private readonly IFraudStatusQuery _status;
    public FraudStatusController(IFraudStatusQuery status) => _status = status;

    /// <summary>Is the account blocked or in a velocity block, and how much of the daily limit is used.</summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid accountId, CancellationToken ct)
    {
        var result = await _status.GetAsync(accountId, ct);
        return result.IsSuccess ? Ok(result.Value) : result.ToProblem(this);
    }
}