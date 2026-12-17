// using Microsoft.AspNetCore.Authorization;
// using Microsoft.AspNetCore.Mvc;

// using PayLink.Fees;

// namespace PayLink.Api.Controllers;

// [ApiController]
// [Route("api/admin")]
// [Authorize(Roles = "Admin")]
// public class FeeAdminController(FeeAdminService admin, IFeeStore store) : ControllerBase
// {
//     private string Actor => User.Identity?.Name ?? "unknown-admin";

//     [HttpGet("fee-rules")]
//     public async Task<IReadOnlyList<FeeRule>> ListRules(CancellationToken cancellationToken) =>
//         await store.ListActiveRulesAsync(cancellationToken);

//     [HttpPut("fee-rules/{billerServiceId:guid}")]
//     public async Task<ActionResult<FeeRule>> SaveRule(
//         Guid billerServiceId, FeeRuleInput input, CancellationToken cancellationToken)
//     {
//         try
//         {
//             var result = await admin.SaveRuleAsync(billerServiceId, input, Actor, cancellationToken);
//             return result.Succeeded ? result.Value! : Invalid(result.Errors);
//         }
//         catch (FeeConflictException ex)
//         {
//             return Conflict(new ProblemDetails { Title = ex.Message, Status = StatusCodes.Status409Conflict });
//         }
//     }

//     [HttpGet("promotions")]
//     public async Task<IReadOnlyList<Promotion>> ListPromotions(
//         [FromQuery] Guid? billerServiceId, CancellationToken cancellationToken) =>
//         await store.ListActivePromotionsAsync(billerServiceId, cancellationToken);

//     [HttpPost("promotions")]
//     public async Task<ActionResult<Promotion>> AddPromotion(PromotionInput input, CancellationToken cancellationToken)
//     {
//         var result = await admin.AddPromotionAsync(input, Actor, cancellationToken);
//         return result.Succeeded ? StatusCode(StatusCodes.Status201Created, result.Value) : Invalid(result.Errors);
//     }

//     [HttpDelete("promotions/{id:guid}")]
//     public async Task<IActionResult> EndPromotion(Guid id, CancellationToken cancellationToken) =>
//         await admin.EndPromotionAsync(id, Actor, cancellationToken) ? NoContent() : NotFound();

//     [HttpGet("fee-audit")]
//     public async Task<IReadOnlyList<FeeAuditEntry>> Audit(CancellationToken cancellationToken) =>
//         await store.ListAuditAsync(100, cancellationToken);

//     [HttpGet("agents/{agentAccountId:guid}/commissions")]
//     public async Task<IReadOnlyList<Commission>> Commissions(Guid agentAccountId, CancellationToken cancellationToken) =>
//         await store.ListCommissionsAsync(agentAccountId, cancellationToken);

//     private ActionResult Invalid(IReadOnlyList<string> errors)
//     {
//         foreach (var error in errors) ModelState.AddModelError("request", error);
//         return ValidationProblem(ModelState);
//     }
// }