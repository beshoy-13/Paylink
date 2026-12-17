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