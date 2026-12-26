# Milestone 2, part 2: staying alive

**Status:** started without a separate question round, as asked on 2026-12-25. Everything marked
"default" was chosen by Claude. Change any of it after playing.

**Goal:** days and nights pass, people get hungry, thirsty, cold and hot, and the land gives them
what they need to deal with it. The decisions behind this are in [DESIGN.md](../DESIGN.md).

## What you will be able to do

1. See the sun rise and set, and feel the cold of the night, the mountains and the heat of the canyon.
2. Drink from rivers and lakes, and carry water in a flask.
3. Pick berries, mushrooms, roots and herbs. They grow back.
4. Make a campfire, feed it wood, warm up beside it, and cook anything on it. Good mixes get a name
   and are remembered.
5. Hunt rabbits and fowl, fish, and grow crops in your own garden.
6. Sew a fur cloak for the mountains and a straw hat for the canyon.

## Rules and starting numbers

All of these live in `game/data/`.

| Topic | Rule | Chosen by |
|---|---|---|
| Day | 60 minutes: 45 light, 15 dark. It goes on while the server is off | You, the last part default |
| Stomach | A full one lasts 60 minutes, water 40. Both stop while logged out | You |
| Health | 100. Empty stomach or water takes 100 in 10 minutes, both at once in 5. It comes back in 5 minutes while fed and watered | Default |
| Warmth | Strong cold or heat fills a meter in about 3 minutes. Once full, health goes in about 4 | Default |
| Cold | Mountains always, highlands and forest at night, any water worse. Warmth comes from fire, clothing, a roof with walls, and hot food | Default |
| Heat | Canyon by day. Shade, water, a straw hat and cool food help | Default |
| Dying | Leaves a bag with everything, like drowning does | You |
| Wild food | Grows back 60 minutes after it is picked, nobody needs to be near | Default |
| Campfire | 5 stones and 4 branches by hand. A branch burns 3 minutes, a plank 6, up to 60. Anyone can use any fire | Default |
| Cooking | 1 to 5 ingredients, 5 seconds. Cooked food fills half as much again as raw, and mixes add effects | Default |
| Effects | Warming, cooling, or tireless (stamina returns faster). One at a time, for 3 to 15 minutes. The newest replaces the last | Default |
| Animals | Rabbits and fowl flee at 8 m and die in one or two hits. New ones wander in where nobody is looking | Default |
| Fishing | Cast with a rod, wait 8-25 seconds, click within a second and a half of the bite | Default |
| Crops | Plant one of what you picked in open meadow, forest or highland soil. It takes 2 hours, logged in or not. Only a claim's people can harvest inside it | Default |
| Clothing | One thing on the head, one on the body. It doesn't wear out yet | Default |

## Build order

Each step ends with something you can try, passing tests, and a commit.

| # | Step | Finished when |
|---|---|---|
| 1 | **Day, night and needs.** Clock, sunlight, health, stomach, water, warmth, drinking, dying | Two players see the same time of day. Neglect kills in the time above, also across a restart |
| 2 | **Wild food and fire.** Plants that grow back, eating, campfires with fuel, warmth and light | Someone survives a night on the mountain with a fire, and dies without one |
| 3 | **Cooking.** Mixing, effects, named dishes that are remembered | A new player finds a named dish by trying |
| 4 | **Animals and clothing.** Rabbits, fowl, hides, flask, cloak, hat | A cloak makes the mountains safe by day |
| 5 | **Fishing and farming** | A garden feeds its owner |
| 6 | **Review and full checks** | Everything below passes |

## Checks

- **Server:** the load test of part 1, with 300 animals and 200 fires added. 99% of updates within
  33 ms, and under 32 KB/s per player.
- **Game:** 60 fps at 1440p, also at night beside 10 fires.
- **Cheating:** the server alone keeps every meter, and checks reach, fuel, ingredients and bites.
- **Saving:** meters, effects, clothing, fires and crops survive a killed server.

## Results, December 26, 2026

- **Server:** 200 players in one crowd among 20,000 pieces, 2,000 logs, 300 animals and 200 fires. 100% of
  updates in time (99% within 25 ms), 24 KB/s per player, nobody lost.
- **Game:** a steady 60 fps at 1440p on an RX 6700 XT at night beside 10 fires and 2,000 pieces, and still
  60 fps at 2160p.
- **Exported builds:** the Windows game runs as client and as server. The Linux server was built but not run.
- **Not tried by hand:** right-click planting and click casting. The automatic players use the same requests,
  but not the mouse.

## Not in this part

- Rain, snow and wind: with weather wear in part 3.
- Fighting animals that fight back: Milestone 3.
- Sleeping bodies of people who logged out: Milestone 3.

## Main risks

1. **Meters can feel like chores.** The numbers are gentle on purpose: one good meal lasts most of an hour.
2. **Nights could be too dark to enjoy.** Moonlight keeps shapes readable, and a fire lights about 12 m.
3. **Food everywhere or nowhere.** How much grows per area is a number in the data files.
