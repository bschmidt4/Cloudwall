# Milestone 2, part 3: a world that lasts

**Status:** finished 2026-12-26, except for playing it yourself. The numbers were chosen by Claude to keep going and are to be confirmed by playing.

**Goal:** the world can be lived in for months without a reset. Forests grow back, unattended buildings
crumble, and stone comes from underground once the boulders are gone. The decisions behind this are in
[DESIGN.md](../DESIGN.md).

## What you will be able to do

1. See seedlings spread from standing trees, and plant your own from the seeds of a felled one.
2. Watch rain, snow and wind pass over, and find shelter from them.
3. See your house wear in the weather, and repair it with a hammer and materials.
4. Dig tunnels out from your cellar and mine stone there, in private.
5. Explore natural caves with richer stone that everyone wants.

## Rules and starting numbers

| Topic | Rule |
|---|---|
| Seedlings | A cleared spot with grown trees within about 20 m gets a seedling after about a day. It is a full tree 8 hours later |
| Bare land | An area without any tree left stays bare until someone plants there |
| Seeds | Each trunk that is cut up gives 2. Right-click plants one, at most one tree in each 8 m square |
| Bases | Nothing spreads into a claim. Its people can plant there |
| Branches and stones | Ones picked up from the ground are back after 6 hours, or 1 hour near where new players arrive |
| Boulders | Never come back |
| Weather | Changes by region every 10 to 40 minutes, the same for everyone. Being out in rain makes you wet |
| Wear | Outside, wood lasts about 1 week and stone 3. Under a roof 4 times as long, underground without end. Mountains and canyon wear faster |
| Repairs | A hammer blow mends a piece for some of what it is made of. Large bases pay more for each piece |
| Loose foundations | Ones with nothing built on them or beside them last a day |
| Forgotten things | Logs rot after 14 days, carts and benches after 30 |
| Tunnels | Dug with a pick from a cellar, one 3 m block at a time, only under your own claim |
| Underground stone | Found in the walls of tunnels and caves. Lasts long, and refills slowly |

## Build order

Each step ends with something you can try, passing tests, and a commit.

| # | Step | Finished when |
|---|---|---|
| 1 | **Regrowth.** Seedlings, seeds and planting, branches and stones coming back | A cleared glade fills up again from its edge, also across restarts, and never inside a base |
| 2 | **Weather.** Rain, snow, storms, being wet, shelter | Two players see the same rain start, and only the one outside gets wet |
| 3 | **Wear and repairs** | An abandoned hut is gone after its week, and a repaired one isn't |
| 4 | **Tunnels and stone underground** | Two players dig a tunnel together, and it survives a restart |
| 5 | **Natural caves** | A cave can be found, entered, mined, and left again |
| 6 | **Review and full checks** | Everything below passes |

## Checks

- **Server:** the load test of part 2, with weather, wear and tunnels. 99% of updates within 33 ms, and under
  32 KB/s per player.
- **Game:** 60 fps at 1440p in heavy rain beside 2,000 pieces, and in a cave.
- **Cheating:** the server alone decides growth, wear, repairs and what may be dug.
- **Saving:** seedlings, wear, tunnels and how much stone is left survive a killed server.

## Not in this part

- Being robbed or raided through tunnels: Milestone 5.
- Dangerous creatures in caves: Milestone 3.

## Main risks

1. **Tunnels** are new ground for movement and physics. If they can't be made solid, cellars get mining
   rooms of a fixed shape instead.
2. **Too much upkeep** drives people away. Wear is a number in the data files.
