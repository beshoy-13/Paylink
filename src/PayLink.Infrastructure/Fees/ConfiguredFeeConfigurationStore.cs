using System.Globalization;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;

using Npgsql;

using PayLink.Fees;
using PayLink.Infrastructure.EntityConfigurations;
using PayLink.Infrastructure.Persistence;
using PayLink.SharedKernel;
using PayLink.SharedKernel.Auditing;

namespace PayLink.Infrastructure.Fees;

internal sealed class ConfiguredFeeConfigurationStore : IFeeConfigurationStore
{
    private readonly PayLinkDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly IAuditLogger _auditLogger;
    private readonly ConfiguredFeeStrategyResolver _resolver;
    private readonly TimeProvider _clock;

    public ConfiguredFeeConfigurationStore(
        PayLinkDbContext db,
        IConfiguration configuration,
        IAuditLogger auditLogger,
        ConfiguredFeeStrategyResolver resolver,
        TimeProvider clock)
    {
        _db = db;
        _configuration = configuration;
        _auditLogger = auditLogger;
        _resolver = resolver;
        _clock = clock;
    }

    public async Task<FeeConfigurationUpdateResult> UpdateFixedFeeAsync(
        Guid billerServiceId,
        decimal fee,
        Guid? actorAccountId = null,
        CancellationToken cancellationToken = default)
    {
        if (fee < 0m)
        {
            return Failure("Fee must not be negative.");
        }

        fee = Money.Of(fee).Amount;

        string prefix = $"Fees:Services:{billerServiceId}";
        string type = _configuration[$"{prefix}:Type"] ?? string.Empty;
        if (!string.Equals(type, "Fixed", StringComparison.OrdinalIgnoreCase))
        {
            return Failure("Only fixed fee rules can be updated.");
        }

        await using IDbContextTransaction transaction =
            await _db.Database.BeginTransactionAsync(cancellationToken);

        FeeConfiguration? persistedConfiguration = await _db.Set<FeeConfiguration>()
            .SingleOrDefaultAsync(
                rule => rule.BillerServiceId == billerServiceId,
                cancellationToken);

        decimal oldFee;
        if (persistedConfiguration is not null)
        {
            oldFee = persistedConfiguration.FixedFee;
        }
        else if (!decimal.TryParse(
                     _configuration[$"{prefix}:Fee"],
                     NumberStyles.Number,
                     CultureInfo.InvariantCulture,
                     out oldFee))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure("The existing fee is not a valid number.");
        }

        if (oldFee == fee)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new FeeConfigurationUpdateResult(true, oldFee, fee, null);
        }

        DateTimeOffset now = _clock.GetUtcNow();
        if (persistedConfiguration is null)
        {
            _db.Add(new FeeConfiguration(billerServiceId, fee, now));
        }
        else
        {
            persistedConfiguration.UpdateFee(fee, now);
        }

        _auditLogger.Record(new AuditEvent(
            Guid.NewGuid(),
            actorAccountId,
            "FeeConfigurationChanged",
            "FeeConfiguration",
            billerServiceId,
            JsonSerializer.Serialize(new
            {
                previous = new { fixedFee = oldFee },
                current = new { fixedFee = fee }
            }),
            now));

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            _db.ChangeTracker.Clear();
            return Failure("The fee configuration was changed concurrently. Retry the update.");
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            _db.ChangeTracker.Clear();
            return Failure("The fee configuration was created concurrently. Retry the update.");
        }

        _resolver.ApplyFixedFee(
            billerServiceId,
            fee,
            persistedConfiguration?.Version ?? 1);
        return new FeeConfigurationUpdateResult(true, oldFee, fee, null);
    }

    private static FeeConfigurationUpdateResult Failure(string message) =>
        new(false, null, null, message);

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.GetBaseException() is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        };
}