# Milestone 3: combat and death

**Status:** done 2026-12-26, all checks passed. Still to be played by people. Everything under "Rules and starting numbers" was chosen by Claude to keep going,
and is to be confirmed by playing. Anything there can still change.

**Goal:** the world is dangerous. People fight each other and wild creatures with weapons they made, lose what
they carry when they die, and are never entirely safe while they sleep. The decisions behind this are in
[DESIGN.md](../DESIGN.md).

## What you will be able to do

1. Make a club, spear, sword and shield, and fight with timing: strike, hold back, block and dodge.
2. Get hurt by falls and by rolling logs.
3. Shoot a bow at something that moves, and pick your arrows up again.
4. Log out and leave your body asleep, where others can find it. Build a bed and wake up there after dying.
5. Meet wolves, boars, bears and two more creatures, each with its own way of fighting, and some of them in caves.

## Rules and starting numbers

| Topic | Rule |
|---|---|
| Health | 100, as now. Hunger, cold and wounds all take from the same health |
| Healing | Comes back slowly as now, but not in the first 10 seconds after being hurt. Some meals heal faster |
| Strikes | Every strike costs stamina. Holding the button makes a heavy strike: twice the damage, slower, and it breaks a block |
| Weapons | Fists 5, tools 10, club 18, spear 16 with longer reach, sword 24. Four to six good hits decide a fight |
| Blocking | Right button with a weapon or shield in hand. Costs stamina for each blow stopped. A block in the last moment makes the attacker stagger |
| Dodging | A quick step to any side, for stamina. Nothing hits during the first part of it |
| Armor | Hide clothes from animals take away a little, and wear out from blows |
| Bows | Draw for up to a second for full strength. Arrows fly in an arc, take time to arrive, and can often be picked up again |
| Fair hits | Judged by what the attacker saw, up to 200 ms back, as now |
| Falls | Harmless up to 4 m, deadly from about 16 m. Water breaks a fall |
| Rolling logs | Knock down and hurt by their speed, also whoever set them off |
| Near the start | Players can't hurt each other within 60 m of where new players arrive. The real safe area comes with Milestone 5 |
| Death | Everything carried and worn lies in one bag for 60 minutes. Falling into the void still destroys it |
| Beds | One for each person, on a floor. They wake up there, and have to wait 5 minutes before it works again |
| Sleeping bodies | Stay in the world while logged out, can be hurt, killed and robbed, and are as safe as the house around them |
| Creatures | Leave alone whoever keeps their distance, except at night and in caves. They don't enter closed houses |

## Creatures

| Creature | Where | How it fights | Leaves behind |
|---|---|---|---|
| Boar | Meadow and forest | Charges in a straight line, then is slow to turn | Much meat, a thick hide |
| Wolf | Forest and highlands, more at night | Hunts in twos and threes, circles, flees when alone | Meat, a hide, fangs |
| Bear | Mountains and forest | Rare, very strong, slow to give up. A fire keeps it away | Meat, a large fur |
| Scorpion | Canyon | Holds up its claws. Its sting works on for a while | Shell, poison |
| Cave crawler | Natural caves | Waits on the ceiling, drops onto whoever passes | Stone scales |

## Build order

Each step ends with something you can try, passing tests, a review and a commit.

| # | Step | Finished when |
|---|---|---|
| 1 | **Wounds.** Damage between players, being hurt and healing, falls, rolling logs, what killed you | Two lagged players fight with fists and tools, and both see the same health and the same winner |
| 2 | **Weapons.** Club, spear, sword, shield, heavy strikes, blocking, dodging, hide armor | Each choice beats another, and none always wins |
| 3 | **Bows** | An archer with 100 ms of lag hits a runner they aimed at correctly |
| 4 | **Sleeping bodies and beds** | A body survives a restart, can be robbed, and its owner wakes up in the right place |
| 5 | **Creatures** | Each can be beaten by one careful player with a spear, and kills a careless one |
| 6 | **Review and full checks** | Everything below passes |

## Checks

- **Server:** 200 players fighting in one crowd with 300 creatures. 99% of updates within 33 ms, and under
  32 KB/s per player.
- **Fairness:** hits land for an attacker with 200 ms of lag, and nobody is hit long after reaching cover.
- **Cheating:** the server alone decides hits, damage, stamina, arrows and loot.
- **Saving:** nothing is lost or doubled when the server is killed in the middle of a fight, a death or a robbery.

## Not in this part

- Damage to buildings, clans, the full safe area, magic, guns and cannons: Milestone 5.
- Better looks and sounds: after the gameplay works.

## Main risks

1. **Lag.** Blocking and dodging in the last moment is hard to judge fairly. If it can't be made to feel right,
   both become less exact and more forgiving.
2. **Sleeping bodies** may drive people away. How much a sleeper loses is a number in the data files.
