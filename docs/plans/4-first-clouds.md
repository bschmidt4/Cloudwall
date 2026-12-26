# Milestone 4: first clouds

**Status:** done 2026-12-26, all checks passed. Still to be played by people. Everything under "Rules and starting numbers" was chosen by Claude to keep going,
and is to be confirmed by playing. Anything there can still change.

**Goal:** the first playable version of the whole idea. Survive on land, make a glider, cross to an island nobody has
seen before, solve what is on it, fight others for what it holds, and get home before it drifts away. The decisions
behind this are in [DESIGN.md](../DESIGN.md).

## What you will be able to do

1. Stand at the edge and see islands come, drift past close to the cliff, and leave for good.
2. Make a glider, jump, and land on one. Ride a column of wind back up and glide home.
3. Explore an island with its own shape, plants, ruins, animals and name.
4. Solve rune and wind puzzles that open its vault.
5. Carry home relics with traits of their own, and powers that stay with you for good.
6. Talk to whoever is near by voice.

## Rules and starting numbers

| Topic | Rule |
|---|---|
| How many | 6 islands at once, at different places around the mainland. When one leaves, another comes somewhere else |
| Path | A straight line at 0.7 m/s that comes within 40 to 60 m of the cliff. About 8 to 20 minutes within reach |
| Size | 55 to 85 m from the middle to the edge |
| Height | About 20 m below the lowest cliff it passes, so that gliding there from the edge always works |
| Leaving | A horn sounds 3 minutes before it is out of reach, and again at 1 minute. Whoever stays aboard is lost with it, asleep or awake |
| Glider | Made at a workbench from hides, branches and planks. Opens with jump in the air. Sinks 1 m for each 6 m forward and costs stamina: a full bar lasts 50 seconds |
| Out of stamina | The glider sinks three times as fast, and lands softly. Over the void that is usually the end |
| Wind columns | Every island has one that lifts a glider 30 m above the highest cliff it passes, enough to reach the mainland. Riding it costs no stamina |
| Building | None on islands, and no digging. Campfires are allowed, and leave with the island |
| Dying there | Everything carried lies in a bag on the island, until it leaves |
| Peace | None. Everyone can be attacked on an island |
| Puzzles | One main puzzle for each island, which opens the vault. Everyone aboard can take part, and whoever opens the vault still has to hold on to what is in it |
| Relics | Known items with one or two traits, such as lighter, sharper, longer lasting. They wear out and can be lost like anything else |
| Powers | One essence in each vault. Using it adds to health, stamina, running, gliding or carrying for good. Each one of a kind adds less than the last, and none ever adds up to more than 30% |
| Server restarts | Islands go on where they were, with what was already solved and taken. They don't move while the server is off |

## Build order

Each step ends with something you can try, passing tests, a review and a commit.

| # | Step | Finished when |
|---|---|---|
| 1 | **Islands that come and go.** Paths, many shapes, saving, horn, being lost with one | Islands pass the cliffs at a reachable distance all around the mainland, and survive a restart |
| 2 | **Glider and wind** | A player with 100 ms of lag crosses to an island and back home |
| 3 | **Life on islands.** Plants, stones, ruins, chests, animals, bags and campfires | Everything on an island stays in place on it, for everyone, while it moves |
| 4 | **Puzzles.** Runes and wind, and a vault | A program solves 10,000 generated puzzles of each kind, and no answer is ever sent to a client |
| 5 | **Relics and powers** | They survive a restart, nothing is doubled, and no power goes over its ceiling |
| 6 | **Voice** | Two clients hear each other fade with distance, and 200 players stay under the limits |
| 7 | **Review and full checks**, and new builds for a playtest with friends | Everything below passes |

## Checks

- **Server:** 200 players, 60 of them on one island. 99% of updates within 33 ms, and under 32 KB/s per player without voice.
- **Fairness:** islands, gliders and wind feel smooth with 100 ms of lag and 2% packet loss.
- **Cheating:** the server alone decides what is solved, opened and taken. Loot and answers never reach a client early.
- **Saving:** nothing is lost or doubled when the server is killed while a vault is opened or an island leaves.

## Not in this part

- Grapples, flying mounts, airships, sky pirates and group puzzles: Milestone 7.
- Magic, guns and the full safe area, including attacks on whoever carries cloud loot near the start: Milestone 5.
- Traders and people to talk to: Milestone 6.

## Main risks

1. **Is it fun?** This is the point to find out, with a few friends, before the full world is built.
2. **The way back.** If too many first trips end in the void, the wind gets stronger or the islands come closer.
3. **Empty islands.** Shapes, ruins and puzzles must combine into places that feel different, not only look different.
