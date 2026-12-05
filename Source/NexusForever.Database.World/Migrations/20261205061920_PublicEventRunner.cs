using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NexusForever.Database.World.Migrations
{
    /// <inheritdoc />
    public partial class PublicEventRunner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "public_event_objective_unit",
                columns: table => new
                {
                    objectiveId = table.Column<uint>(type: "int(10) unsigned", nullable: false),
                    creatureId = table.Column<uint>(type: "int(10) unsigned", nullable: false),
                    x = table.Column<float>(type: "float", nullable: false),
                    y = table.Column<float>(type: "float", nullable: false),
                    z = table.Column<float>(type: "float", nullable: false),
                    count = table.Column<uint>(type: "int(10) unsigned", nullable: false),
                    respawnSeconds = table.Column<uint>(type: "int(10) unsigned", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PRIMARY", x => new { x.objectiveId, x.creatureId, x.x, x.y, x.z });
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "public_event_stage",
                columns: table => new
                {
                    eventId = table.Column<uint>(type: "int(10) unsigned", nullable: false),
                    stage = table.Column<uint>(type: "int(10) unsigned", nullable: false),
                    objectiveId = table.Column<uint>(type: "int(10) unsigned", nullable: false),
                    targetCount = table.Column<uint>(type: "int(10) unsigned", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PRIMARY", x => new { x.eventId, x.stage, x.objectiveId });
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_public_event_stage_objectiveId",
                table: "public_event_stage",
                column: "objectiveId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "public_event_objective_unit");

            migrationBuilder.DropTable(
                name: "public_event_stage");
        }
    }
}
