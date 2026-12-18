using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Infrastructure.Persistence;
using PayLink.Notifications;

namespace PayLink.Infrastructure.Notifications;

public sealed class AccountRecipientDirectory(
    PayLinkDbContext db,
    NotificationOptions options) : IRecipientDirectory
{
    public async Task<RecipientContact?> FindAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        var account = await db.Set<Account>()
            .AsNoTracking()
            .Where(account => account.Id == accountId)
            .SingleOrDefaultAsync(cancellationToken);

        return account is null
            ? null
            : new RecipientContact(
                account.PhoneNumber,
                options.SimulatePushTokens ? $"device-{account.Id}" : null,
                account.Email);
    }
}