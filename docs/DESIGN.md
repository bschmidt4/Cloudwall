# Cloudwall design decisions

One shared survival world. A central mainland for surviving, building and raiding. At its edge the
world drops away into a bottomless void, and one-of-a-kind cloud islands drift past carrying the
best loot in the game.

This file records what has been decided. Change it when a decision changes.

## Core decisions

| Topic | Decision |
|---|---|
| World | One shared world, never resets, 100-200 online at launch, queue when full |
| PvP | Safe start area, then danger rises outward to the clouds |
| Raiding | Always possible, but bases become much tougher once all owners have been offline a while |
| Death | Drop everything carried |
| Logging out | The body stays asleep in the world |
| Cloud travel | Glider, grapples and wind, flying mounts, airships (built in that order) |
| Islands | Drift past and are gone forever. Open to everyone. Temporary camps only |
| Permanent powers | Stack, with shrinking gains and a ceiling |
| Building | Snap-together pieces, earthworks, and hatches into cellar rooms |
| Upkeep | Grows with base size. Unpaid bases decay |
| Combat | Third-person melee and bows, plus magic, technological items, archaic guns and cannons |
| Survival | Hunger and thirst meters, food buffs, heat/cold/weather, stamina for climbing and gliding |
| Clans | Up to 8. Special events can raise the cap temporarily |
| Domination | Purely emergent, no formal system |
| Mainland | 8 km, generated once then hand-polished, starting from a 2 km test area |
| NPCs | Traders, quest givers, hostile factions, recruitable helpers |
| Puzzles | Physics, elements and wind, runes and logic, group puzzles |
| Look | Cel-shaded and painterly, using only original or licensed assets |
| Business | Buy once, Early Access on Steam |

## Working defaults (not yet confirmed by playtests)

- Falling into the void destroys what you carry.
- Permanent powers top out at about +30% per stat.
- The safe area only protects newcomers. Anyone carrying cloud loot can be attacked there.
- Being asleep on an island when it leaves means being lost with it.
- Hunger and thirst can kill. Good cooking adds buffs on top.
- Windows first, Steam Deck later.
- Harsh rules are settings in `game/data/`, not code.

## Technical rules

- The server decides everything. Clients send inputs and requests, never results.
- Players are only told about things near them.
- Anything on a moving island or airship is stored relative to it.
- Island shapes come from a seed that clients know. Loot and puzzle answers come from a seed that
  only the server knows.
- `src/Cloudwall.Shared` must never reference Godot, so bots and tests can run without the engine.
- Mainland and sky code stay separate, so they can move to different servers later.

## Pinned versions

| Tool | Version |
|---|---|
| Godot (.NET) | 4.8 stable |
| .NET SDK | 10.0 (LTS) |
| Terrain3D | 1.1.0, not added yet: decide when the land grows to 2 km |
