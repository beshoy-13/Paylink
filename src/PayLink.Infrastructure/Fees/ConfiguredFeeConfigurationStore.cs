using Microsoft.Extensions.Configuration;

using PayLink.Fees;

namespace PayLink.Infrastructure.Fees;

internal sealed class ConfiguredFeeConfigurationStore(
    IConfiguration configuration) : IFeeConfigurationStore
{
    private readonly IConfigurationRoot _root =
        configuration as IConfigurationRoot
        ?? throw new InvalidOperationException("Fee configuration must support reload.");

    public async Task<FeeConfigurationUpdateResult> UpdateFixedFeeAsync(
        Guid billerServiceId,
        decimal fee,
        CancellationToken cancellationToken = default)
    {
        if (fee < 0m)
        {
            return new FeeConfigurationUpdateResult(
                false,
                null,
                null,
                "Fee must not be negative.");
        }

        string prefix = $"Fees:Services:{billerServiceId}";
        string type = _root[$"{prefix}:Type"] ?? string.Empty;
        if (!string.Equals(type, "Fixed", StringComparison.OrdinalIgnoreCase))
        {
            return new FeeConfigurationUpdateResult(
                false,
                null,
                null,
                "Only fixed fee rules can be updated.");
        }

        if (!decimal.TryParse(
                _root[$"{prefix}:Fee"],
                System.Globalization.CultureInfo.InvariantCulture,
                out decimal oldFee))
        {
            return new FeeConfigurationUpdateResult(
                false,
                null,
                null,
                "The existing fee is not a valid number.");
        }

        if (oldFee == fee)
        {
            return new FeeConfigurationUpdateResult(true, oldFee, fee, null);
        }

        _root[$"{prefix}:Fee"] = fee.ToString(
            "0.00",
            System.Globalization.CultureInfo.InvariantCulture);
        _root.Reload();

        return new FeeConfigurationUpdateResult(true, oldFee, fee, null);
    }
}
