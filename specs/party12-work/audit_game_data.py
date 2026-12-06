"""Read-only Party 12 spell-data audit, run against the final client JSON exports."""

import json
import os
import sys


root = sys.argv[1] if len(sys.argv) > 1 else r"D:\NexusForever\data\json"


def load(name):
    with open(os.path.join(root, name), encoding="utf-8") as source:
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


def children(effect):
    if effect["EffectType"] == 26:
        return [effect["DataBits01"] if effect["TickTime"] else effect["DataBits00"]]
    if effect["EffectType"] == 19:
        return [effect["DataBits00"]]
    if effect["EffectType"] in (94, 96):
        return [effect[f"DataBits{i:02d}"] for i in (0, 2, 4, 6, 8)]
    return []


def contains_type(spell_id, wanted, visited=None):
    visited = set() if visited is None else visited
    if not spell_id or spell_id in visited:
        return False
    visited.add(spell_id)
    for effect in effects_by_spell.get(spell_id, []):
        if effect["EffectType"] in wanted:
            return True
        if any(contains_type(child, wanted, visited) for child in children(effect)):
            return True
    return False


periodic_heals = []
for effect in effects:
    if effect["EffectType"] != 26 or effect["TickTime"] <= 0:
        continue
    parent = spells.get(effect["SpellId"])
    child = effect["DataBits01"]
    if not parent or not contains_type(child, {10, 118}):
        continue
    base = bases.get(parent["Spell4BaseIdBaseSpell"], {})
    if base.get("ClassIdPlayer", 0) == 0:
        continue
    periodic_heals.append({
        "parent_spell4": parent["Id"],
        "parent_name": name(parent["Id"]),
        "base_id": parent["Spell4BaseIdBaseSpell"],
        "tier": parent.get("TierIndex"),
        "class_id": base.get("ClassIdPlayer"),
        "cast_method": base.get("CastMethod"),
        "cast_ms": parent.get("CastTime"),
        "cooldown_ms": parent.get("SpellCoolDown"),
        "global_cooldown": parent.get("GlobalCooldownEnum"),
        "spell_duration_ms": parent.get("SpellDuration"),
        "range": parent.get("TargetMaxRange"),
        "effect_id": effect["Id"],
        "target_flags": effect["TargetFlags"],
        "tick_ms": effect["TickTime"],
        "duration_ms": effect["DurationTime"],
        "child_spell4": child,
        "child_name": name(child),
        "parent_effects": [{
            "id": candidate["Id"],
            "type": candidate["EffectType"],
            "tick_ms": candidate["TickTime"],
            "duration_ms": candidate["DurationTime"],
            "phase_flags": candidate["PhaseFlags"],
        } for candidate in effects_by_spell.get(parent["Id"], [])],
    })


explicit_nonself = []
for spell in spells.values():
    base = bases.get(spell["Spell4BaseIdBaseSpell"], {})
    if base.get("ClassIdPlayer", 0) == 0:
        continue
    mechanic = mechanics.get(base.get("Spell4TargetMechanicId", 0), {})
    if mechanic.get("TargetType") == 0:
        continue
    if not any(effect["TargetFlags"] & 2 for effect in effects_by_spell.get(spell["Id"], [])):
        continue
    explicit_nonself.append({
        "spell4": spell["Id"],
        "name": name(spell["Id"]),
        "target_type": mechanic.get("TargetType"),
        "target_flags": mechanic.get("Flags"),
        "min_range": spell.get("TargetMinRange"),
        "max_range": spell.get("TargetMaxRange"),
        "vertical_range": spell.get("TargetVerticalRange"),
    })


print(json.dumps({
    "periodic_player_heals": periodic_heals,
    "periodic_player_heal_count": len(periodic_heals),
    "explicit_nonself_count": len(explicit_nonself),
    "explicit_nonself_zero_max_range_count": sum(row["max_range"] == 0 for row in explicit_nonself),
    "explicit_nonself_examples": explicit_nonself[:25],
    "party_heals": [{
        "spell4": spell_id,
        "name": name(spell_id),
        "base": spells[spell_id]["Spell4BaseIdBaseSpell"],
        "target_type": mechanics.get(bases[spells[spell_id]["Spell4BaseIdBaseSpell"]]["Spell4TargetMechanicId"], {}).get("TargetType"),
        "target_flags": mechanics.get(bases[spells[spell_id]["Spell4BaseIdBaseSpell"]]["Spell4TargetMechanicId"], {}).get("Flags"),
        "range": spells[spell_id].get("TargetMaxRange"),
        "effects": [{"id": effect["Id"], "type": effect["EffectType"], "target_flags": effect["TargetFlags"]}
                    for effect in effects_by_spell.get(spell_id, [])],
    } for spell_id in (41333, 41382, 58841, 70975)],
}, indent=2, ensure_ascii=False))
