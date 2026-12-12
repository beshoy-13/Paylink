using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PayLink.Accounts.EntityConfigurations;
internal class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {

        builder.ToTable("ledger_entries");                       
        builder.HasKey(l => l.Id);   
        
        builder.Property(l => l.WalletId)
               .IsRequired();    


        builder.HasOne<Wallet>()
              .WithMany()
              .HasForeignKey(l => l.WalletId)
              .OnDelete(DeleteBehavior.Restrict);                     

        builder.HasIndex(l => l.WalletId);    

        builder.HasIndex(l => l.TopUpId);  

        builder.HasIndex(l => l.PaymentId);  

        builder.HasIndex(l => l.RefundRequestId);  

        builder.Property(l => l.Amount)
                .HasColumnType("numeric(18,2)")
                .IsRequired();

        builder.Property(l => l.EntryType)
               .HasConversion<string>()
               .HasMaxLength(32);   

        builder.Property(l => l.Description)
              .HasColumnType("text");

        builder.Property(l => l.CreatedAt)
               .IsRequired();

    }
}