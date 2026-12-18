namespace PayLink.Infrastructure.Fees;


using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

using PayLink.Fees;
using PayLink.Infrastructure.Persistence;
using PayLink.SharedKernel;

// configuration dto

/// <summary>
/// Builds one strategy per biller service from configuration and persisted fee overrides.
/// Configuration reloads apply atomically; invalid rules leave the last valid rules active.
/// </summary>
internal sealed class ConfiguredFeeStrategyResolver : IFeeStrategyResolver, IDisposable
{
    private readonly IConfiguration _services;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _zone;
    private readonly ILogger<ConfiguredFeeStrategyResolver> _logger;
    private readonly Dictionary<Guid, (decimal Fee, int Version)> _persistedFixedFees = [];
    private readonly object _reloadLock = new();
    private readonly IDisposable _reload;

    private volatile IReadOnlyDictionary<Guid, IFeeStrategy> _strategies;
    private Dictionary<Guid, FeeRuleOptions> _rules;

    public ConfiguredFeeStrategyResolver(
        IConfiguration services,
        TimeProvider clock,
        TimeZoneInfo zone,
        ILogger<ConfiguredFeeStrategyResolver> logger,
        IDbContextFactory<PayLinkDbContext>? dbContextFactory)
    {
        _services = services;
        _clock = clock;
        _zone = zone;
        _logger = logger;

        if (dbContextFactory is not null)
        {
            using PayLinkDbContext db = dbContextFactory.CreateDbContext();
            foreach (FeeConfiguration rule in db.Set<FeeConfiguration>().AsNoTracking())
                _persistedFixedFees.Add(rule.BillerServiceId, (rule.FixedFee, rule.Version));
        }

        // Invalid rules at startup throw: better not to start than to charge a wrong fee.
        _rules = LoadRules();
        _strategies = BuildStrategies(_rules);
        _reload = ChangeToken.OnChange(_services.GetReloadToken, Reload);
    }

    public IFeeStrategy? Resolve(Guid billerServiceId) =>
        _strategies.GetValueOrDefault(billerServiceId);

    public void Dispose() => _reload.Dispose();

    public void ApplyFixedFee(Guid billerServiceId, decimal fee, int version)
    {
        lock (_reloadLock)
        {
            if (_persistedFixedFees.TryGetValue(billerServiceId, out var current) &&
                current.Version >= version)
            {
                return;
            }

            FeeRuleOptions currentRule = _rules.GetValueOrDefault(billerServiceId)
                ?? throw new InvalidOperationException($"Fee rule {billerServiceId} is not configured.");

            if (!string.Equals(currentRule.Type, "Fixed", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Fee rule {billerServiceId} is not a fixed fee rule.");

            Dictionary<Guid, FeeRuleOptions> updatedRules = new(_rules)
            {
                [billerServiceId] = CopyWithFixedFee(currentRule, fee)
            };

            IReadOnlyDictionary<Guid, IFeeStrategy> strategies = BuildStrategies(updatedRules);
            _persistedFixedFees[billerServiceId] = (fee, version);
            _rules = updatedRules;
            _strategies = strategies;
        }
    }

    // subscribes to the config of strategies, so that it knows when a new one changes
    private void Reload()
    {
        try
        {
            lock (_reloadLock)
            {
                Dictionary<Guid, FeeRuleOptions> rules = LoadRules();
                IReadOnlyDictionary<Guid, IFeeStrategy> strategies = BuildStrategies(rules);
                _rules = rules;
                _strategies = strategies;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The new fee rules are invalid. The previous rules stay active.");
        }
    }

    // we store them in a dictionary so that when the fee calc needs them it directly retrieves them
    private Dictionary<Guid, FeeRuleOptions> LoadRules()
    {
        Dictionary<Guid, FeeRuleOptions> rules = [];

        foreach (IConfigurationSection section in _services.GetChildren())
        {
            if (!Guid.TryParse(section.Key, out Guid billerServiceId))
                throw new InvalidOperationException($"Fee rule key '{section.Key}' is not a biller service id.");

            FeeRuleOptions rule = section.Get<FeeRuleOptions>()
                ?? throw new InvalidOperationException($"Fee rule {billerServiceId} is empty.");

            if (_persistedFixedFees.TryGetValue(billerServiceId, out var persistedFee))
            {
                if (!string.Equals(rule.Type, "Fixed", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"Persisted fee rule {billerServiceId} no longer has type 'Fixed'.");

                rule.Fee = persistedFee.Fee;
            }

            rules.Add(billerServiceId, rule);
        }

        foreach (Guid persistedServiceId in _persistedFixedFees.Keys)
        {
            if (!rules.ContainsKey(persistedServiceId))
                throw new InvalidOperationException(
                    $"Persisted fee rule {persistedServiceId} is not present in configuration.");
        }

        return rules;
    }

    private Dictionary<Guid, IFeeStrategy> BuildStrategies(
        IReadOnlyDictionary<Guid, FeeRuleOptions> rules)
    {
        Dictionary<Guid, IFeeStrategy> strategies = [];
        foreach ((Guid billerServiceId, FeeRuleOptions rule) in rules)
            strategies.Add(billerServiceId, Build(billerServiceId, rule));

        return strategies;
    }

    private static FeeRuleOptions CopyWithFixedFee(FeeRuleOptions rule, decimal fee) => new()
    {
        Type = rule.Type,
        Fee = fee,
        Rate = rule.Rate,
        MinimumFee = rule.MinimumFee,
        Tiers = rule.Tiers,
        Promotion = rule.Promotion
    };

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