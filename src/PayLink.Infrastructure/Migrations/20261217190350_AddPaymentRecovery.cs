using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayLink.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentRecovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextRecoveryAt",
                table: "payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RecoveryAttempts",
                table: "payments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ReleaseAttempts",
                table: "payments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "RecoveryClaimToken",
                table: "payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecoveryClaimedBy",
                table: "payments",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RecoveryLeaseExpiresAt",
                table: "payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UnknownAt",
                table: "payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_payments_NextRecoveryAt",
                table: "payments",
                column: "NextRecoveryAt");

            // Backfill pre-existing recoverable payments. Only rows without a
            // recovery schedule are touched, so existing progress is preserved.
            // Unknown payments become eligible for their first biller query.
            // Failed payments are scheduled only when a hold is still Held, so
            // an already released or completed hold is never touched again.
            migrationBuilder.Sql("""
                UPDATE payments
                SET "UnknownAt" = COALESCE("UnknownAt", CURRENT_TIMESTAMP),
                    "NextRecoveryAt" = CURRENT_TIMESTAMP
                WHERE "Status" = 'Unknown'
                  AND "NextRecoveryAt" IS NULL;

                UPDATE payments
                SET "NextRecoveryAt" = CURRENT_TIMESTAMP
                WHERE "Status" = 'Failed'
                  AND "NextRecoveryAt" IS NULL
                  AND EXISTS (
                      SELECT 1
                      FROM holds
                      WHERE holds."PaymentId" = payments."Id"
                        AND holds."Status" = 'Held'
                  );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_payments_NextRecoveryAt",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "NextRecoveryAt",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "RecoveryAttempts",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "ReleaseAttempts",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "RecoveryClaimToken",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "RecoveryClaimedBy",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "RecoveryLeaseExpiresAt",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "UnknownAt",
                table: "payments");
        }
    }
}