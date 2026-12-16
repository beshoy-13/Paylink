using Microsoft.EntityFrameworkCore;

using PayLink.Accounts;
using PayLink.Infrastructure.Persistence;
using PayLink.Notifications;

namespace PayLink.Infrastructure.Notifications;

public sealed class AccountRecipientDirectory(PayLinkDbContext db) : IRecipientDirectory
{
    public Task<RecipientContact?> FindAsync(
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        db.Set<Account>()
            .AsNoTracking()
            .Where(account => account.Id == accountId)
            .Select(account => new RecipientContact(
                account.PhoneNumber,
                PushToken: null,
                account.Email))
            .SingleOrDefaultAsync(cancellationToken);
}
