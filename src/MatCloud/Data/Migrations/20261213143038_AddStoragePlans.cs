using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatCloud.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStoragePlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "StoragePlanId",
                table: "User",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StoragePlan",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    QuotaBytes = table.Column<long>(type: "bigint", nullable: true),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoragePlan", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_User_StoragePlanId",
                table: "User",
                column: "StoragePlanId");

            migrationBuilder.CreateIndex(
                name: "IX_StoragePlan_IsDefault",
                table: "StoragePlan",
                column: "IsDefault",
                unique: true,
                filter: "\"IsDefault\"");

            migrationBuilder.CreateIndex(
                name: "IX_StoragePlan_Name",
                table: "StoragePlan",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_User_StoragePlan_StoragePlanId",
                table: "User",
                column: "StoragePlanId",
                principalTable: "StoragePlan",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // The plans to start with: Free (1 GB) for every account without a plan of its own, Unbegrenzt for the administrators there are now (only
            // an administrator gives an account another plan; the administrators keep what they had).
            migrationBuilder.Sql("""
                INSERT INTO "StoragePlan" ("Name", "QuotaBytes", "IsDefault", "CreateDate", "UpdateDate")
                VALUES ('Free', 1073741824, TRUE, now() at time zone 'utc', now() at time zone 'utc'),
                       ('Unbegrenzt', NULL, FALSE, now() at time zone 'utc', now() at time zone 'utc');
                UPDATE "User" SET "StoragePlanId" = (SELECT "Id" FROM "StoragePlan" WHERE "Name" = 'Unbegrenzt') WHERE "IsAdmin";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_User_StoragePlan_StoragePlanId",
                table: "User");

            migrationBuilder.DropTable(
                name: "StoragePlan");

            migrationBuilder.DropIndex(
                name: "IX_User_StoragePlanId",
                table: "User");

            migrationBuilder.DropColumn(
                name: "StoragePlanId",
                table: "User");
        }
    }
}
