using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayLink.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class HardenLedgerConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ledger_entries_TopUpId",
                table: "ledger_entries");

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_PaymentId_EntryType",
                table: "ledger_entries",
                columns: new[] { "PaymentId", "EntryType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_TopUpId_EntryType",
                table: "ledger_entries",
                columns: new[] { "TopUpId", "EntryType" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ledger_entries_amount_positive",
                table: "ledger_entries",
                sql: "\"Amount\" > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ledger_entries_PaymentId_EntryType",
                table: "ledger_entries");

            migrationBuilder.DropIndex(
                name: "IX_ledger_entries_TopUpId_EntryType",
                table: "ledger_entries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ledger_entries_amount_positive",
                table: "ledger_entries");

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_TopUpId",
                table: "ledger_entries",
                column: "TopUpId");
        }
    }
}