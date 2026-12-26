# Milestone 5: raiding and clans

**Status:** built 2026-12-26, and still to be played by the user. The user decided how hard raids are, what a clan shares, the safe area, the guns, the magic
and that there is no alarm. The other numbers were chosen by Claude, and are to be confirmed by playing.

**Goal:** what people build and bring home from the clouds is worth fighting over. Groups live and raid together,
walls can be broken with enough effort, and newcomers have one place where they are left alone. The decisions
behind this are in [DESIGN.md](../DESIGN.md).

## What you will be able to do

1. Found a clan of up to 8, and share houses, chests and doors with it.
2. Break into someone's base with axes, fire powder and cannons, while they mend and defend it.
3. Go to sleep knowing that your base is much harder to break while everyone in your clan is away.
4. Shoot a matchlock and fire a cannon, both strong, slow and loud.
5. Use the first magic, from staffs found only on islands.

## Rules and starting numbers

| Topic | Rule |
|---|---|
| Clans | Up to 8 members, with a name of its own. The cap is a number in the data files, so that an event can raise it |
| Joining | Whoever leads invites someone they have met, and that person accepts. Everyone can leave at any time, and the leader can send people away. If the leader leaves, whoever has been there longest leads |
| Sharing | What one member built, all may use, change and mend. It belongs to whoever built it, also beside someone else's house. Only beds go with the floor they stand on, and cellars with the house above. Members always know each other's names |
| Among members | Blows and arrows hurt members like anyone else, so accidents and betrayal can happen at any time |
| Leaving | Whoever left a clan can't join another for one hour. What they built stays theirs, and the others lose it |
| Damage to pieces | The same number as wear, from new to broken, so a neglected base is easier to break. A broken piece falls, with everything that relied on it |
| Toughness | Wood 400, stone 2000. Doors, chests and beds take half of that, and foundations twice as much. Fists and swords do nothing. An axe does 1 to wood and a pick 1 to stone, about twice a second, so a wooden wall lasts a bit over 3 minutes and a stone one over 15. Blows of the owners do no harm. Cellars have open stairs instead of hatches, so what protects one is the house above |
| Fire powder | A charge is set against a wall, burns for 8 seconds, and does 500 to everything built within 1 m, then less and less up to 2.5 m. A stone wall takes 4 of them, or 20 while its owners are away. People and animals lose up to 130 health within 4.5 m, unless a wall is between. Charges close to each other go off together. Whoever sets one hits their own base just as hard |
| Mending | Not within 60 seconds after a piece was last damaged |
| Asleep | 15 minutes after the last of an owner's clan went offline, their pieces take a fifth of the damage. Coming back ends that at once. Damage within the last 15 minutes puts it off, but does not end it once it has begun, so that logging out is no way out of a raid |
| Alarm | None. Only people near enough to see or hear an attack know of it |
| Safe area | 60 m around each start, as now. Nobody can be hurt or robbed there, whatever they carry, and nobody can build there. Nobody can break into anything from inside it either |
| Matchlock | 60 damage up to 60 m, and less beyond, down to a quarter from 120 m. 6 seconds to load with one powder and one stone shot, and it stays loaded until it is fired. Heard from 200 m. A shield lets half of a ball's damage through |
| Cannon | A large thing on wheels that is pulled like a cart, as heavy as one with 8 logs. 12 seconds to load with 4 powder and a stone ball, which stays in it. 400 to whatever or whoever it hits, so a stone wall takes 5 shots, or 25 while its owners are away. It turns 15 degrees to each side by itself, and has to be pulled around for more. Heard from 400 m. Nobody owns one, so whoever finds it can use it or take it away |
| What guns cost | Scales of stone beasts, planks and hide or fangs, at a workbench: 6 scales for a matchlock and 20 for a cannon |
| Powder | From saltpeter in caves, sulfur in the canyon and charcoal from a fire |
| Staff of fire | A bolt that flies like a slow arrow, for 45 damage and 8 to wood, also to your own. 30% of all stamina, and ready again after 1 second. Lasts 60 uses |
| Staff of wind | Throws back people and animals in front of you, up to 9 m away, and turns arrows around. It does no damage by itself, and does not stop balls of stone. 35% of all stamina, 2.5 seconds, 60 uses |
| Staff of wards | A dome of 4 m around where you stand, which takes the next 150 damage for everyone in it, enemies too. It lasts 12 seconds, and each player can have one. 60% of all stamina, 8 seconds, 25 uses |
| Staff of leaping | A jump of up to 8 m through the air, at once, up to 30 degrees upward, but never through walls. 45% of all stamina, 1.5 seconds, 80 uses |
| Cost of magic | Stamina, and the staff wears out and can't be mended. Staffs are only found in ruins and vaults on islands, and those from vaults have a trait, like other relics |

## Build order

Each step ends with something you can try, passing tests, a review and a commit.

| # | Step | Finished when |
|---|---|---|
| 1 (done) | **Clans.** Founding, inviting, leaving, sharing, saving | Members use each other's doors and chests, others can't, and it survives a restart |
| 2 (done) | **Breaking in.** Damage to pieces, fire powder, mending, toughness while away | A raid takes about as long as planned, awake and asleep, and nobody gets around the rules by logging out |
| 3 (done) | **Guns and cannons** | Shots land for a shooter with 100 ms of lag, and a cannon opens a stone wall |
| 4 (done) | **First magic** | Each staff is worth carrying, and none replaces a weapon |
| 5 (done) | **Review and full checks**, and new builds | Everything below passes |

## Checks

- **Server:** 200 players raiding one large base with cannons and powder. 99% of updates within 33 ms, and under 32 KB/s per player.
- **Fairness:** shots are judged by what the shooter saw, up to 200 ms back, like arrows.
- **Cheating:** the server alone decides damage, clans, who is safe, and what is loaded. Nobody is told about bases or clans they have no part in.
- **Saving:** nothing is lost or doubled when the server is killed in the middle of a raid or while a clan changes.

## Not in this part

- Clan radio, flags and events that raise the cap: later.
- Traders and hostile groups: Milestone 6.
- Better looks and sounds: after the gameplay works.

## Open questions

- Friends who are allowed to build at a base, but are not in its clan, do not count as its owners. So a base that belongs to someone who never
  comes back stays five times tougher, even while such friends live in it. Should they count?

- In the same way, a friend whom one member allowed can't open doors that other members built. Should one member's word count for the whole clan?

## Main risks

1. **Raids that are too easy** make building pointless, and raids that are too hard make bases vaults. How much
   powder a wall takes is the number to watch, compared with how long it took to build.
2. **Small groups.** If a clan of 8 rolls over everyone who plays alone, toughness and the cap need another look.
3. **Magic and guns** must not make bows and swords pointless. Guns are slow and loud on purpose, and staffs are rare and wear out.
4. **The safe area as a hiding place.** Loot from the clouds is safe there too, as decided. Watch whether people wait there with it.
