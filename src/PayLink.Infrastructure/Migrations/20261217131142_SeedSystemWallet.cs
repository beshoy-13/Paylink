using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayLink.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SeedSystemWallet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var accountId = new Guid("00000000-0000-0000-0000-000000000001");
            var walletId = new Guid("00000000-0000-0000-0000-000000000002");

            migrationBuilder.InsertData("accounts",
                new[] { "Id", "FullName", "Email", "PhoneNumber", "PasswordHash",
                        "Role", "VerificationLevel", "Status", "CreatedAt" },
                new object[] { accountId, "PayLink System", "system@paylink.local", "system", "!",
                            "System", "Verified", "Active", DateTimeOffset.UnixEpoch });

            migrationBuilder.InsertData("wallets",
                new[] { "Id", "AccountId", "Version" },
                new object[] { walletId, accountId, 0 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData("wallets", "Id", new Guid("00000000-0000-0000-0000-000000000002"));
            migrationBuilder.DeleteData("accounts", "Id", new Guid("00000000-0000-0000-0000-000000000001"));
        }
    }
}
