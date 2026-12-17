using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PayLink.Accounts.EntityConfigurations;

internal class WalletConfiguration : IEntityTypeConfiguration<Wallet>
{
    public void Configure(EntityTypeBuilder<Wallet> builder)
    {

        builder.ToTable("wallets");
        builder.HasKey(w => w.Id);

        builder.Property(w => w.AccountId)
               .IsRequired();

        builder.HasOne<Account>()
        .WithOne(a => a.Wallet)
        .HasForeignKey<Wallet>(w => w.AccountId)
        .OnDelete(DeleteBehavior.Restrict);

        builder.Property(w => w.Version).IsConcurrencyToken();

    }
}