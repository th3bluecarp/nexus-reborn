-- Batch 17 open-world public-event runner data.
-- Stage order is invented (see docs/reborn/SEMANTICS.md); objective ids and the known
-- dynamic count come from Tower's PublicEventObjective table.

DELETE FROM `public_event_stage` WHERE `eventId` IN (49, 245);
INSERT INTO `public_event_stage` (`eventId`, `stage`, `objectiveId`, `targetCount`) VALUES
    (245, 1, 978, NULL),
    (245, 2, 979, NULL),
    (245, 3, 980, NULL),
    (49,  1, 218, 15),
    (49,  2, 60,  50),
    (49,  3, 61,  NULL);

DELETE FROM `public_event_objective_unit` WHERE `objectiveId` IN (978, 979, 980, 218, 60, 61);

-- Creature ids below come from Tower Creature2 descriptions/names: hostile Eldan Purifiers 18347/18425,
-- Demonroot Stumpkin 22287, Rockgnasher Canimid 21809, Stalagmight 18628.
-- Placements, counts and respawn intervals are invented; docs/reborn/SEMANTICS.md records the Part A evidence.
INSERT INTO `public_event_objective_unit`
    (`objectiveId`, `creatureId`, `x`, `y`, `z`, `count`, `respawnSeconds`) VALUES
    -- Purifiers stand beside Security Avatars 2667/2668 in the two control-room holdouts.
    -- Exact Mark I/II rows 21009/21571 are FriendlyToAll and cannot satisfy a kill objective.
    (978, 18347, 4942.48, -1222.17, -4265.09, 1,  0),
    (979, 18425, 4937.27, -1222.00, -4184.17, 1,  0),
    -- The event panel uses global panel 900359's X/Z on the evidenced floor, not its bad Y=-796 row.
    (980, 22115, 5036.00, -1222.10, -4218.00, 1,  0),
    -- Stumpkins stand 3 m beside vegetation/tree nodes 2832,2595,1635,1636,2594 around location 16309.
    (218, 22287, 2796.19,  -970.341, -3862.01, 1, 60),
    (218, 22287, 2812.56,  -967.784, -3813.51, 1, 60),
    (218, 22287, 2880.29,  -961.556, -3939.29, 1, 60),
    (218, 22287, 2918.27,  -964.222, -3740.84, 1, 60),
    (218, 22287, 2927.43,  -970.842, -3824.70, 1, 60),
    -- Rockgnashers stand 3 m beside Grimstones 34,35,30,3926,1544,1543,32,27,28,29.
    (60,  21809, 2736.79,  -972.434, -3858.10, 1, 60),
    (60,  21809, 2792.75,  -968.916, -3886.68, 1, 60),
    (60,  21809, 2847.94,  -971.036, -3812.93, 1, 60),
    (60,  21809, 2843.14,  -967.439, -3885.71, 1, 60),
    (60,  21809, 2859.54,  -958.445, -3952.66, 1, 60),
    (60,  21809, 2877.94,  -970.742, -3814.69, 1, 60),
    (60,  21809, 2927.78,  -970.179, -3861.89, 1, 60),
    (60,  21809, 2959.48,  -968.150, -3936.06, 1, 60),
    (60,  21809, 2994.23,  -977.609, -3882.11, 1, 60),
    (60,  21809, 3004.85,  -977.852, -3864.45, 1, 60),
    -- Stalagmight uses its exact existing world-spawn position and remains group content.
    (61,  18628, 2883.34,  -967.185, -3906.28, 1,  0);
