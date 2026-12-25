using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrokerVault.Web.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BrokerUxAndStabilityV11 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_owners_BrokerId_Name",
                table: "owners");

            migrationBuilder.AlterColumn<int>(
                name: "FinishingStatus",
                table: "properties",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "ContactType",
                table: "owners",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<Guid>(
                name: "PropertyId",
                table: "follow_ups",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "follow_ups",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<decimal>(
                name: "MinAreaSqm",
                table: "client_requests",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_properties_BrokerId_AreaSqm",
                table: "properties",
                columns: new[] { "BrokerId", "AreaSqm" });

            migrationBuilder.CreateIndex(
                name: "IX_owners_BrokerId_ContactType_Name",
                table: "owners",
                columns: new[] { "BrokerId", "ContactType", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_follow_ups_PropertyId",
                table: "follow_ups",
                column: "PropertyId");

            migrationBuilder.AddForeignKey(
                name: "FK_follow_ups_properties_PropertyId",
                table: "follow_ups",
                column: "PropertyId",
                principalTable: "properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_follow_ups_properties_PropertyId",
                table: "follow_ups");

            migrationBuilder.DropIndex(
                name: "IX_properties_BrokerId_AreaSqm",
                table: "properties");

            migrationBuilder.DropIndex(
                name: "IX_owners_BrokerId_ContactType_Name",
                table: "owners");

            migrationBuilder.DropIndex(
                name: "IX_follow_ups_PropertyId",
                table: "follow_ups");

            migrationBuilder.DropColumn(
                name: "ContactType",
                table: "owners");

            migrationBuilder.DropColumn(
                name: "PropertyId",
                table: "follow_ups");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "follow_ups");

            migrationBuilder.DropColumn(
                name: "MinAreaSqm",
                table: "client_requests");

            migrationBuilder.AlterColumn<int>(
                name: "FinishingStatus",
                table: "properties",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_owners_BrokerId_Name",
                table: "owners",
                columns: new[] { "BrokerId", "Name" });
        }
    }
}
