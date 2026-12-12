using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PayLink.Accounts.EntityConfigurations;
internal class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("accounts");               
        builder.HasKey(a => a.Id);                      

        builder.Property(a => a.FullName)
               .IsRequired()
               .HasMaxLength(200);

        builder.Property(a => a.Email)
                .IsRequired()
                .HasMaxLength(320);
        builder.HasIndex(a => a.Email).IsUnique();

        builder.Property(a => a.PhoneNumber)
               .IsRequired()
               .HasMaxLength(32);
        builder.HasIndex(a => a.PhoneNumber).IsUnique();
        
        builder.Property(a => a.PasswordHash)
               .IsRequired()
               .HasMaxLength(200);

        builder.Property(a => a.Role)
               .HasConversion<string>() 
               .HasMaxLength(32);

        builder.Property(a => a.VerificationLevel)
               .HasConversion<string>()
               .HasMaxLength(32);

        builder.Property(a => a.Status)
               .HasConversion<string>()
               .HasMaxLength(32);

        builder.Property(a => a.CreatedAt)
               .IsRequired();
        
    }
}