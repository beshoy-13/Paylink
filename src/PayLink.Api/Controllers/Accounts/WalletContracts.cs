// WalletContracts.cs
using System.ComponentModel.DataAnnotations;

namespace PayLink.Api.Controllers.Accounts;

// ---- requests (what the client sends) ----

public sealed record CardTopUpRequest(
    [Range(typeof(decimal), "0.01", "1000000")] decimal Amount,
    [Required, MinLength(1)] string CardToken);

public sealed record AgentCashTopUpRequest(
    [Range(typeof(decimal), "0.01", "1000000")] decimal Amount,
    [Required] Guid AgentId);

// ---- responses (what the API returns) ----

public sealed record BalanceResponse(decimal AvailableBalance, decimal HeldBalance);

public sealed record LedgerEntryResponse(
    Guid Id,
    string Type,
    decimal Amount,
    DateTimeOffset CreatedAtUtc,
    string? Description);

public sealed record TopUpResponse(
    Guid TopUpId,
    decimal Amount,
    decimal NewAvailableBalance,
    bool IsReplay);