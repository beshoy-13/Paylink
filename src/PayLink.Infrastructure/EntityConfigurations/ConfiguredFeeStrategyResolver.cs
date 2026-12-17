namespace PayLink.Infrastructure.Fees;


using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

using PayLink.Fees;
using PayLink.SharedKernel;

// configuration dto 

/// <summary>
/// Reads the fee rules from configuration and builds one strategy per biller service.
/// A change to the configuration file is picked up without a restart (FR-24). If the new
/// rules are invalid, they are rejected as a whole and the old rules stay active (US-22).
/// </summary>
internal sealed class ConfiguredFeeStrategyResolver : IFeeStrategyResolver, IDisposable
{
    private readonly IConfiguration _services;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _zone;
    private readonly ILogger<ConfiguredFeeStrategyResolver> _logger;
    private readonly IDisposable _reload;

    private volatile IReadOnlyDictionary<Guid, IFeeStrategy> _strategies;

    public ConfiguredFeeStrategyResolver(
        IConfiguration services,
        TimeProvider clock,
        TimeZoneInfo zone,
        ILogger<ConfiguredFeeStrategyResolver> logger)
    {
        _services = services;
        _clock = clock;
        _zone = zone;
        _logger = logger;

        // Invalid rules at startup throw: better not to start than to charge a wrong fee.
        _strategies = Load();
        _reload = ChangeToken.OnChange(_services.GetReloadToken, Reload);
    }

    public IFeeStrategy? Resolve(Guid billerServiceId) =>
        _strategies.GetValueOrDefault(billerServiceId);

    public void Dispose() => _reload.Dispose();

    // subscribes to the config of strategies, so that it knows when a new one changes 
    private void Reload()
    {
        try
        {
            _strategies = Load();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The new fee rules are invalid. The previous rules stay active.");
        }
    }

    // we store them in a dictionary so that when the fee calc needs them it directly retrieves them
    private Dictionary<Guid, IFeeStrategy> Load()
    {
        Dictionary<Guid, IFeeStrategy> strategies = [];

        foreach (IConfigurationSection section in _services.GetChildren())
        {
            if (!Guid.TryParse(section.Key, out Guid billerServiceId))
                throw new InvalidOperationException($"Fee rule key '{section.Key}' is not a biller service id.");

            FeeRuleOptions rule = section.Get<FeeRuleOptions>()
                ?? throw new InvalidOperationException($"Fee rule {billerServiceId} is empty.");

            strategies.Add(billerServiceId, Build(billerServiceId, rule));
        }

        return strategies;
    }

    private IFeeStrategy Build(Guid id, FeeRuleOptions rule)
    {
        IFeeStrategy regular = rule.Type?.ToLowerInvariant() switch
        {
            "fixed" => new FixedFeeStrategy(ToMoney(id, rule.Fee, "Fee")),
            "percentage" => new PercentageFeeStrategy(
                Require(id, rule.Rate, "Rate"),
                ToMoney(id, rule.MinimumFee, "MinimumFee")),
            "tiered" => new TieredFeeStrategy(
                (rule.Tiers ?? []).Select(tier => new FeeTier(
                    tier.UpTo is { } upTo ? Money.Of(upTo) : null,
                    ToMoney(id, tier.Fee, "Tiers:Fee")))),
            _ => throw new InvalidOperationException($"Fee rule {id} has an unknown type '{rule.Type}'.")
        };

        if (rule.Promotion is null)
            return regular;

        return new PromotionFeeStrategy(
            regular,
            Require(id, rule.Promotion.Start, "Promotion:Start"),
            Require(id, rule.Promotion.End, "Promotion:End"),
            _clock,
            _zone);
    }

    private static Money ToMoney(Guid id, decimal? value, string name) =>
        Money.Of(Require(id, value, name));

    private static T Require<T>(Guid id, T? value, string name)
        where T : struct =>
        value ?? throw new InvalidOperationException($"Fee rule {id} is missing '{name}'.");
}