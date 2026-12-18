using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using PayLink.Api.Contracts.Reconciliation;
using PayLink.Reconciliation;

namespace PayLink.Api.Controllers;

[Authorize(Roles = "Support,Admin")]
[Route("api/v1/reconciliation")]
public sealed class ReconciliationController : ApiControllerBase
{
    private readonly IReconciliation _reconciliation;

    public ReconciliationController(IReconciliation reconciliation)
    {
        _reconciliation = reconciliation;
    }

    [HttpPost("upload")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<ReconciliationUploadResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ReconciliationUploadResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ReconciliationUploadResponse>> Upload(
        [FromForm] IFormFile? file,
        [FromForm] Guid billerId,
        [FromForm] DateOnly? settlementDate,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Settlement file is required",
                detail: "Upload a non-empty settlement CSV file.");
        }

        if (billerId == Guid.Empty)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Biller id is required",
                detail: "Provide a valid biller id.");
        }

        using var reader = new StreamReader(file.OpenReadStream());
        string csvContent = await reader.ReadToEndAsync(cancellationToken);
        ReconciliationResult result = await _reconciliation.ReconcileAsync(
            new SettlementFileInput(billerId, file.FileName, csvContent, settlementDate),
            cancellationToken);

        if (!result.Succeeded)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Settlement file could not be processed",
                detail: result.Error);
        }

        if (result.File is null || result.Run is null)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Reconciliation result is incomplete",
                detail: "The file has already been recorded but its reconciliation run is unavailable.");
        }

        var response = new ReconciliationUploadResponse(
            result.File.Id,
            result.Run.Id,
            result.IsDuplicate,
            result.Run.Status.ToString(),
            result.Run.ReportReference,
            result.Items.Count,
            result.Items.Count(item => item.RequiresSupportReview));

        return result.IsDuplicate
            ? Ok(response)
            : CreatedAtAction(nameof(GetRun), new { runId = result.Run.Id }, response);
    }

    [HttpGet("{runId:guid}")]
    [ProducesResponseType<ReconciliationRunResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ReconciliationRunResponse>> GetRun(
        Guid runId,
        CancellationToken cancellationToken)
    {
        ReconciliationRun? run = await _reconciliation.FindRunAsync(runId, cancellationToken);
        return run is null
            ? NotFound()
            : Ok(new ReconciliationRunResponse(
                run.Id,
                run.SettlementFileId,
                run.BillerId,
                run.Status.ToString(),
                run.StartedAt,
                run.CompletedAt,
                run.ReportReference));
    }

    [HttpGet("{runId:guid}/items")]
    [ProducesResponseType<ReconciliationItemsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ReconciliationItemsResponse>> GetItems(
        Guid runId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        if (page < 1 || pageSize is < 1 or > 200)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid page",
                detail: "Page must be positive and pageSize must be between 1 and 200.");
        }

        if (await _reconciliation.FindRunAsync(runId, cancellationToken) is null)
        {
            return NotFound();
        }

        IReadOnlyList<ReconciliationItem> items =
            await _reconciliation.GetItemsAsync(runId, cancellationToken);
        long offset = (long)(page - 1) * pageSize;
        ReconciliationItemResponse[] pageItems = items
            .Skip((int)Math.Min(offset, int.MaxValue))
            .Take(pageSize)
            .Select(ToResponse)
            .ToArray();

        return Ok(new ReconciliationItemsResponse(runId, page, pageSize, items.Count, pageItems));
    }

    private static ReconciliationItemResponse ToResponse(ReconciliationItem item) =>
        new(
            item.Id,
            item.PaymentId,
            item.ExternalReference,
            item.InternalAmount?.Amount,
            item.ExternalAmount?.Amount,
            item.MatchStatus.ToString(),
            item.Difference?.Amount,
            item.RequiresSupportReview,
            item.Notes);
}