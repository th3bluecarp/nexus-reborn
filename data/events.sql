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

DELETE FROM `public_event_objective_unit` WHERE `objectiveId` IN (978, 979, 218, 60, 61);

-- Creature ids below come from Tower Creature2 descriptions/names: Purifier Mark I 21009,
-- Purifier Mark II 21571, Demonroot Stumpkin 22287, Rockgnasher Canimid 21809, Stalagmight 18628.
-- TODO Part A: objective 978 creature 21009 position x/y/z, count-to-spawn and respawnSeconds.
-- TODO Part A: objective 979 creature 21571 position x/y/z, count-to-spawn and respawnSeconds.
-- TODO Part A: objective 218 creature 22287 position x/y/z, count-to-spawn and respawnSeconds.
-- TODO Part A: objective 60 creature 21809 position x/y/z, count-to-spawn and respawnSeconds.
-- TODO Part A: objective 61 creature 18628 position x/y/z, count-to-spawn and respawnSeconds.
