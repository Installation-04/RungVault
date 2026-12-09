using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RungVault.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class SiteAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UserSiteAccess",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SiteId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ClientId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserSiteAccess", x => new { x.UserId, x.SiteId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_UserSiteAccess_ClientId",
                table: "UserSiteAccess",
                column: "ClientId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserSiteAccess");
        }
    }
}
