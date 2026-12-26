# Milestone 2, part 1: gathering and building

**Status:** waiting for approval.

**Goal:** arrive with nothing, fell trees, haul logs, craft pieces, and build a house with friends that
is still there after a restart. The decisions behind this are in [DESIGN.md](../DESIGN.md).

## What you will be able to do

1. Pick up branches and loose stones, and make a stone axe, pick, shovel and hammer by hand.
2. Fell a tree. It topples, then you cut it into logs. Break boulders into stones.
3. Carry a log on your shoulder, load a cart, or cut logs into planks for your pack.
4. Build a workbench, and craft walls, floors and more there from materials you have found.
5. Carry or cart the pieces to the site and snap them together.
6. Lock doors, store things in chests, and allow people you have met to build with you.

## Rules and starting numbers

All of these live in data files in `game/data/`, so they are quick to change after you play.

| Topic | Rule |
|---|---|
| Pack | 24 slots and 40 kg. Going over the weight slows you, up to a hard stop at 60 kg |
| Tools | Wear out with use and can be repaired at a workbench |
| Tree | 6-10 axe hits, fewer if you hit the notch. Gives 2-4 logs |
| Carrying | One log or large piece: walking speed only. No sprinting, climbing, swimming or fighting |
| Cart | Holds 8 logs or large pieces. Can't go up steep slopes or into deep water. Anyone can take it |
| Planks | One log makes 4 planks, on the spot in about 10 seconds or faster at a workbench |
| Pieces | 3 m grid: foundation, wall, window wall, doorway and door, floor, stairs, roof, pillar, and hatch |
| Materials | Wood and stone. Stone needs a stone foundation below it |
| Support | Full strength on the ground, weaker with each piece away from it. Too weak falls down |
| Climbing | Wooden walls can be climbed, stone can't |
| Claims | 10 m around each piece. Only the owner and allowed people may build or dig there |
| Taking down | Everything back for 10 minutes, then half |
| Start points | Nobody may build or dig within 60 m, so nobody can wall in new players |
| Cellars | Now a hatch piece with a real cost, which replaces the free test version |

## Build order

Each step ends with something you can try, passing tests, and a commit.

| # | Step | Finished when |
|---|---|---|
| 1 | **Risk test: loose logs.** The server simulates falling and rolling logs, and only moving ones are sent | 2,000 logs lying around and 30 rolling, with 200 players, stays inside the limits below |
| 2 | **Items and pack.** Data files, slots and weight, dropping and picking up, saving | Killing the server mid-trade never loses or copies an item |
| 3 | **Gathering.** Tools, felling, logs, boulders, planks | Two players see the same tree fall and the same logs |
| 4 | **Carrying and carts** | Hauling is smooth with 100 ms lag and 2% loss |
| 5 | **Crafting.** By hand and at a workbench, with recipes revealed by finding materials | A new player can work out how to reach a workbench without help |
| 6 | **Building.** Snapping, support, claims, permissions, doors, chests, hatches, taking down | Two players build a two-story house with a cellar, and it survives a restart |
| 7 | **Review and full checks.** Independent review, fixes, load tests, then your playtest | Everything below passes |

**If the log test fails:** trees fall as a fixed animation and logs land in set places beside the stump.
You would still carry and cart them, but they wouldn't roll.

## Checks

- **Server:** 200 simulated players, 20,000 building pieces and 2,000 loose logs. 99% of updates within
  33 ms, and under 32 KB/s per player.
- **Game:** 60 fps at 1440p on the RX 6700 XT beside a 2,000-piece base.
- **Cheating:** the server checks reach, cost, claims, support and carrying limits. Tests cover each.
- **Saving:** items, trees, logs, carts and buildings are saved in one step, so a crash can't leave half
  a trade. Tested by killing the server at random moments.

## Technical changes

- `src/Cloudwall.Shared/`: item, recipe and piece definitions; support and claim rules; carrying as
  part of predicted movement; collisions report whether a surface can be climbed.
- `src/Cloudwall.Server/`: one system for world objects (logs, carts, chests, pieces), sent by distance
  like players are.
- `src/Cloudwall.Storage/`: tables for objects, items and removed trees, with a version number so later
  updates can convert old saves.
- `game/`: pack, crafting and building screens, with simple placeholder art.

## Not in this part

- Forests regrowing, underground stone, caves, weather wear and repairs: part 3. Until then, cut trees
  and broken boulders stay gone.
- Hunger, cold and food: part 2.
- Damaging other people's buildings: Milestone 5. Clans also arrive then.
- Test worlds may be wiped between milestones. "Never resets" begins with the public launch.

## Main risks

1. **Loose logs** are the hardest part to keep smooth online, so they are tested first.
2. **Hauling may feel slow.** You chose physical logs and pre-made pieces, so a house means many trips.
   A small hut should take about 20 minutes alone. If playtests say it drags, we raise what a log gives
   and what a cart holds before changing the rules.
3. **Building screens** take many small adjustments to feel good. Expect a round of changes after you play.
