# TopDown Engine — reference notes

Condensed notes on every page of the official documentation
(<https://topdown-engine-docs.moremountains.com/>), one file per page, same filenames as the source.

**These are paraphrased notes, not a mirror.** The vendor's prose is copyrighted; what is kept here
is the technical substance — class names, inspector fields, API calls, setup order. Follow the link
at the top of each file for the authoritative wording, and the separate API docs for full method
signatures.

**Version:** the live docs describe TopDown Engine v5.0 on Unity 6000.5. This project vendors
**v4.1 on Unity 2022.3.44f1**. Class names were spot-checked against the vendored copy, but field
names and defaults can differ. `Assets/TopDownEngine/` wins over these notes.

Most files end with a **Slickline note** recording what this project actually does with that system
— usually including what it deliberately does not use, and why.

## Overview

| Page | |
| --- | --- |
| [Introduction](introduction.md) | What the asset is, pipeline support, upgrade procedure |
| [Install](install.md) | Import steps, dependencies, empty-project rule |
| [Contents of the asset](contents-of-the-asset.md) | Folder layout, demo scene list |
| [Minimal scene requirements](minimal-scene-requirements.md) | The objects a scene needs — **and the one this project omits** |
| [FAQ](faq.md) | Install, input, licence, performance |
| [Recipes](recipes.md) | ~35 short how-tos, exact field values |

## Agents

| Page | |
| --- | --- |
| [How to create a character](how-to-create-character.md) | Component stack, hierarchy, AutoBuild |
| [Adding a character to a level](adding-character-level.md) | PlayerPrefabs vs SceneCharacters |
| [Character classes](character-classes.md) | Character, TopDownController, physics setup |
| [Character abilities](character-abilities.md) | Ability lifecycle, permissions, full built-in list |
| [Health & damage](health-and-damage.md) | Health, DamageOnTouch, damage types, resistances |
| [Animations](animations.md) | Animator parameter list, debug order |
| [Advanced AI](advanced-ai.md) | AIBrain model, every AIAction and AIDecision |
| [Weapons](weapons.md) | Weapon types, aim, ammo, combos, IK |
| [Inventory](inventory.md) | Inventory Engine binding |

## General

| Page | |
| --- | --- |
| [Creating your own game](creating-your-own-game.md) | Folder split, extend-don't-edit, asmdefs |
| [Input](input.md) | InputManager, PlayerID, mobile, new Input System |
| [Scenes](scenes.md) | Loading modes, entry points, procedural generation |
| [Managers](managers.md) | GameManager, LevelManager, sound, saves |
| [Collisions](collisions.md) | Required layers, physics matrix, no tags |
| [Respawn](respawn.md) | Death flow, checkpoints, autorespawn |
| [Loot](loot.md) | Loot tables, drop weights |
| [Multiplayer](multiplayer.md) | Local multiplayer, camera modes |
| [Rooms](rooms.md) | Room, teleporters, Cinemachine zones |
| [Moving platforms](moving-platforms.md) | Paths, cycle modes |
| [Feedback](feedback.md) | MMF_Player, shake, flash, time control |
| [UI](ui.md) | GUIManager, HUD, health bars, dialogue |
| [Events](events.md) | MMEventManager, event types, listener pattern |
| [Achievements](achievements.md) | Lists, rules, unlock API |
| [Cameras](cameras.md) | Cinemachine rig, confiner, isometric |
| [Keys, doors and chests](keys-doors-and-chests.md) | KeyOperatedZone, chests |
| [Save and load](save-and-load.md) | MMSaveLoadManager, persistence |

## What Slickline actually uses

Short version, for orientation:

- **Used:** `Character` + `TopDownController2D` + `CharacterMovement`, `CharacterAbility` (all four
  Slickline abilities), `Health` and its API, typed damage through a `DamageResistanceProcessor`
  per character, one `MMF_Player` on the death feedback slot, `GameManager`, two `InputManager`s
  with `PlayerID`s, engine layers.
- **Deliberately not used:** `LevelManager` (and therefore checkpoints, respawn, entry points),
  `Weapon` and its subclasses, `MMHealthBar` / `GUIManager`, feedbacks for per-hit juice,
  Cinemachine, the event bus, inventory, loot, achievements, saves, rooms, AI.

Each deviation is argued at the bottom of its page and in `SYSTEM-NOTES.md`.
