using Microsoft.Extensions.Configuration;

using PayLink.Fees;

namespace PayLink.Infrastructure.Fees;

internal sealed class ConfiguredFeeConfigurationStore : IFeeConfigurationStore
{
    private readonly IConfigurationRoot _root;
    private readonly RuntimeFeeConfigurationProvider _runtimeProvider;

    public ConfiguredFeeConfigurationStore(IConfiguration configuration)
        : this(configuration as IConfigurationRoot
            ?? throw new InvalidOperationException("Fee configuration must support reload."),
          findOrAddRuntimeProvider(configuration as IConfigurationRoot
            ?? throw new InvalidOperationException("Fee configuration must support reload."))
        )
    {
    }

    private ConfiguredFeeConfigurationStore(
        IConfigurationRoot root,
        RuntimeFeeConfigurationProvider runtimeProvider)
    {
        _root = root;
        _runtimeProvider = runtimeProvider;
    }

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

        string feeValue = fee.ToString(
            "0.00",
            System.Globalization.CultureInfo.InvariantCulture);
        _runtimeProvider.Set($"{prefix}:Fee", feeValue);
        _root.Reload();

        return new FeeConfigurationUpdateResult(true, oldFee, fee, null);
    }

    private static RuntimeFeeConfigurationProvider findOrAddRuntimeProvider(IConfigurationRoot root)
    {
        RuntimeFeeConfigurationProvider? provider =
            root.Providers.OfType<RuntimeFeeConfigurationProvider>().FirstOrDefault();

        if (provider is null)
        {
            provider = new RuntimeFeeConfigurationProvider();
            ((IList<IConfigurationProvider>)root.Providers).Add(provider);
        }

        return provider;
    }

    private sealed class RuntimeFeeConfigurationProvider : ConfigurationProvider
    {
        public override void Load()
        {
            // This provider is an in-memory runtime overlay. Reloading from files
            // must not discard a fee value accepted through the administration API.
        }
    }
}