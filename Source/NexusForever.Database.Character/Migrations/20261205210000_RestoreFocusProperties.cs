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
            // This migration deliberately has no generated designer model. Raw SQL avoids EF trying to infer
            // column mappings from a null target model when WorldServer applies the migration at startup.
            migrationBuilder.Sql(
                """
                INSERT INTO `property_base` (`type`, `subtype`, `property`, `modType`, `value`, `note`) VALUES
                    (1, 3,   5, 0, 1000,  'Class - Esper - Base Focus Pool'),
                    (1, 4,   5, 0, 1000,  'Class - Medic - Base Focus Pool'),
                    (1, 7,   5, 0, 1000,  'Class - Spellslinger - Base Focus Pool'),
                    (1, 3, 107, 0, 0.005, 'Class - Esper - Focus Recovery Rate In Combat'),
                    (1, 4, 107, 0, 0.005, 'Class - Medic - Base Focus Recovery Rate In Combat'),
                    (1, 7, 107, 0, 0.005, 'Class - Spellslinger - Focus Recovery Rate In Combat'),
                    (1, 3, 108, 0, 0.02,  'Class - Esper - Focus Recovery Rate Out of Combat'),
                    (1, 4, 108, 0, 0.02,  'Class - Medic - Base Focus Recovery Rate Out of Combat'),
                    (1, 7, 108, 0, 0.02,  'Class - Spellslinger - Focus Recovery Rate Out of Combat')
                ON DUPLICATE KEY UPDATE
                    `modType` = VALUES(`modType`),
                    `value` = VALUES(`value`),
                    `note` = VALUES(`note`);
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM `property_base`
                WHERE `type` = 1
                  AND `subtype` IN (3, 4, 7)
                  AND `property` IN (5, 107, 108);
                """);
        }
    }
}
