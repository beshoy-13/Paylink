using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace PayLink.Api.Controllers;

[Authorize(Roles = "Support,Admin")]
[Route("api/v1/reconciliation")]
public sealed class ReconciliationController : ApiControllerBase
{
    [HttpPost("upload")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public ActionResult Upload(
        [FromForm] IFormFile file,
        [FromForm] Guid billerId,
        [FromForm] DateOnly settlementDate)
    {
        return Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Reconciliation unavailable",
            detail: "No production payment reconciliation port and report store are registered. No file was processed or payment state changed.");
    }

    [HttpGet("{runId:guid}")]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public ActionResult GetRun(Guid runId) =>
        Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Reconciliation report storage unavailable",
            detail: "No reconciliation report store is registered.");

    [HttpGet("{runId:guid}/items")]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public ActionResult GetItems(
        Guid runId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50) =>
        Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Reconciliation report storage unavailable",
            detail: "No reconciliation report store is registered.");
}
