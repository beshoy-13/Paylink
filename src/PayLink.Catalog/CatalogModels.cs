using PayLink.SharedKernel;

namespace PayLink.Catalog;

public sealed record RequiredField(string Name, string DataType);

public sealed record BillerService(
    Guid Id,
    string Code,
    string Name,
    Money MinAmount,
    Money MaxAmount,
    bool IsActive,
    IReadOnlyList<RequiredField> RequiredFields);

public sealed record Biller(
    Guid Id,
    string Code,
    string Name,
    bool IsActive,
    IReadOnlyList<BillerService> Services);