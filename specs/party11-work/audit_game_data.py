"""Read-only Party 11 audit of the final WildStar client table JSON/TBL exports."""

import json
import os
import struct
import sys


ROOT = sys.argv[1] if len(sys.argv) > 1 else r"D:\NexusForever\data"
JSON_ROOT = os.path.join(ROOT, "json")
TBL_ROOT = os.path.join(ROOT, "tbl")


def load(name):
    with open(os.path.join(JSON_ROOT, name), encoding="utf-8") as source:
        return json.load(source)


text = load("text.json")
mechanics = {row["Id"]: row for row in load("Spell4TargetMechanics.json")}
bases = {row["Id"]: row for row in load("Spell4Base.json")}
spells = {row["Id"]: row for row in load("Spell4.json")}
effects = load("Spell4Effects.json")
effects_by_spell = {}
for effect in effects:
    effects_by_spell.setdefault(effect["SpellId"], []).append(effect)


def name(spell_id):
    spell = spells.get(spell_id, {})
    base = bases.get(spell.get("Spell4BaseIdBaseSpell", 0), {})
    return text.get(str(base.get("LocalizedTextIdName", 0))) or spell.get("Description") or f"Spell4 {spell_id}"


def describe(spell_id):
    spell = spells.get(spell_id, {})
    base = bases.get(spell.get("Spell4BaseIdBaseSpell", 0), {})
    mechanic = mechanics.get(base.get("Spell4TargetMechanicId", 0), {})
    return {
        "id": spell_id,
        "name": name(spell_id),
        "description": spell.get("Description", ""),
        "base_id": spell.get("Spell4BaseIdBaseSpell", 0),
        "class_id": base.get("ClassIdPlayer", 0),
        "target_type": mechanic.get("TargetType"),
        "target_flags": mechanic.get("Flags"),
        "cast_method": base.get("CastMethod"),
        "spell_duration": spell.get("SpellDuration", 0),
        "channel_max_time": spell.get("ChannelMaxTime", 0),
        "target_max_range": spell.get("TargetMaxRange", 0),
    }


def proxy_children(effect):
    kind = effect["EffectType"]
    if kind == 26:
        return [effect["DataBits01"] if effect["TickTime"] else effect["DataBits00"]]
    if kind == 19:
        return [effect["DataBits00"]]
    if kind in (94, 96):
        return [effect[f"DataBits{index:02d}"] for index in (0, 2, 4, 6, 8)]
    return []


def has_heal(spell_id, visited=None):
    visited = set() if visited is None else set(visited)
    if not spell_id or spell_id in visited:
        return False
    visited.add(spell_id)
    for effect in effects_by_spell.get(spell_id, []):
        if effect["EffectType"] in (10, 118):
            return True
        children = [child for child in proxy_children(effect) if child in spells]
        if effect["EffectType"] == 96:
            if children and all(has_heal(child, visited) for child in children):
                return True
        elif any(has_heal(child, visited) for child in children):
            return True
    return False


def effect_has_heal(effect, visited=None):
    if effect["EffectType"] in (10, 118):
        return True
    visited = set() if visited is None else set(visited)
    children = [child for child in proxy_children(effect) if child in spells]
    if effect["EffectType"] == 96:
        return bool(children) and all(has_heal(child, visited) for child in children)
    return any(has_heal(child, visited) for child in children)


def effect_tree(spell_id, visited=None):
    visited = set() if visited is None else visited
    if not spell_id or spell_id in visited:
        return []
    visited.add(spell_id)
    result = []
    for effect in effects_by_spell.get(spell_id, []):
        result.append(effect)
        for child in proxy_children(effect):
            result.extend(effect_tree(child, visited))
    return result


player_spells = [
    spell_id for spell_id, spell in spells.items()
    if bases.get(spell.get("Spell4BaseIdBaseSpell", 0), {}).get("ClassIdPlayer", 0) != 0
]
self_explicit = []
beneficial_explicit = []
for spell_id in player_spells:
    spell = spells[spell_id]
    base = bases[spell["Spell4BaseIdBaseSpell"]]
    mechanic = mechanics.get(base["Spell4TargetMechanicId"], {})
    explicit_without_caster = any(
        effect["TargetFlags"] & 2 and not effect["TargetFlags"] & 1
        for effect in effects_by_spell.get(spell_id, [])
    )
    if explicit_without_caster and mechanic.get("TargetType") == 0:
        self_explicit.append(spell_id)
    if any(
        effect["TargetFlags"] & 2 and not effect["TargetFlags"] & 1 and effect_has_heal(effect)
        for effect in effects_by_spell.get(spell_id, [])
    ):
        beneficial_explicit.append(spell_id)

periodic_zero = [
    effect for effect in effects
    if effect["EffectType"] == 26 and effect["TickTime"] > 0 and effect["DurationTime"] == 0
]
periodic_duration = [
    effect for effect in effects
    if effect["EffectType"] == 26 and effect["TickTime"] > 0 and effect["DurationTime"] > 0
]


