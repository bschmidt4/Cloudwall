# Milestone 6: the full mainland

**Status:** started 2026-12-26. The user decided what is marked as decided below. The other numbers were chosen by Claude, and are to be
confirmed by playing.

**Goal:** the mainland is large, varied and alive, so that there is always somewhere to go and something to do, even with few players online.
The decisions behind this are in [DESIGN.md](../DESIGN.md).

## What you will be able to do

1. Travel an 8 km land with eight regions, three of them new: swamp, jungle and volcanic land.
2. Start somewhere calm in the middle, and find more danger and better things the closer you get to the cliffs.
3. Tame and ride horses, follow old roads, and take a boat down a river.
4. Hide from lightning, sandstorms, blizzards, poison air and falling ash.
5. Meet wandering traders, sell what you found for coins, and take on jobs from them.
6. Attack camps of hostile people, and be ambushed by them on the road.
7. Join events that everyone nearby hears about, and get there first.

## Decided by the user

| Topic | Decision |
|---|---|
| Regions | The five there are, and swamp (poison, fog), jungle (heat, rain) and volcanic land (fire, rare materials) |
| Danger | Safe inland, and worse toward the edge |
| Old worlds | The 8 km land is a new world. Worlds on the 2 km land are kept, and still open with their old map |
| Travel | Horses to tame, roads and boats |
| Traders | They only wander, and are never safe. Protecting or robbing them is up to players |
| Payment | Coins, which are things with weight that are carried, stored, stolen and lost |
| Jobs | Repeatable ones, only from the traders you meet. Paid when you find a trader again |
| Events | Announced to everyone nearby. The first to do it wins |
| Hostile people | They hold camps and ambush the roads. They never attack bases |
| Weather | Lightning, sandstorms and blizzards, fog and poison air, ash and eruptions |
| Looks | Land and light only. People, animals and buildings stay simple for now |
| Friends of a clan | As in Milestone 5: only the clan counts for the toughness of a base, and one member's permission covers what that member built |

## Rules and starting numbers

| Topic | Rule |
|---|---|
| Land | About 3.6 to 4 km from the middle to the cliffs. Each region comes in several patches of 1 to 2 km. Meadow, forest and highlands lie in the middle, jungle and volcanic land only near the edge |
| Starts | Five, 500 to 1100 m from the middle, in meadow, forest and highlands |
| Danger | None up to 1.2 km from the middle, then rising up to 3.4 km. Out there, dangerous animals are half as many again, and up to half as strong again |
| Islands | As many for each kilometer of cliff as before, so 24 at a time |
| Swamp | Shallow water, dead trees and reeds. Hollows hold poison air, which takes 2 health a second from whoever breathes it without a mask or a remedy |
| Jungle | Dense and hot by day, with rain more often than not. Cats that wait in ambush |
| Volcanic land | Hot, day and night. Black glass and iron, which make the best tools and weapons that can be made |
| Horses | Live in meadow and highlands. Calmed by feeding, then ridden at 12 m/s, or 8 m/s with a cart. Anyone can take one that is not locked up |
| Roads | Lead from every start to every region. Walking on one is a tenth faster, and carts are slowed half as much |
| Boats | Made of planks and branches at a workbench, for two people and a few large things. They go where the river goes, and slowly against it |
| Traders | Walk the roads with a pack animal and a guard. They buy most things and sell a few, and what they have changes |
| Camps | Several in every region, more and stronger toward the edge. Whoever clears one gets its chests, and others move in some hours later |
| People in camps | 3 in a small camp, 6 in a middling one, and 10 with a chief in a large one. Their chest opens once all of them are dead. Others come after 3 hours, unless someone has built there |
| Ambushes | 16 at a time beside the roads, 2 to 4 people each, none within 600 m of where new players arrive. One that was beaten is replaced elsewhere after an hour |
| Events | A star falls, a huge animal appears, or robbers rest with what they stole. Each player hears of one about every 25 minutes, 250 to 700 m away, and has 15 minutes for it |

## Build order

Each step ends with something you can try, passing tests, a review and a commit.

| # | Step | Finished when |
|---|---|---|
| 1 (done) | **The large land.** Map in tiles, new layout, drawing it, old worlds | A client joins as fast as before, and the whole land can be crossed without a stutter |
| 2 (done) | **New regions and danger.** Climate, plants, animals, materials | Each region has a reason to go there and a reason to be careful |
| 3 (done) | **Strong weather** | Every kind gives a warning, and can be survived by someone prepared |
| 4 (done) | **Roads, horses and boats** | Riding is smooth with 100 ms of lag |
| 5 (done) | **Coins, traders and jobs** | Someone can earn coins, spend them and lose them |
| 6 (done) | **Hostile people and events** | One careful player can clear a small camp, and a group a large one |
| 7 (done) | **Land and light** | The regions can be told apart at a glance, at 60 frames a second |
| 8 (done) | **Review and full checks**, and new builds | Everything below passes |

## Checks

- **Server:** all load tests of Milestone 5 on the new land. 99% of updates within 33 ms, and under 32 KB/s per player.
- **Memory:** the server stays under 1 GB, and a client needs no more than 300 MB more than on the small land.
- **Cheating:** the server alone decides on trades, jobs, horses and loot. Nobody is told where camps, traders or horses are, unless they are near.
- **Saving:** coins, horses and jobs are neither lost nor doubled when the server is killed.
- **Old worlds:** a world saved on the 2 km land opens and plays as before.

## Not in this part

- Flying mounts and airships: Milestone 7.
- Treasure hunts and written stories: the user did not choose them for now.
- Better looks for people, animals and buildings: later.

## Main risks

1. **Emptiness.** 8 km with 20 players is a lonely place. Traders, camps and events have to fill it, and the roads should bring people together.
2. **Memory and loading.** The new map is 16 times as large, so nothing may read all of it at once.
3. **Finding a trader** to be paid could be tedious. Watch how long it takes, and add more traders before anything else.
4. **Riding with lag.** A horse is faster than anything on the ground so far.
