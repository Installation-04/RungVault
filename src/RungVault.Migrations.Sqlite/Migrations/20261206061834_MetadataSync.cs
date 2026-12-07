using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RungVault.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class MetadataSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MetadataConflicts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    EntityType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    EntityId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Field = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    BaseValue = table.Column<string>(type: "TEXT", nullable: true),
                    ServerValue = table.Column<string>(type: "TEXT", nullable: true),
                    IncomingValue = table.Column<string>(type: "TEXT", nullable: true),
                    ByUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    DetectedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Choice = table.Column<string>(type: "TEXT", nullable: true),
                    ResolvedByUserId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MetadataConflicts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SyncBases",
                columns: table => new
                {
                    EntityType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    EntityId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Json = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncBases", x => new { x.EntityType, x.EntityId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_MetadataConflicts_EntityId",
                table: "MetadataConflicts",
                column: "EntityId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MetadataConflicts");

            migrationBuilder.DropTable(
                name: "SyncBases");
        }
    }
}
