using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using PayLink.Fees;

namespace PayLink.Api.Controllers;

public sealed record FixedFeeUpdateRequest(decimal Fee);

[Authorize(Roles = "Admin")]
[Route("api/v1/admin/fees")]
public sealed class FeeAdministrationController(
    IFeeConfigurationStore feeConfiguration) : ApiControllerBase
{
    [HttpPut("{billerServiceId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateFixedFee(
        Guid billerServiceId,
        [FromBody] FixedFeeUpdateRequest request,
        CancellationToken cancellationToken)
    {
        FeeConfigurationUpdateResult result =
            await feeConfiguration.UpdateFixedFeeAsync(
                billerServiceId,
                request.Fee,
                Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid actorAccountId)
                    ? actorAccountId
                    : null,
                cancellationToken);

        if (result.Succeeded)
        {
            return NoContent();
        }

        if (result.Error?.Contains("existing fee", StringComparison.OrdinalIgnoreCase) == true
            || result.Error?.Contains("fixed fee", StringComparison.OrdinalIgnoreCase) == true)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Fee rule not found",
                Detail = result.Error
            });
        }

        return BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Invalid fee",
            Detail = result.Error
        });
    }
}