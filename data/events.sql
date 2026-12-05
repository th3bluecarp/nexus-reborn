-- Batch 17/18 open-world public-event runner data.
-- Stage order is invented (see docs/reborn/SEMANTICS.md); objective ids and the known
-- dynamic count come from Tower's PublicEventObjective table.

DELETE FROM `public_event_stage` WHERE `eventId` IN (49, 245, 262, 263, 264);
INSERT INTO `public_event_stage` (`eventId`, `stage`, `objectiveId`, `targetCount`) VALUES
    (262, 1, 1020, NULL),
    (263, 1, 1021, NULL),
    (264, 1, 1022, NULL),
    (245, 1, 978, NULL),
    (245, 2, 979, NULL),
    (245, 3, 980, NULL),
    (49,  1, 218, 15),
    (49,  2, 60,  50),
    (49,  3, 61,  NULL);

DELETE FROM `public_event_objective_unit` WHERE `objectiveId` IN (978, 979, 980, 218, 60, 61, 1020, 1021, 1022);

-- Creature ids below come from Tower Creature2 descriptions/names: hostile Eldan Purifiers 18347/18425,
-- Demonroot Stumpkin 22287, Rockgnasher Canimid 21809, Stalagmight 18628.
-- Placements, counts and respawn intervals are invented; docs/reborn/SEMANTICS.md records the Part A evidence.
INSERT INTO `public_event_objective_unit`
    (`objectiveId`, `creatureId`, `x`, `y`, `z`, `count`, `respawnSeconds`) VALUES
    -- Hidden Mine Exterminate populations use documented nearby surface anchors because the cave geometry is absent.
    -- Marauders: hostile Algoroc Cartel solo creatures.
    (1020, 17427, 3312.12, -1010.51, -3850.91, 1, 0),
    (1020, 17429, 3315.12, -1010.51, -3845.91, 1, 0),
    (1020, 17432, 3321.12, -1010.51, -3845.91, 1, 0),
    (1020, 17427, 3324.12, -1010.51, -3850.91, 1, 0),
    (1020, 17429, 3318.12, -1010.51, -3855.91, 1, 0),
    -- Skeech: hostile Duskfall Cave solo creatures from Algoroc.
    (1021, 20978, 4081.05, -1052.72, -3874.28, 1, 0),
    (1021, 20979, 4084.05, -1052.72, -3869.28, 1, 0),
    (1021, 20978, 4090.05, -1052.72, -3869.28, 1, 0),
    (1021, 20979, 4093.05, -1052.72, -3874.28, 1, 0),
    (1021, 20978, 4087.05, -1052.72, -3879.28, 1, 0),
    -- Augmented creatures: hostile Algoroc Tract 3 solo variants.
    (1022, 21001, 4568.81, -1070.34, -4118.40, 1, 0),
    (1022, 21003, 4571.81, -1070.34, -4113.40, 1, 0),
    (1022, 21004, 4577.81, -1070.34, -4113.40, 1, 0),
    (1022, 21003, 4580.81, -1070.34, -4118.40, 1, 0),
    (1022, 21004, 4574.81, -1070.34, -4123.40, 1, 0),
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