def class_tagged_parent(effect):
    spell = spells.get(effect["SpellId"], {})
    return bases.get(spell.get("Spell4BaseIdBaseSpell", 0), {}).get("ClassIdPlayer", 0) != 0

implicit_heal_roots = []
for spell_id in player_spells:
    if not has_heal(spell_id):
        continue
    if any(effect["TargetFlags"] & 4 and effect_has_heal(effect) for effect in effects_by_spell.get(spell_id, [])):
        implicit_heal_roots.append(spell_id)

finding1_union = set(self_explicit) | set(beneficial_explicit)


def proxy_description(effect):
    parent = describe(effect["SpellId"])
    child_id = effect["DataBits01"]
    return {
        "effect_id": effect["Id"],
        "parent": parent,
        "periodic_spell": describe(child_id) if child_id in spells else {"id": child_id, "name": "missing"},
        "tick_ms": effect["TickTime"],
        "duration_ms": effect["DurationTime"],
        "floor_ticks": effect["DurationTime"] // effect["TickTime"] if effect["DurationTime"] else None,
    }


with open(os.path.join(TBL_ROOT, "SpellLevel.tbl"), "rb") as source:
    header = struct.unpack("<II11Q", source.read(96))
    record_size = header[4]
    record_count = header[7]
    record_offset = header[9]
    source.seek(96 + record_offset)
    spell_levels = [struct.unpack("<IIIIIf", source.read(record_size)[:24]) for _ in range(record_count)]

learnable_spell_ids = {row[4] for row in spell_levels}
learnable_self_explicit = sorted(set(self_explicit) & learnable_spell_ids)
learnable_beneficial_explicit = sorted(set(beneficial_explicit) & learnable_spell_ids)


def abilities_at_level(class_id, level_limit):
    result = []
    for row_id, row_class_id, level, prerequisite_id, spell_id, cost in spell_levels:
        if row_class_id != class_id or level > level_limit:
            continue
        item = describe(spell_id)
        item.update({"learn_level": level, "effects": [
            {
                "type": effect["EffectType"],
                "target_flags": effect["TargetFlags"],
                "mode": effect["DataBits00"] if effect["EffectType"] == 46 else None,
                "threat": effect["DataBits02"] if effect["EffectType"] == 46 else None,
                "threat_multiplier": effect["ThreatMultiplier"],
            }
            for effect in effect_tree(spell_id)
        ]})
        result.append(item)
    return result


engineer_level7 = abilities_at_level(2, 7)
warrior_level7 = abilities_at_level(1, 7)
medic_level7 = abilities_at_level(4, 7)

result = {
    "source": ROOT,
    "counts": {
        "player_spell4": len(player_spells),
        "player_self_explicit_without_caster": len(self_explicit),
        "player_healing_explicit_without_caster": len(beneficial_explicit),
        "player_self_or_healing_explicit_without_caster": len(finding1_union),
        "periodic_proxy_no_duration_rows": len(periodic_zero),
        "periodic_proxy_no_duration_player_rows": sum(class_tagged_parent(effect) for effect in periodic_zero),
        "periodic_proxy_no_duration_nonplayer_rows": sum(not class_tagged_parent(effect) for effect in periodic_zero),
        "periodic_proxy_no_duration_parent_spells": len({effect["SpellId"] for effect in periodic_zero}),
        "periodic_proxy_with_duration_rows": len(periodic_duration),
        "periodic_proxy_with_duration_player_rows": sum(class_tagged_parent(effect) for effect in periodic_duration),
        "periodic_proxy_with_duration_nonplayer_rows": sum(not class_tagged_parent(effect) for effect in periodic_duration),
        "periodic_proxy_with_duration_parent_spells": len({effect["SpellId"] for effect in periodic_duration}),
        "player_implicit_heal_roots": len(implicit_heal_roots),
        "engineer_spells_learned_by_level7": len(engineer_level7),
        "learnable_self_explicit_without_caster": len(learnable_self_explicit),
        "learnable_healing_explicit_without_caster": len(learnable_beneficial_explicit),
    },
    "self_explicit": [describe(spell_id) for spell_id in self_explicit],
    "beneficial_explicit": [describe(spell_id) for spell_id in beneficial_explicit],
    "learnable_self_explicit": [describe(spell_id) for spell_id in learnable_self_explicit],
    "learnable_beneficial_explicit": [describe(spell_id) for spell_id in learnable_beneficial_explicit],
    "periodic_proxy_no_duration": [proxy_description(effect) for effect in periodic_zero],
    "periodic_proxy_with_duration": [proxy_description(effect) for effect in periodic_duration],
    "implicit_heal_roots": [describe(spell_id) for spell_id in implicit_heal_roots],
    "engineer_level7": engineer_level7,
    "warrior_level7": warrior_level7,
    "medic_level7": medic_level7,
}
print(json.dumps(result, indent=2, ensure_ascii=False))
