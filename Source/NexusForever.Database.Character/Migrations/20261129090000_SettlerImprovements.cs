using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NexusForever.Database.Character.Migrations
{
    /// <inheritdoc />
    public partial class SettlerImprovements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "character_settler_improvement",
                columns: table => new
                {
                    id = table.Column<ulong>(type: "bigint(20) unsigned", nullable: false, defaultValue: 0ul),
                    hubId = table.Column<uint>(type: "int(10) unsigned", nullable: false, defaultValue: 0u),
                    groupId = table.Column<uint>(type: "int(10) unsigned", nullable: false, defaultValue: 0u),
                    tier = table.Column<uint>(type: "int(10) unsigned", nullable: false, defaultValue: 0u),
                    expires = table.Column<DateTime>(type: "datetime", nullable: true),
                    bundles = table.Column<uint>(type: "int(10) unsigned", nullable: false, defaultValue: 1u)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PRIMARY", x => new { x.id, x.groupId });
                    table.ForeignKey(
                        name: "FK__character_settler_improvement_id__character_id",
                        column: x => x.id,
                        principalTable: "character",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "character_settler_improvement");
        }
    }
}
