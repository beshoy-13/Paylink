namespace PayLink.Api.Contracts.Reconciliation;

/// <summary>Summary returned after a settlement file is reconciled.</summary>
public sealed record ReconciliationUploadResponse(
    Guid FileId,
    Guid RunId,
    bool IsDuplicate,
    string Status,
    string? ReportReference,
    int ItemCount,
    int DiscrepancyCount);

/// <summary>Identifies a persisted reconciliation run.</summary>
public sealed record ReconciliationRunResponse(
    Guid RunId,
    Guid FileId,
    Guid BillerId,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    string? ReportReference);

/// <summary>Represents one settlement-to-payment comparison.</summary>
public sealed record ReconciliationItemResponse(
    Guid ItemId,
    Guid? PaymentId,
    string Reference,
    decimal? InternalAmount,
    decimal? SettlementAmount,
    string MatchStatus,
    decimal? Difference,
    bool RequiresSupportReview,
    string? Notes);

/// <summary>A page of reconciliation results available to support.</summary>
public sealed record ReconciliationItemsResponse(
    Guid RunId,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<ReconciliationItemResponse> Items);