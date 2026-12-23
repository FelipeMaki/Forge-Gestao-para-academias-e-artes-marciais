using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Forge.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveAsaasAddPix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Payments_ProviderCheckoutId",
                table: "Payments");

            migrationBuilder.DropIndex(
                name: "IX_Payments_PublicToken",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "CheckoutUrl",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ProviderCheckoutId",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ProviderPaymentId",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "PublicToken",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "RawData",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "Payments");

            migrationBuilder.AddColumn<string>(
                name: "PixCity",
                table: "GymSettings",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PixHolderName",
                table: "GymSettings",
                type: "character varying(25)",
                maxLength: 25,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PixKey",
                table: "GymSettings",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PixKeyType",
                table: "GymSettings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PixCity",
                table: "GymSettings");

            migrationBuilder.DropColumn(
                name: "PixHolderName",
                table: "GymSettings");

            migrationBuilder.DropColumn(
                name: "PixKey",
                table: "GymSettings");

            migrationBuilder.DropColumn(
                name: "PixKeyType",
                table: "GymSettings");

            migrationBuilder.AddColumn<string>(
                name: "CheckoutUrl",
                table: "Payments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExpiresAt",
                table: "Payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "Payments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderCheckoutId",
                table: "Payments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderPaymentId",
                table: "Payments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublicToken",
                table: "Payments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RawData",
                table: "Payments",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Source",
                table: "Payments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_Payments_ProviderCheckoutId",
                table: "Payments",
                column: "ProviderCheckoutId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_PublicToken",
                table: "Payments",
                column: "PublicToken",
                unique: true,
                filter: "\"PublicToken\" IS NOT NULL");
        }
    }
}
