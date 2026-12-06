using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NexusForever.Database.Character.Migrations
{
    /// <summary>
    /// Restores the class Focus properties omitted when property_base was rebuilt by the 2023 migration.
    /// Values match the earlier character schema seed data.
    /// </summary>
    [DbContext(typeof(CharacterContext))]
    [Migration("20261205210000_RestoreFocusProperties")]
    public class RestoreFocusProperties : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "property_base",
                columns: new[] { "type", "subtype", "property", "modType", "value", "note" },
                values: new object[,]
                {
                    { 1u, 3u, 5u,   (ushort)0, 1000f,  "Class - Esper - Base Focus Pool" },
                    { 1u, 4u, 5u,   (ushort)0, 1000f,  "Class - Medic - Base Focus Pool" },
                    { 1u, 7u, 5u,   (ushort)0, 1000f,  "Class - Spellslinger - Base Focus Pool" },
                    { 1u, 3u, 107u, (ushort)0, 0.005f, "Class - Esper - Focus Recovery Rate In Combat" },
                    { 1u, 4u, 107u, (ushort)0, 0.005f, "Class - Medic - Base Focus Recovery Rate In Combat" },
                    { 1u, 7u, 107u, (ushort)0, 0.005f, "Class - Spellslinger - Focus Recovery Rate In Combat" },
                    { 1u, 3u, 108u, (ushort)0, 0.02f,  "Class - Esper - Focus Recovery Rate Out of Combat" },
                    { 1u, 4u, 108u, (ushort)0, 0.02f,  "Class - Medic - Base Focus Recovery Rate Out of Combat" },
                    { 1u, 7u, 108u, (ushort)0, 0.02f,  "Class - Spellslinger - Focus Recovery Rate Out of Combat" }
                });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (uint subtype in new[] { 3u, 4u, 7u })
            {
                foreach (uint property in new[] { 5u, 107u, 108u })
                {
                    migrationBuilder.DeleteData(
                        table: "property_base",
                        keyColumns: new[] { "type", "subtype", "property" },
                        keyValues: new object[] { 1u, subtype, property });
                }
            }
        }
    }
}
