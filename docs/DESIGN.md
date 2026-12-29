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
| Islands | Never permanent. They always move, their size decides how long they stay, and they end by falling away or drifting out of sight for good. Open to everyone. Temporary camps only |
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
| Look | Early 2000s, Y2K and PS2: plain models, small painted pictures, few colors, soft light. Only original or licensed assets |
| Voice | Proximity voice chat: whisper, talk and shout ranges (about 5, 25 and 60 m) |
| Business | Buy once, Early Access on Steam |

## Moving and meeting (decided for Milestone 1)

- **Climbing:** any natural rock, cliff or trunk, limited only by stamina. How built walls resist climbing is decided in Milestone 2.
- **Stamina:** about 10 seconds of sprinting or 25 m of climbing, refilling in about 4 seconds.
- **Water:** running out of stamina while swimming means drowning. Currents are gentle everywhere, right up to the edge.
- **Regions:** five side by side, like slices: meadow, forest, snowy mountains, rocky highlands and dry canyon.
- **Starting:** one start point per region. A new player gets one at random and respawns there until they own a bed.
- **The void:** a long fall of 15 seconds or more into the dark, leaving time for a rescue later on.
- **Falls on land:** hurt, and kill from high enough. This arrives with health in Milestone 3.
- **Names:** strangers' names are never shown, and the server never sends them. Both people must agree to exchange names. Clan members always know each other.
- **Camera:** third person with adjustable distance, over the shoulder when aiming.
- **Grass:** blades chosen by the graphics card for each picture (`Sward`, `game/gpu/sward_pick.glsl`), carried over from another project of the same author. The card keeps height, color, thickness and a mask for every meter within 512 m. Blades are left out where the last picture shows that something hides them (`Veil`), bend away from whoever walks through (`Wake`), and drift along with islands. The ground darkens between near blades and takes over their color beyond the last. It costs about 1 ms a picture. `--grass 0.35` sets how much there is, and 0 or a card that can't do it goes back to pictures of grass (`GrassField`). Things to know: depth is reversed (1 is near); never multiply `TIME` by something that changes, or blades jolt; the lists need a huge box around them, since they choose for themselves; new or changed `.glsl` files have to be imported (`godot --headless --path game --import`).
- **Rays:** real rays for shadows, shade, light that comes back from what lies around, and mirrors in water (`Rays`, `game/gpu/rays_*.glsl`), on cards that can follow them. The colors stay those of the painted world; it is not realistic lighting. `RayScene` watches what is added to the scene and takes everything solid that stays in place on the ground, an island or a ship. That then casts no ordinary shadows, which are left to people, creatures and whatever else moves. New meshes should come from `Look.Mesh`, which remembers their corners: reading them back from the card takes about 4 ms each. It costs 1 to 3 ms a picture. `--rays 0`, or a card that can't, brings all ordinary shadows back.
- **Ripples:** whatever moves in water makes waves (`Ripples`, `game/gpu/ripples.glsl`): people, animals, boats, logs, fishing floats, blows, arrows, blasts, falling rocks and rain. The graphics card works them out in a window of 64 m around the viewer, and `water.gdshader` lifts the surface by them, bends its painted lines and shows foam. Water tiles within reach get a mesh of half a meter for that. Anything new that can be in water calls `Ripples.Touch` in every picture, or `Ripples.Hit` once. Boats keep the water out of their hull with `Ripples.Keep`. It is only for show; the server knows nothing about it.
- **Test shortcuts:** only on servers started with `--shortcuts`. F1-F11 jump to places, L drops a log, K makes a cart, and G gives half a stack of everything. Z flies fast through everything and lands again, I goes to the edge of the land, and F12 to the next island. Q is god mode: nothing hurts, nothing runs out, and everything can be made anywhere without materials. 0 calls an armed airship of one's own and puts one at its helm, and 9 a pirate ship, always beyond the cliffs. The slash key shows them all.
- **Colors:** light, vibrant and rich in contrast, never muddy. The last pass over the picture (`retro.gdshader`) lifts what is dark and strengthens dull colors, before it adds the few color steps and dots of an old console.
- **Signs and windows** follow Breath of the Wild as closely as they can, with drawings and fonts of our own: health as hearts in quarters at the upper left, with food, water and stamina as rings of the same size below, always seen; a dial for warmth at the lower right; what E and other keys do in small, short words beside the player, one line for each key and without a box, so that nothing is hidden. Windows are dark glass with thin pale frames over a dimmed, blurred world, heads are carved letters over a fine line, and whatever is chosen glows. The pack shows pictures only, and a card beside the slot tells about what the mouse points at, so that no window moves. Whoever rides something that flies sees its breath and health as two more rings. While a window is open, hints are gone. `Skin.cs` and `HudParts.cs` hold all of it, and `tools/show-ui.sh` takes a picture of every window.
- **Settings:** Esc opens a menu, and its settings count at once: sound, mouse, keys, graphics (with brightness, and how strong the old screen filter is) and window. They lie in `user://settings.cfg`. Automated checks never read those of the player.
- **Admins:** the server is started with `--admins "Ben,Ann"`, or `CLOUDWALL_ADMINS`. A name counts only if it already belonged to a computer when the server started, so whoever is new plays for half a minute first, and then the server starts again. `everyone` is for trying things out alone. The key left of 1 opens their window: go to someone, watch them unseen, kick, ban, free a name, announce. All of it is written down. Whoever watches is taken out of the world meanwhile, so nothing in it can notice them.
- **Full world:** `--max-players` (200) can play at once. The next ones wait in line and see their place. Whoever left less than 5 minutes ago comes before the others, unless an admin sent them away. Whoever loses their connection while waiting gets their place back for 2 minutes. 80 can wait. Admins never wait.
- **Copies of the world:** in a folder beside it, such as `saves/mainland-backups`, made at each start and each hour in which something changed. All of the last 24 hours are kept, and one a day for the last 14 days that have any. A world of an older version is only changed after it was copied. A world that is gone while there are copies stops the server instead of being replaced by a new one. `--backups` lists them. `--go-back latest`, or the beginning of a name, puts one back and ends; what was there before is kept in the same folder. A copy that fails is only a line in the log.
- **Reports:** everyone else has the same key for telling the admins about someone: whoever they look at, whoever hurt them last, or a name. The server adds what the two did to each other and to others in the last 20 minutes. At most 200 stay open, and one person can't fill the list.
- **Problem reports:** the minus key, or "Something is wrong" in the menu, opens a note about the game itself. The version, graphics card, system and the last events go along with it, never folder names, addresses or passwords, and a picture only while that is ticked. If the game stopped by itself, it offers the next time to send what happened before. The server keeps the last 200 in a folder beside the world, named after it with `-problems`, and takes one a minute from each player.
- **Hosting:** `tools/release.sh` makes the game for Windows and an archive with the server for any 64 bit Linux with OpenSSL. All settings of the server are in one file, `server.cfg`. `start.sh` runs it and starts it again if it breaks down, and `install.sh` makes it a service of systemd that starts with the computer. Asked to stop, the server saves the world first. The instructions are in `server/README.txt`.
- **Suspicion:** the server reports by itself whoever follows people with their aim to within 0.15 degrees, hits nearly every far shot at someone who runs, lets their game run too fast, or sends what the game never sends. Nothing happens to them: an admin decides. In a dense crowd of 200 it notices less, probably because positions reach everyone less often there: one of three cheating bots was caught there, and all three in most fights of 50.
- **Losses:** what everyone loses by dying or being robbed is written down for 14 days, up to 1000 of them. An admin can give it back once. What still lies there is taken away then, but not what others already took.

## Survival and building (decided for Milestone 2)

**Gathering and carrying**
- Trees fall and split into physical logs, and boulders into stones. Large things are carried on the shoulder (slower, unable to fight) or hauled in carts, which can be ambushed. Logs can also be cut into planks on the spot, and planks go in the pack.
- The pack has limited slots and limited weight. Starting numbers: 40 slots, no effect up to 40 kg, half speed at the most, 60 kg.
- **Hands:** the first 8 pack slots are chosen with the keys 1-8. Others see what someone holds. Working needs the right tool in hand: an axe for trees, trunks and logs, a pick for boulders, a shovel for digging. On test servers, C digs a cellar for free.
- **Cuts are real.** An axe takes a wedge out of a tree, trunk or log just where it hits, and a pick breaks flat pieces off boulders, which get smaller with each, and off cave walls. What flies off is small, and gone as soon as it lands. Everyone sees the same cuts, a felled trunk keeps its own, and boulders give their stones in three parts as they shrink. The server sends only where a tool went in (at most 24 per thing), and each client cuts the model itself. Hollows in cave walls are only for show, and are kept by whoever saw them being made.
- Bark, cliffs, caves, ruins and building materials have real depth up close (parallax mapping), which costs next to nothing.
- **Trees** take 6-10 axe hits. Every hit counts the same, and nothing marks where to hit: the user found that out of place. (`notchCounts` in the rules can bring back a spot that counts for more.)
- **A felled tree topples away from whoever felled it**, as one physical trunk. Three more hits per log cut it into 2-4 logs and some branches, and 16 hits turn a log into 4 planks where it lies.
- **An axe cuts a log. Anything else, or bare hands, rolls it.**
- **Boulders** take 4-16 pick hits and give 3-24 stones, both by size.
- **Branches and stones** lying around are picked up by hand. They come back after some hours.
- **Tools wear out:** a stone axe or pick lasts 120 hits and a stone shovel 600 uses. A hit that does no work costs nothing.
- **Large things**, such as logs, never go in a pack. **E** lifts one onto the shoulder, or into and out of a cart. Whoever carries one can only walk: no running, jumping, climbing, fighting or digging. Stepping into deep water drops it.
- **Carts** hold 8 large things, and each slows the puller by 5%. They are pulled by the end of the shafts, and can't go up slopes steeper than about 24 degrees, off drops, or into water deeper than 0.8 m. Anyone can take or empty any cart, but only one person can pull it.
- **Half-done work** is forgotten after 10 minutes without a hit, or when the server restarts.
- **Logs and dropped things float**, and rivers carry them along, over the edge if nobody catches them.
- **Dropped things join a pile** of the same kind within 1 m once they land. The pile stays where it lies.
- **Dropped things are things**, decided by the user: each has its own model, size and weight, falls, turns over, bounces, and rolls if it is round. Of a pile, up to five pieces are seen.
  - Sizes are under `"lies"` in `items.json` (across, high, along, in meters), and `"rolls"` for what is round. Server and client use the same table. After changing a model or size, `--headless --path game -- --measure` tells which don't fit together.
  - On land the physics engine moves them. Islands and ships move, which it can't handle, so there our own steps do it (`WorldObjects.Tumbling.cs`). There things meet the ground and walls, but not each other. Ground steeper than 60 degrees holds nothing, and what goes over the edge falls on through the open air.
  - Grass is pressed flat under them, so that nothing gets lost in it.
  - Check: `tools/test-dropping.sh`.
- **Rolling logs** and falling trunks are solid to people: they push whoever is in the way aside, can be stood on, and fast ones hurt and knock down. A roll gets past them.
- **Trees** spread seedlings nearby until an area is full. A fully cleared area stays bare unless seeds spread in or someone plants there. They never grow inside bases.
- **Surface stone** runs out for good. **Underground nodes** last a long time and slowly refill. They are reached through private shafts dug from hatches, or through natural caves with richer nodes that everyone fights over.
- **Making things:** with Tab, by hand anywhere or at a workbench within 2.5 m. It takes a few seconds, during which one can walk but not fight, swim or haul. Materials are only used up at the end, so stopping costs nothing.
- **A recipe is revealed** once a player has held everything it needs, and is never forgotten. Cutting a trunk counts as holding a log.
- **The window for crafting** never has to be scrolled. It shows pictures like the pack, on shelves for tools, weapons, armor, camp, building, ships and repairs, and one with only what can be made right now. What can't be made stays in its place, but darker. There is a search by name or material, favorites (right-click), and what was made last.
- **What is worn** lies in the pack window, left of what is carried. A model of the player stands free at the left of the screen, looks just like they do in the world, and turns with the mouse. Clothes can be dropped right on them. Their clan is below them. Windows without room for that, under about 1520 pixels wide, have no model, and the clan is below the pack. It is lit like the world is at noon, with the same colors and with shadows.
- **Workbenches** are made by hand from 8 planks and 4 branches, and stand where they were made. Anyone can use any bench. Sawing a log there takes 3 seconds, and logs come from the shoulder, or from the ground and carts within 5 m.
- **Carts** are made at a workbench from 12 planks and 6 branches.
- **Repairs** need a workbench and cost up to half of what the tool took to make, by how worn it is.
- **Advice** at the top of the screen leads new players to their first workbench, and on to the first foundation of a house.
- Finding a new material reveals what it can make. Special recipes come from cloud islands and traders.

**Staying alive**
- A full stomach lasts about 60 minutes and water about 40. Both pause while logged out.
- Cold mountains and the hot canyon kill slowly, over several minutes. Clothing, fires, shade, water and warm food help.
- A day lasts 1 hour: about 45 minutes of light and 15 of dark, colder night.
- Food comes from wild plants, fishing, farming and small harmless animals. Cooking mixes any ingredients in pots and pans. No recipe is ever written down: players have to remember what was good.

**Building**
- Pieces are crafted at a workbench, several in a row if wanted. Each goes into a cart within reach, else onto the shoulder, else on the ground, where large things last 24 hours. They are then carried or carted to the site and placed with a click. R turns them.
- Each building has its own 3 m grid, set by its first foundation. Foundations need fairly even ground. Stairs also fit in front of a foundation, leading up from lower ground.
- **Strength:** foundations have 100, and each piece has less than what holds it up. Wood loses 10 standing on top, 25 reaching sideways and 40 hanging. Stone loses 7, 45 and 60, and only stone can hold up stone. A piece at 0 falls, along with everything that relied on it.
- **Cellars** are dug with a hatch, which is a piece made at a workbench. Foundations can go right up to the hatch. A cellar claims 10 m around itself, like any piece, but can't be taken down again.
- Wooden walls can be climbed. Stone and better can't. Walls block reaching: nobody can take, load, craft or hit through them.
- No building or digging within 60 m of where new players arrive.
- Pieces need a path to the ground and weaken the further they reach from it.
- There are twelve chests to build, from a hamper of reed to a domed chest with silk. They hold the same, and differ in what they are made of and what they weigh. "look" in `pieces.json` says which one it is.
- Taking a piece down (X, with a hammer in hand) returns the piece whole for 10 minutes, then half of its materials. Fallen pieces follow the same rule. A chest must be emptied first, and spills if its floor falls. A hammer also lets anyone take a workbench along, unless it stands in someone else's claim. Putting it down sets it up again.
- Each piece claims about 10 m around itself. There is no central hearth. The owner chooses who else may build, from people whose names they know.
- **Upkeep:** exposed pieces are worn by weather, faster in harsh regions, and must be repaired by hand. Roofed and underground parts last much longer. Wood lasts about 1 week and stone about 3.
- Repair costs rise steeply with the size of the base, and loose foundations decay within a day.

## Staying alive (Milestone 2, part 2)

Chosen by Claude to keep going, and to be confirmed by playing, except where the section above already says so.

- **Day:** 60 minutes, of which 45 are light. It follows the real clock, so it goes on while the server is off and everyone sees the same time. The moon keeps nights readable.
- **Health** is 100. An empty stomach or no water takes all of it in 10 minutes, both at once in 5. It comes back in 5 minutes while nothing harms you.
- **Cold and heat** fill a meter in about 3 minutes where they are strong. Once it is full, health goes in 4. Pleasant weather empties it in 1.
- Mountains are always cold. Highlands and forests are cold at night, and so is the canyon, which is hot by day. The meadow is always safe while dry.
- Being wet makes everything colder for as long as you stand in water deeper than half a meter, and for a minute after. Logging out does not dry you.
- A house takes away half of the cold. It needs a roof and walls on three sides. A roof alone takes away half of the heat. Cellars count as houses.
- **Drinking:** E beside any river or lake, with free hands. Four drinks fill you up.
- **Wild food:** berries, mushrooms, roots and herbs grow in different regions. Each is back 60 minutes after it was picked, also while the server is off, and never through a floor. How many grow is a number in `rules.json`.
- **Eating:** click with food in hand, or right-click it in the pack. Raw food gives little, about 6 plants an hour are enough. Nothing can be eaten on a full stomach.
- **Campfires** are made by hand from 5 stones and 4 branches, and burn 12 minutes. A branch adds 3 minutes and a plank 6, up to 60. Anyone can feed any fire, and one that went out burns again with new wood. An hour after going out it disappears. A hammer (X) takes one apart at once, unless it stands in someone else's claim, and nothing of it is left. Fires go on burning while the server is off.
- A fire takes away all cold within 3 m, less up to 6 m, and nothing through walls or the ground. It never makes anyone hot. Several fires don't add up.
- Raw food that lies within 1.5 m of a burning fire roasts by itself in 12 seconds, a big pile in up to a minute. It fills more than raw, but has no effect, so a pan is still worth it.
- **Fire arrows:** an arrow shot while facing a campfire within 2.2 m burns, and so does one that flies through flames. It does 5 more harm, lights ice bowls and grass, and is gone afterwards.
- **Grass burns** on the land, in squares of 2 m: from bolts of fire, fire arrows, fire powder and lightning. It creeps on, quickly with the wind and hardly against it, at most 9 squares from where it began, and each square burns about 12 seconds. The ground stays black for a minute and a half and is green again two and a half minutes later. Until then it can't burn again.
  - Rain puts fires out, and nothing catches fire in it, except where lightning strikes, and that only for a moment. One player can be to blame for at most 800 squares that burn or are still black. Sand, ash, snow, roads, water and steep ground don't burn.
  - Fire never comes within reach of anything built, into gardens or to where new players start. It harms no buildings, no trees and nobody who sleeps.
  - Standing in it costs 3 health every half second, unless a ward keeps it off. Whoever lit it is named.
  - Hot air above it carries a glider up to 24 m, even one that is opened just above the flames.
  - Fires are not saved. After a restart the grass is green.
- **Cooking** never happens in a window, and nothing is written down. A stone pan (4 ingredients) or a stone pot (12, and 6 drinks of water) is put on a campfire with E. Then E throws in whatever is in hand, one piece at a time, or pours in water. Food dropped right over a pot falls in as well. X serves it.
- Each piece cooks from the moment it goes in, and each kind takes its own time, so a stew needs its roots before its herbs. Raw and burnt food is bad, and meat or fish that is still raw makes people sick. A pan is quicker and less forgiving. In water, food that is done keeps for a while. A drink of water boils away in 45 seconds, and a dry pot burns quickly. Things only cook while the fire burns.
- **What goes together is a secret of each world**, drawn once and known only to its server. Pairs of foods suit each other or not, three or more together have something of their own on top, every mix has its best amounts, a pot its best amount of water, and each food suits frying, baking or boiling more or less. Nobody can look it up or read it out of the game. Players see how something looks (raw, browning, done, too dark, burnt), how it smells, which tells how well the foods suit each other but not whether the amounts are right, and what came of it.
- Meals are named by the game from how good they are and what is mostly in them, such as "Splendid trout and root stew". They go from ruined over poor, plain, tasty and splendid to perfect. About one in twenty random mixes that are cooked well is splendid or better. Three ingredients make one portion, and the best meals fill about twice as much as the food would raw.
- Everyone can add to a pot or take from it. The first to serve decides that it is done, and the rest of the portions stay in it as they are.
- **Effects:** warming, cooling, tireless, healing, breathing, strong, sturdy and filling. They come from the ingredients if the meal is good or a herb is in it, and if they don't work against each other. Some mixes give one that nothing in them has. Better meals make them stronger and longer, except that tireless and breathing only last longer. Ruined ones make people queasy: they get hungry twice as fast, and nothing heals. There is one effect at a time, and the newest replaces the last.
- Warming and cooling take away about as much as half of a mountain day or a canyon noon. Tireless brings stamina back twice as fast.
- Meals stack only with exactly the same ones. A full person can still eat one whose effect helps.
- A pot and what is in it are saved with the fire. If the fire is taken apart or disappears, they lie there: raw food as it was, and anything that had begun to cook as the meal it would have been.
- **Animals:** rabbits and fowl live around players, about one to each 64 m square of meadow or forest, and first appear at least 45 m away. They run once someone is within 8 m, almost as fast as a sprint, and are out of breath after 4 seconds. They have 10 health, so two punches or one blow with any tool. 20 minutes later another comes to live there. They are not saved.
- A rabbit leaves meat and a hide, a fowl meat and two feathers. Raw meat fills more than any plant, and more again when cooked well. Feathers are for arrows, in Milestone 3.
- **Clothes** have a slot each for head and body. Right-click puts them on or takes them off. What you wear can be seen, has weight, falls with you when you die, and wears out from blows.
- A **fur cloak** from 4 hides takes away most of the cold of a mountain day, but not of its night, nor of being wet. A **straw hat** from 6 wild grain takes away about half of the canyon heat. Neither ever makes the weather worse.
- A **water flask** from 2 hides holds 4 drinks. E beside water fills it, also when you are not thirsty.
- **Wild grain** grows in the meadow and highlands.
- **Fishing:** a rod from 3 branches and 2 wild grain lasts 40 catches. Click to cast up to 12 m into a river or lake at least 40 cm deep. Something bites after 8 to 25 seconds, and then there are 1.5 seconds to click again. One that gets away is followed by another. Nobody's game is told about a bite before it happens.
- Trout live in rivers, carp in lakes, and the moonfin only bites at night. Moving, attacking or changing hands ends the line.
- **Farming:** there are no separate seeds. Right-click with grain, a root, berries, a herb or a mushroom in hand to plant one. Two hours later, logged in or not, E harvests 3 to 8 of them. X pulls up an unripe one and gives it back.
- Grain grows in the meadow and highlands, mushrooms in the forest, the rest in all three. Crops need fairly even, dry, open ground, one square meter each, and follow the same claims as digging: near a base only its people can plant or harvest, in the open anyone can.
- Twelve roots planted every two hours, cooked, feed one person. A ripe crop withers after 3 days. Each person can have 200 in the ground. Building over crops destroys them.
- Dying of any of these leaves a bag, and you start again with everything full. Meters stand still while logged out.

## A lasting world (Milestone 2, part 3)

Chosen by Claude to keep going, and to be confirmed by playing.

- **Seedlings:** a cleared spot with a grown tree of the same kind within 20 m gets a seedling after about a day, and only while the server runs. It is a full tree 8 hours later by the real clock. Until then nobody bumps into it.
- An area without any tree left stays bare until someone plants there. Boulders never come back.
- **Seeds:** cutting up a trunk gives 2 acorns or pine cones. Right-click plants one where nothing else grows within 3.5 m, at most one tree in each 8 m square. Dead trees have no seeds, so they come back by themselves, however far apart they stand.
- X pulls up a seedling and gives the seed back, under the same claims as crops. Building over one destroys it. Seedlings never spread within 10 m of anything built.
- A tree that is due to grow up waits while someone, something loose, a crop or a building is in the way. What is in a cellar or tunnel below doesn't count.
- **Branches and stones** picked up from the ground are back after 6 hours, or 1 hour within 60 m of where new players arrive, so that newcomers always find enough for a first tool.

- **Weather:** each region has its own, the same for everyone there: clear, cloudy, rain or storm, changing every 10 to 40 minutes over 20 seconds. The server chooses it, and a restart brings new weather. In the mountains it snows instead, and in the canyon it seldom rains.
- Rain makes whoever stands in it wet, and being wet is cold. A roof or being underground keeps it off. So does a tree with leaves, though not in a storm, so that newcomers without a house have somewhere to go.
- Snow wets nobody, but wind makes it colder: a storm by 0.4 on the scale of the climate, rain by about a third of that, clouds alone not at all. A roof or tree keeps off the wind of ordinary rain. Against a storm it takes walls.

- **Wear:** out in the open, a wooden piece lasts a week and a stone one 3 weeks, going by how long the server runs, not by the clock. Under a floor or roof they last 4 times as long, and underground they never wear. In the mountains and the canyon everything wears half as fast again. So the roof keeps the rest of a house, and is what needs looking after.
- Foundations that touch each other edge to edge last a day if nothing stands on any of them, so that nobody claims land with bare slabs.
- A piece that wears out is gone. What it held up falls, with half of its materials, and what was in a chest lies on the ground for anyone.
- **Repairs:** a blow with a hammer makes a piece like new, for up to half of its materials depending on how worn it is. Whoever owns more than 100 pieces pays more for each, twice as much for 400, but never more than taking it down and making it again would. The same people may repair as may build. Everyone can see how worn something is.
- **Tunnels** start in the room of a cellar. With a pick, anyone who may build there digs out blocks of 3 m. The first one is a stairway down, because tunnels lie 5.6 m deep, where no foundation reaches. They only go where the digger's own claim is above, up to 100 blocks for each cellar, and never close to a cliff or where the ground above is too low. Each block gives 6 stones. Tunnels never wear and can't be filled in again. The ground above can't be dug down to their ceiling.
- **Veins:** about one in eight blocks can't be dug out, but holds 100 stones, one for every two swings. An empty vein fills up again over 5 days. All the veins of a base give more than its repairs take, so nobody has to go far for stone, but large building projects do.
- **Abandoned cellars:** a cellar that none of its people came near for 30 days, while the server ran, is nobody's any more. Whoever digs there next takes it over. If something is built within 10 m, it goes to the owner of the nearest piece instead, and strangers can't dig there.
- **Natural caves** are there from the beginning, about 3 for each square kilometer, at least 150 m from where new players arrive and 250 m from each other. A ring of boulders marks the way in. An older world gets them when it is next opened, away from everything people built. They have passages and halls of 30 to 60 blocks, which nobody can own or change, and nobody can build or dig within 40 m of the mouth, so that a cave can't easily be walled in.
- About one in four blocks of their walls is a vein of 300 stones that fills up again over 3 days, and anyone may mine it. So they are worth a trip and worth fighting over, while a tunnel at home gives less stone in safety.
- Carts can be pulled into caves and out again, because wheels hold better on rock. On open ground they still can't climb slopes steeper than about 24 degrees.
- Taking down something worn gives back less, or it would be a cheap way to repair it.

## Combat and death (Milestone 3)

Chosen by Claude to keep going, and still to be confirmed by playing. The numbers are in `game/data/rules.json`.

- Wounds, hunger, cold and falls all take from the same 100 health. It comes back slowly, but not in the first 10 seconds after being hurt.
- Players can't hurt each other within 60 m of where new players arrive.
- A blow lands on whoever is aimed at, and otherwise on whoever is nearest in front. Someone working on a tree or log hits a friend only when aiming at them with nothing in between.
- Falls are harmless up to 4 m and deadly from 16 m. A meter of water breaks any fall, and half a meter takes away half the harm.
- Rolling logs hurt by how fast they really move, also whoever set them off. A hard hit or a hard fall knocks someone down for a second, in which they can do nothing.
- Weapons, from what the first biomes give: a club (18, hard to block, best from above), a spear (16, reaches 3.2 m, takes both hands, best for thrusts) and a stone sword (24, best for slashes, needs a workbench). The strike a weapon was made for does a fifth more. Fists do 5 and tools 10.
- **Strikes are slow, heavy and final**, chosen by the user ("Dark Souls-like"), each with a key of its own. The times are for a stone sword; slower weapons take longer and cost more breath:
  - **Slash** (left click): lands after 0.4 s, and goes on through up to three more who fight in front. A second click follows from the other side.
  - **Thrust** (Q): lands after 0.4 s with a lunge, reaches half a meter further, but hits only straight ahead. Half of it gets past a weapon held against it.
  - **Overhead** (V): lands after 0.9 s with twice the damage, breaks any guard and leaves whoever it hits reeling. Holding the key keeps it raised for up to 0.7 s, to throw off the timing of the other.
- Whoever strikes has to go through with it: they can hardly move, turn, guard, roll or jump until they have hold of the weapon again. One key pressed meanwhile is remembered. For 3 seconds after a strike, a guard or a blow they keep their face to where they look, whichever way they step, and the camera goes a little higher and further to the side, so that nobody's own back hides the other. Sprinting ends that. Every strike costs breath, also into the air.
- Bare hands use the same keys: punches from the left and right for as long as the button is down, a lunging straight, and both fists from above. Someone holding a tool swings it as before.
- Each choice loses to another: a guard stops slashes, a strike from above breaks a guard, a slash spoils a strike from above that is still being raised, a thrust hurts through a weapon, and a parry or roll beats any of them if timed right.
- Blocking costs stamina, and none comes back meanwhile. A weapon lets 30% of a blow through and a shield nothing, but only from in front. A guard raised in the last quarter of a second parries: it costs nothing, and the attacker is thrown back and stumbles for 1.8 seconds, long enough for a strike from above. Raising it over and over doesn't work.
- Whether a guard or roll was in time goes by when the server heard of it. That way lag never lets a blow through that was already stopped.
- A blow with fists or a tool costs breath too, once it lands on someone. Felling and mining cost none.
- Someone out of breath strikes half as hard, and can't break a guard, raise one or roll.
- A bow (24, plus 8 from the arrow) is drawn by holding the button, for a second to do all it can, and slows whoever draws it. Letting go early does less and shoots less far. Holding it drawn costs breath, right-click lowers it, and any blow makes the archer lose the draw. Five arrows take a branch, a stone and two feathers, and three out of four can be picked up again.
- Arrows start beside the head and fly along the middle of the screen, falling on the way, so archers aim higher for far targets and ahead of runners. Only a shield or a roll stops them. They fly past the peace around the starts without harm.
- The server flies every arrow. It begins at the moment the archer saw when letting go, up to a third of a second ago, and catches up on the way. So close targets are hit where the archer saw them, and far ones where they really are.
- Hide armor takes away 10% (cap) and 25% (vest) of each blow, and wears out. It takes the place of the straw hat or fur cloak, so it is a choice between safety and weather.
- **Blows have weight.** Whoever is hit is pushed and loses their balance for a moment (longest from above), and what they were about to do is over. On the screen of everyone near, both stop for a few hundredths of a second, sparks or dust fly, the weapon leaves a trail, and the camera of those involved shakes. A parry rings and flashes brighter than anything else. Own blows show at once, without waiting for the server. Bandits and guards strike in the same ways, with the same signs.
- **Whole bodies fight.** A blow starts in the hips, runs up the back and ends in the arm. The weight goes from one foot to the other, feet stand where they are until they take a real step, and the eyes stay on the other as far as a neck turns. For a few seconds after a fight they stay on their guard. Spears have moves of their own, as half of the shaft is behind the hands.
- **Hands hold things.** Fingers and thumb close around the handle, the lower arm rolls, and what the arm cannot do the weapon does: it always goes along with the hand. A wrist is in line with the arm: it goes up and down, but not to the side.
- **Joints have limits** (`CharacterView.Limits.cs`), and arms, hands and weapons stay out of the body, which is measured on each body itself. The elbow goes where that is easiest for shoulder, arm and wrist. `tools/test-limits.sh` takes every body through a fight with every kind of weapon and measures all of it.
- With something to fight with in hand, the camera looks over the shoulder.
- Whoever dies is told what killed them, and by whom if the two have exchanged names.
- Whoever leaves the game, or is still playing when the server stops, stays behind asleep. A body can be hit, shot, crushed, killed and robbed, and falls when the floor, log or cart below it goes. Hunger, thirst, cold and animals leave it alone, and it doesn't heal. Someone who leaves in the middle of a fall still lands.
- Robbing takes one key press beside the body. Everything the sleeper carries falls out in a bag, and they live. How much they lose is a number (now all of it), and they lose it once until they are back.
- Someone killed asleep has no body in the world until they return, or they could be killed over and over. They are told what happened, and wake up in their bed or at their start point.
- Bodies within 60 m of where new players arrive are not in the world, since nobody could be hurt there anyway. After 30 days away a body is no longer in the world either, and safe.
- A bed stands on a floor and works for one person, who chooses it by pressing E. Building the first one chooses it at once. Each person has one bed. Friends who are allowed at a base can have theirs there, until they are no longer allowed.
- The dead wake up beside their bed. For 5 minutes after that it doesn't work, and they wake up at their start point instead. The same happens if there is no room to stand near the bed.
- **Wild animals** attack, but never without a sign. Each warns whoever comes too close and leaves them alone if they go away. Every blow can be seen coming, can be rolled away from, blocked or parried, and leaves the animal open for a moment. All numbers are under `animals` in `rules.json`.
- A **boar** (meadow, forest) rushes in a straight line and knocks people down. If it runs into a tree or wall, it is dazed for 3 seconds. **Wolves** (forest, highlands, mostly at night) come in twos and threes, circle and dart in one at a time. The last one of a pack runs away. A **bear** (forest, mountains) is rare, has 240 health and breaks guards. A **scorpion** (canyon) stops nearly every blow from in front while its claws are up, so strike right after its sting. **Crawlers** (natural caves, up to 4 in each) hang on the ceiling and drop onto whoever passes below.
- Wolves and bears don't come within 7 m of a burning fire. All of them give up if they can't reach someone for 8 seconds, are led too far from their place, or if the person swims. One shot from where it can't get at the archer runs away, so nobody can kill it safely from a wall.
- None live within 180 m of where new players arrive, and nobody is attacked within the 60 m of peace there. Sleeping bodies are left alone. Animals don't go through walls or closed doors.
- One careful player with a stone spear beats each kind. An automatic player who goes only by what can be seen does so in at least 4 of 5 fights, also with lag.
- **Poison** takes 2 health a second until it has done its harm (24 for a sting), and nothing heals meanwhile. A raw herb ends it. Leaving the game doesn't: what is left of it is taken at once.
- **Gear from animals:** a fang spear (21), venom arrows (14 poison), a shell shield, a boarhide vest (32%), a stone scale cap (18%) and vest (40%, heavy), and a bear cloak, which keeps out nearly all cold and a little of each blow.

## First clouds (Milestone 4)

Chosen by Claude to keep going, and to be confirmed by playing. The numbers are in `game/data/rules.json` under "islands".

- **Six islands at once.** Each passes the cliffs in a straight line, 40 to 60 m away at the closest. When one is gone, another comes somewhere else, with its own shape and ground. How long they stay and how they end was decided for Milestone 7, below.
- **Leaving.** A horn sounds 3 minutes and 1 minute before it is out of reach. Nobody is told for how long an island stays or what it is called or like, and no place on the mainland is named either, decided by the user on 2026-12-28. The horn is the only warning. Whoever stays aboard is lost with everything they carry, asleep or awake.
- **Glider.** Made at a workbench, and lasts 40 flights. Jump in the air opens or folds it. It flies at 9 m/s, 6 m forward for each meter down, or 4.5 m with the heaviest pack. Leaning forward or back changes the speed. A full bar of stamina lasts 50 seconds, and without any it sinks three times as fast, though still softly. Whoever loses their connection in flight lands where the glider would have taken them, if there is anything within reach. That counts as a flight.
- **Wind.** Every island has a column of rising wind, seen as pale streaks and without anything on the ground around it (decided by the user on 2026-12-28), that carries gliders at least 30 m above the highest cliff on its way, and always high enough to get home until it is out of reach, even with the plainest glider and the heaviest pack. In practice that is 50 to 80 m. A heavy pack counts only half as much in the air as on foot, or the wind would have to be much higher. It costs no stamina.
- **Life on islands.** Each has the plants, trees, climate and weather of one region, and more plants than the same ground on land. What is picked there never grows back. Its trees and boulders can't be worked. Islands float above the storms of the land, but some have one of their own.
- **Each island is one place.** Decided by the user on 2026-12-27, and extended on 2026-12-28. An island is one kind of place and never a mix, and it is described by several things that its seed picks, each with its own looks and its own logic. More can be added. Islands of any size can be any of these. The tables are in `Town.cs` and `Themes.cs`, and islands in worlds from before this stay as they were.
  - *What it is:* a vault, wild land, ruins, a castle, a village, a market city, a farm, a temple, a palace, a camp of tents and wagons, a graveyard, a garden with a maze, an arena, an academy, a labyrinth of stone, or a single building and nothing else. The user asked for as many more as possible on 2026-12-28, so there are 34 further ones, chosen by Claude: a harbor, a mine, a sawmill, a vineyard, an orchard, a foundry, a monastery, a fair, a menagerie, a prison, a stockade, a bathhouse, a village of mushrooms or of snow huts or of sweets, a pyramid, a circle of giant stones, a graveyard of giants, a giant's table, a chessboard, a playroom, a shipwreck, a battlefield, a library under the sky, a theatre, a shrine, a nesting place, a stairway to nowhere, a ranch, an alchemists' yard, a clockwork, a place of stone people, a bazaar and a quarry. That makes 50. Some towns fill their island, others are a few houses in a large land.
  - *A labyrinth* takes up the whole island, wished for by the user on 2026-12-28. Its walls are too high to climb, though time has opened gaps in some. In its middle are two chests, only one way leads there from the inside, and more chests are where paths end. Chambers along the way hold a fire, a well, flowers or what the island is remembered for. Animals, warriors, bandits or shy people live in it.
  - *How it looks:* white, golden, crimson, sky-blue, rosy, jade, dark, flowery, overgrown, rainbow, autumn, frosty, crystal or plain. That decides its walls, roofs, stone and flags.
  - *It belongs together.* The user noticed on 2026-12-28 that some islands had buildings that seemed random. So what stands around a town now belongs to what is in its middle: `TownPlan.Around.cs` lists for each kind of place which homes, and which few things, fit around it. Each island has two of those, laid out alike everywhere: racks of vines around a vineyard, boats and goods around a harbor. Slim towers only stand where someone would build them, farms and mines stay low, and all houses of an island share one roof and at most two colors for walls, except on many-colored ones.
  - *How its people are:* friendly ones trade and turn to whoever comes near. Generous ones also give everyone a present, once. Thievish ones trade too, but some pick pockets, and whoever hits the thief has the coins back. Haughty ones look right past everyone, sell nothing, and their guards go after thieves. Warriors fight whoever comes, one at a time while the others watch, their chief last, and then their chests are open. Robbers attack. Shy ones run away. Some places are empty.
  - *Ten more ways of people*, also asked for on 2026-12-28 with the details up to Claude. They are in `WorldCreatures.Folk.cs`, and each kind of place has its own mix of them.
    - Curious ones follow whoever comes, and stop as soon as one looks at them.
    - Devout ones walk around their square in a line, and all kneel together from time to time.
    - Merry ones dance, half of them around the visitor.
    - Busy ones go from one piece of work to the next.
    - Helpful ones lead whoever comes to the nearest chest that has something in it, and wait for those who fall behind.
    - Suspicious ones trade, but a guard walks behind every stranger, and guards go after whoever opens a chest before their eyes.
    - Playful ones play catch, with visitors too. Whoever is caught has to catch someone, and gets a present for the first one.
    - Haunted places have figures of stone that stand still while anyone looks at them, and come nearer when nobody does. Their touch hurts.
    - Moonstruck people are friendly by day. At dusk all of them turn into wolves, and at dawn back into people. A wolf that was killed is a villager less.
    - Drowsy bandits sleep. Walking by doesn't wake them, unless one comes very close, but running does. A blow hurts them two and a half times as much while they sleep.
  - *Fifteen more*, asked for later on 2026-12-28 because the user liked the first ten, with the details up to Claude. They are in `WorldCreatures.Crowds.cs`, `.Games.cs` and `.Gangs.cs`. Whoever wins a game, or does what people hope for, gets the present that generous people give, once per island.
    - Three play games. Some hide between the houses until all are found. One races whoever stands beside them to another who waves at the far end, and is slower than someone who runs all the way. Some creep up on one who turns around now and then, and whoever moves then has to begin again.
    - Adoring ones kneel before every stranger, and walk close behind them, however many there are. Mimicking ones do whatever a stranger does, at the same moment.
    - Marching ones walk around their square in rows, halt, and turn on the spot together.
    - Gossiping ones whisper in threes, and stare at whoever comes near. Whoever stands still for half a minute is forgotten, and hears it all.
    - Quarreling ones shout at each other in two rows. Someone who stands between them for 8 seconds ends it for 3 minutes.
    - Telling ones sit around someone with a story, which takes 25 seconds to hear.
    - Backward ones walk backwards, and turn their back on whoever they greet.
    - Begging ones crowd around whoever holds something to eat, eat it, and pay more than a trader. Twelve bites are enough for all of them.
    - Treacherous ones seem friendly. After a stranger was among them for 30 seconds, those nearest are bandits, and the others run. Nothing gives them away.
    - Cowardly bandits all run as soon as one falls. Lurking ones sit hidden beside houses until someone is within 7 m, and then all jump out. Greedy ones ask for 15 coins. Whoever stays pays and is left alone, whoever walks away doesn't have to, and whoever can't pay has to fight.
  - *Customs* go together with every way of people but stone figures and moonstruck ones, and are drawn on their own, in `Customs.cs`. At night they go on as usual, or all sleep, sit around the square, dance, pray, or walk in a line. Every 9 minutes by day they may stop for 50 seconds, to eat together, nap, dance, pray, or stand in rows before one of them.
  - *Odd ones.* Up to three on each island aren't like the others, though never more than a third of them: one who follows people, always sleeps, dances alone, prays all day, runs laps, is afraid, looks out over the clouds, makes speeches, or picks pockets, or two who always go together. Nobody is told about them.
  - *What goes on:* a feast, with garlands, everything for sale and traders with twice the money. Riches, with heaps of gold and fuller chests. A siege by bandits or by wild animals, with a reward for whoever drives them off. Hunger, with withered fields, where people buy any food. Building, where wood and stone are paid well. A great market with many more traders.
  - *What one sees from afar:* a statue as tall as a house, a tower with a fire on top, a spring that heals, or a circle of old stones. Not each has one.
  - *What is strange about it:* see below. Most have nothing of the kind.
  - Nobody is told what an island is about, decided by the user on 2026-12-28. People see it for themselves. Photos and logs still describe each one, such as "A white palace. Its people look right past you, as if you were a peasant."
- **Wild islands.** Many islands are nature only. How much there is ranges from a meadow of grass with a single chest to a jungle where everything grows and lives at once. `Nature.cs` draws each part on its own: ground, a second ground in patches, how the land lies, the color and height of the grass, one to five kinds of trees out of eleven forms, how they stand, what grows below them, which animals live there, what can be picked everywhere, and what drifts through the air. About half have colors that no land has.
- **No two towns lie the same way.** Wished for by the user on 2026-12-28, because roads and rings of houses looked alike and everything was flat; the details are Claude's. Each town draws all of these on its own:
  - *Land:* level, a hill, a slope, a ridge, a valley, a bowl, steps, tiers, an upper and a lower half, knolls, waves or a crag, and half of them a second one on top. Up to 22 m between the lowest and the highest house, and never too steep to walk. Open places, landing places and the insides of walls stay level.
  - *Roads:* a star, one street, a grid, a ladder, crooked lanes, a crescent, hamlets, two squares, a spiral, a switchback, a ring road, a fork, a cross, or none that anyone planned. The way in is straight, winding, bent, a zigzag, forked or only a trail, laid as one piece, in slabs or as stepping stones.
  - *Houses:* loose, in rows, clusters or an arc, along the roads, on the rim, uphill or all on one side. On slopes they stand on stone or stilts, with steps up to the door.
  - *Heights:* low, mixed, tall, some as slim as towers with up to eight floors, rising to the middle or falling to it.
  - Islands from before this stay exactly as they were.
- **Strange islands.** Wished for by the user on 2026-12-28; the details are Claude's and still to be confirmed by playing. Nearly half of the wild islands that aren't bare have one of these, and about one in five of all others. One in four of those has two. The tables are in `Wonders.cs`.
  - *A river* springs on the island and falls off its edge. It can be waded through and drunk, and wets whoever does.
  - *A river of lava* burns whoever steps into it.
  - *Fires that never go out* burn whoever stands in them, warm whoever stands beside them, and lift gliders.
  - *Weather that never ends:* rain, a storm with lightning, fog, a blizzard, a sandstorm, or glowing rocks from the sky. It does what the same weather does on land, but only there.
  - There is only ever one kind on an island, and it fills all of it (decided by the user on 2026-12-28, after weather over parts of islands was tried). Its cloud, fog or sand can be seen from afar.
  - *Little weight:* everyone jumps more than twice as high.
  - Lava, lasting fires, blizzards, sandstorms and glowing rocks are never where people live. Animals keep out of fire and lava. Lightning and rocks light no grass on islands.
- **Animals differ from island to island.** Where nobody lives, one island in seven has ordinary animals, and all others have one of nineteen tempers, in `Tempers.cs`. The harmless ones come and look at people instead of running. Or all of them run, hunters as well. Or when one runs, the whole herd does. Hunters sleep by day and see further at night, or stay close to their homes, or never give up, or hunt the herds, or leave people alone until someone hurts them, or all fight as one pack. Ten more came later on the same day, in `WorldCreatures.Beasts.cs`. Herds never rest, or walk behind people in a line, or play dead until someone is right beside them. Hunters follow people and only attack those who look away, or lie in wait without a warning, or fight each other until one gives up, or have a leader without whom they run, or come when another animal is afraid, or are only dangerous at night, or leave people alone until someone kills an animal there. Whoever arrives is told which.
- **Never two alike at one time.** Wished for by the user on 2026-12-28. Before an island comes, it is compared with all that are in the sky, in `IslandTraits.cs`. No two have the same kind of place, wild ones are never described the same way, and no two have the same name in the files. As far as possible they also differ in who lives there and how those behave, and in how they look. That is given up first when there are many.
- **Guns.** Wished for by the user on 2026-12-28; the details are Claude's and still to be confirmed by playing. A kind of place of its own is the **fortress**: four to seven round bastions with a gun on each, walls between them that one can walk around on, a gate, and a tower in the middle. Castles, stockades, prisons and harbors often have guns too, and other places now and then. They stand on bastions, platforms or heaps of earth, and there are cannons, ballistas or both. The tables are in `Arms.cs`, and what they do is in `GameServer.Forts.cs`. Nobody is told about them before one is aimed at them.
  - *What sets them off:* some fire at whoever comes near, some are silent until someone sets foot on the island, some fire one shot as a warning and wait ten seconds, some all fire at once and then load for long, and some only fire at ships. Warriors fire at whoever flies there, but not at whoever has landed. Peaceful people only fire at pirates.
  - *How to get past them:* everyone sees a gun turn for more than a second before it fires, and at the end it no longer follows, so whoever changes direction then isn't hit. They miss by more at first than later. One hit doesn't kill someone who is well. Loading takes 6 to 14 seconds. They can't point far down, so close to the wall is safe.
  - *Crews:* each gun has someone behind it, who stays there and only fights whoever comes up. Without them it is silent.
  - Islands in worlds from before have none.
- **Pens.** Ranches keep horses, and menageries also small animals in cages and hunters behind fences. A hunter only goes for whoever climbs in.
- **Buildings.** No two are the same. `HouseRule` has one line for each type of building, with what may vary and by how much. The generator first draws a volume, then floors, then what each stretch of wall is, then the roof, and what is inside last. All can be entered, all stairs lead somewhere, and time can gnaw at any of them until it is a ruin. Server and players work out the same buildings from the seed, so nothing about them is sent.
- **Models come from Blender.** Decided by the user on 2026-12-27. Whatever has one size, such as doors, windows, wells, stalls, furniture and spires, is modelled in Blender by `art/kit/kit.py`, which also works out how little light reaches its corners. `tools/bake-kit.sh` brings all of it into the game, and changes made by hand in `art/kit/kit.blend` go the same way with `--keep`. Only what is never the same size twice is worked out in the game: walls, floors, roofs and stairs. People bump into simple shapes instead of the models.
- **Ruins.** Two or three on each island with a vault: a hall, the stump of a tower, or pillars around an altar. Each has a chest that anyone can empty, once. It holds four things from `rules.json` under "treasure", among them cloud silk, which is found nowhere else and makes a better glider.
- **Opening a chest** (decided by the user on 2026-12-28, after Ocarina of Time, in the style of this game). It never touches the camera. The chest rattles and rocks while whoever opens it lifts the lid. Light pours out in the color of its best thing (gold for relics, blue and pink for other finds, or the color of the fruit), and everything flies out one after another into half a circle above it, the best last and in the middle. It hangs there for two seconds, and then falls to the ground as real things that anyone can take. A strange fruit rises out instead and hangs above the chest until someone takes it. Our own tune climbs meanwhile and ends as the last thing comes out, in three versions. Everyone nearby sees and hears the same. Chests that players build open as before.
- **What chests look like** (decided by the user on 2026-12-29). The place decides the wood, metal and colors, and which shapes are found there. How good the best thing inside is decides how much metal, color and stone is on it, so a good chest can be told from outside. Most are real chests of fourteen shapes. One in some is something stranger that fits the place, such as a clam, a hollow log, an urn or a skull. Lids swing, slabs slide, drawers and doors open, each in its own way ([ChestMaker.cs](../game/client/scenery/ChestMaker.cs)). All of it is worked out from 24 bits ([ChestLook.cs](../src/Cloudwall.Shared/World/ChestLook.cs)) and painted like weapons and clothes. Chests in worlds from before get a look of their own.
- **Some chests bite** (decided by the user on 2026-12-29). About one in 25 is a mimic, but none on small islands, which are the first that anyone reaches, and none that is guarded. Nothing gives it away: a player's game only learns of it once someone opens or hits it.
  - *It opens:* whoever opens one from in front, within 2.4 m, is bitten. That hurts a lot, but never kills by itself. Whoever hits it first isn't bitten, and it is dazed for a moment.
  - *Small ones* stay chests, hop and snap. *Large ones* unfold long arms and legs, with the lid as a mouth. They swipe with one arm, or rear up and slam down with their jaws, slow enough to see coming and hard enough to fear.
  - *What they guard* is what was in the chest and one more thing as good as in a vault. It lies there once they are dead, and only bones are left where they sat.
  - *When nobody is near* it goes home and is a chest again, with everything still in it. The same happens if the server stops.
- **Guards.** Four ruins in five are guarded by dangerous animals of that region. A few harmless ones live on each island too. Nothing new comes after they are killed, but a server restart brings them back. Animals take no notice of whoever glides past, but those that already hunt someone don't give up just because a glider opens.
- **Camps.** Campfires, bags and sleepers stay where they are on an island and leave with it. Whatever falls beside it is lost. Large things such as logs, carts and workbenches can't be put down there. Bags and fires there aren't solid.
- **Vaults.** They are a kind of place of their own, about one island in six. Such an island has one stone house with a shut door and a puzzle in front of it. Whoever solves it opens the door for everyone, for good. Inside is one chest with five things, better than those in the ruins.
- **Seven kinds of puzzle.** All start in a way that can always be solved, in at least three touches. Islands in worlds from before Milestone 7 keep the first three kinds.
  - *Glowing runes:* touching a stone switches it and its neighbors. All must glow.
  - *Runes in order:* tablets beside the ruins each tell part of the order. A wrong rune shows for two seconds, and it starts over.
  - *Wind:* turning stones pass the wind on. It must reach the stone at the vault.
  - *Rolling balls:* a push sends a stone ball rolling until a post, the vault or another ball stops it. A ball must lie on every plate, two of them near the land and three far out. Balls push people aside. A stone marked "Back" puts all of them where they began.
  - *Light:* mirrors with two positions lead a beam through three crystals, or four far out. Turning one may turn another.
  - *Fire and water:* five bowls hold ice, fire, water or nothing, and a sign shows what each needs. Fire and water are taken from a flame and a spring, and last 20 seconds in the hands. Fire melts ice, lights an empty bowl and boils water away; water fills an empty bowl and puts out fire. Some bowls change another one too. A bolt from a staff of fire counts as fire.
  - *Voices:* takes two people near the land and three far out, and strangers will do. The runes only answer while someone stands on every plate in the ruins, and only those on the plates see which of six runes comes next. Far out they take turns. The vault holds two more things and one more essence, to share.
- **Answers stay on the server.** A client only learns how the stones stand now, and what a tablet says once its player reads it. What was picked, touched or opened on an island is only told to players within about 190 m of its edge, so that no changed game can find out where others are.
- **Relics.** Weapons, armor, shields, bows and gliders from vaults are better than any that can be made. Each has one trait, and one in three has two: sharp, taut, tough, soaring, quick, warm, light or lasting. They are repaired like others and never used up as material. The numbers are under "traits" in `rules.json`.
- **Essences.** Each vault also holds one essence of health, stamina, running, gliding or carrying. Whoever takes it in, with a click or a right-click in the pack, is a little better at that for good, whatever happens to them. The first of a kind adds 5%, and each one after that less. Nobody gets beyond 30%, and one that would do next to nothing any more can't be taken in. Deep falls are deadly all the same.
- **Restarts.** Islands go on where they were, with their puzzles as they stood, and don't move while the server is off.

## Voice chat (Milestone 4)

- Push-to-talk by default (T), with an open microphone as a setting (O). The microphone is only on while it is needed.
- Whisper, talk and shout, switched with a key (Y). They carry 5, 25 and 60 m. Louder voices carry further, so more people can find you. The numbers are under "voice" in `rules.json`.
- Voices have direction and fade with distance, are muffled by walls and ground, and echo in enclosed spaces. Dots above someone show that they are talking.
- Anyone can mute whoever they look at (M), if they can see or hear them. It lasts until the server restarts, even if that person leaves and comes back.
- If more than 6 people talk around someone, they hear the nearest. That keeps crowds understandable, and takes at most about 13 KB/s for each player.
- The server only passes voices on. It never listens to them or keeps them. Until connections are encrypted (Milestone 8), someone who can watch the network could listen in.
- Whoever was knocked down can still talk. Those who are asleep hear and say nothing.
- Clan radio is a later, craftable item that works at any distance.

## Raiding and clans (decided for Milestone 5)

- **Breaking in** takes planning. Axes bring down wood in a few minutes, and stone needs several charges of powder or a cannon.
- **While everyone is away**, a base is five times tougher, from 15 minutes after the last member of its clan left. An attack puts that off.
- **No alarm.** Nobody is told that their base is under attack, unless they are near enough to notice.
- **Clans** of up to 8 share houses, doors and chests. Members can hurt each other.
- **Safe area:** 60 m around each start, for everyone, whatever they carry.
- **Guns:** a matchlock that hits harder than any bow, but takes 6 seconds to load, and a cannon on wheels against walls. Both need fire powder and stone balls, and are heard far away. A cannonball glows, with only a thin wisp of smoke behind it, and bursts where it hits. There is no crosshair for anything: the barrel turns to where one looks.
- **Magic:** staffs from islands for a bolt of fire, a gust, a ward and a short jump. They cost stamina and wear out.

## The full mainland (decided for Milestone 6)

- **Land:** 8 km, with calm regions in the middle and danger rising toward the cliffs. Three regions are new: swamp, jungle and volcanic land. Each region comes in several patches.
- **Starts:** five, all within about 1.2 km of the middle, in meadow, forest and highlands.
- **Roads:** old ones lead from the starts into every region, through fords and around mountains. Nothing grows on them.
- **Old worlds** keep the 2 km land they began on, and open with it by themselves. New worlds get the full mainland.
- **Danger:** none up to 1.2 km from the middle, and all of it from 3.4 km. There, dangerous animals are half as many again and up to half as strong again. Stronger ones look larger and leave more behind.
- **Swamp:** hollows hold poison air, seen as a yellow haze about as high as a person. It hurts whoever breathes it. A reed mask, made from reeds, or marsh tea keeps it out. Lotus grows only inside. Toads reach far with a poisonous tongue, and their skin makes a cloak that keeps the rain off.
- **Jungle:** cats lie in wait and leap at whoever is not looking at them. Looked at, they growl and hold back. Sun fruit grows there.
- **Volcanic land:** scorching day and night. Black glass comes from its boulders, and iron ore from its caves, the only place for it. Iron makes the best tools and armor that can be crafted, and glass blades cut hardest but soon break. Lizards are slow and hard to hurt.
- **Caves** are never dug where a road runs.
- **Islands:** six for each kilometer from the middle to the cliffs, so 24 at once.
- **Travel:** everyone is a tenth faster on a road, and a cart's load counts half there.
  - *Horses* live in meadow and highlands and run from people. Whoever walks up with roots, grain, fruit or berries in hand can feed one, and after four meals it can be ridden. Trot 7 m/s, gallop 12 m/s, and 8 m/s with a cart, whose load counts half for a horse. They never tire, and swim slowly.
  - A tame horse belongs to nobody: anyone who gets to it can take it, so a stable needs a door. It can't be hurt, but wanders off if nobody rides it for as long as an unused cart lasts.
  - *Boats* come in three kinds (`Hull`). A *raft* can be made by hand from 24 branches and a hide: it is slow, everyone stands on it, and 4 large things fit. A *canoe* (5 planks, 6 branches and 4 hides, at a workbench) is the quickest, turns easily, and has room for two and one large thing. A *longboat* (24 planks and 6 branches) takes four people and 6 large things. One rows, and when they leave, the next has the oars. All go twice as fast with a river as swimmers do, and slowly against it. An empty one can be carried on the shoulder, such as around a fall.
  - Riders can't fight, dig or use anything but doors. Horses are too large for a doorway. Whoever leaves the game leaves the horse or boat where they are.
- **Traders** only wander, and are never safe. Coins are things that are carried, stolen and lost. Jobs come from traders only.
  - 24 groups walk the old roads. Each has a theme that everything about it follows from (`Caravan`): what they sell, their colors and clothes, how rich they are, up to four guards with weapons and armor to match, and up to three mules. One number says all of it, so only that is sent. The region shapes what they are.
  - *Selling takes time, and has no window.* Someone presses E. They stop, untie a folded stand from the side of the mule, carry it under one arm, set it down upright on its end beside the road and tip it over. It is a case: the table opens in the middle, they push out one leg after the other, raise a pole at each side, and turn the roller at the back until the roof is out. To put it away they do all of it the other way around. Every part turns on a hinge, and their hands are on whatever moves (`StandModel.cs`, `Handled`), so nothing appears out of nowhere or jumps. Each movement takes as long as its way and its weight ask for (`HandMotion`, `StandMotion`), and all of it together lasts as long as it lasts, about half a minute. Its colors and pattern go with their clothes. Then they walk to the mule again and again, and lay one thing after another on the table. A price hovers above each, and E buys all that lies in one place. A plate at the end is for what others sell: put something down, and the price hovers above it. E agrees, X takes it back, and only then the trader carries it to the mule.
  - Whoever has no mule carries a pack, takes it off, rolls out a rug and sits behind it. To buy something they hold out a hand.
  - Jobs are notes on the board of the stand, or on the rug. They stay there while it is folded, so they are there as soon as it is open. Whoever takes one on sticks an arrow through it, which is used up. Pulling it out gives the job up.
  - Five seconds after everyone is gone (11 m) they pack all of it up and walk on.
  - At night they leave the road, pitch a tent, make a fire, sit around it and sleep, while one guard after another keeps watch. They sell nothing until morning. In the morning they pack up.
  - Traders on islands never put anything up. Where there is a stall, they stand behind it, and goods, prices and notes are on its counter from the start. Without one, they hold out a single thing in one hand while the other is empty, for whatever others sell. X makes them show the next thing, and work comes up in turn, as a note. Haughty ones hold out nothing.
  - They rest at the end of each road, and have new goods, wishes and jobs when they go on. Each says roughly where the next one is.
  - They pay 0.4 of what something is worth, half as much again for four things they look for, and three times as much for relics. They can't pay more than the coins they have with them.
  - Jobs are to bring something, to hunt, or to go and see a place. Someone can take on three at once, and any trader pays for them. Jobs are kept after dying, but coins are not.
  - Whoever is killed, player or not, loses everything in a burst: each thing flies off on its own and lies on the ground. Traders and guards drop what they wear and hold, their coins and their goods. The guard fights back, and no trader deals with them for an hour. Another party sets out after 40 minutes.
  - Within 60 m of where new players arrive nobody can harm traders, and they don't deal there either.
  - Traders are not saved. After a restart they start somewhere else, with new goods, and have forgotten who hurt them.
- **Hostile people** hold 40 camps, more and stronger ones toward the edge, and lie in wait beside the roads. They never attack bases, and follow someone 60 m from their camp, or up to 160 m if they were shot at from afar.
  - Bandits go in one after another, so that someone alone has a chance. Archers keep their distance, and miss whoever moves sideways. A chief breaks a guard.
  - *How bandits fight:* they spread around someone and step sideways while they watch, and some try to get behind them. Some blows are followed by a second or third, and some are only meant to draw a guard. They step back from a raised weapon, and a chief holds up a shield, which a heavy blow breaks. Nobody runs straight at someone who aims at them. Hurt ones hang back. When their chief falls, or half of them, some run for a few seconds and come back. Someone who hides is looked for where they were last seen.
  - *When there is nobody to fight* they sit at the fire, talk to each other and walk their rounds. A noise makes them look, and maybe come a few steps nearer.
  - The chest of a camp stays locked until all of them are dead. Whoever builds inside a cleared camp keeps others from moving in.
- **Events** are heard of within 1.2 km: a falling star, a huge animal, or robbers with what they stole. A light shows where. The first to open the chest or kill the animal wins, and that counts for their clan.
  - Camps, ambushes and events are not saved. After a restart every camp has people in it again. The old 2 km land has none of them.
- **Hostile people** hold camps and ambush roads, but never attack bases. **Events** are announced to everyone nearby.
- **Strong weather** is announced a minute ahead to whoever is in the region, and lasts 4 to 8 minutes. Whoever is prepared can stay outside.
  - *Lightning* strikes near people in the open during storms. Sparks and a ring show where, two seconds ahead. It goes into trees, and comes closer to whoever wears or holds iron. Armor doesn't help against it.
  - *Sandstorms* in the canyon hurt whoever has no mask, unless a wall or rock stands between them and the wind.
  - *Blizzards* in the mountains are far colder than a storm. Only walls with a roof keep the wind off.
  - *Fog* hides everything further than a stone's throw, and makes the poison air in the swamp twice as wide.
  - *Ash* in volcanic land hurts whoever has neither mask nor roof. In an *eruption* glowing rocks fall as well. They can be stepped away from, and some leave black glass.
  - A roof keeps off lightning and rocks, and nobody asleep is ever struck. Walls, boulders and slopes against the wind keep off sand. Weather never harms what is built, and strikes never come down where new players arrive.
- **Looks:** as a very good game of the PlayStation 2 might have looked. People, animals, tools, buildings and plants are models and pictures made with Meshy, reduced to few triangles and small pictures of 32 steps for each color by our own baker (`--bake art`, from the list in [art/mkbake.pl](../art/mkbake.pl)). The world is drawn with 720 lines, whatever the screen, and shown in few colors with a fine pattern of dots ([Retro.cs](../game/client/scenery/Retro.cs), `--lines` for another number). Text and lists stay sharp.
- **What shines lights its surroundings:** lava, fires, burning engines, bog lotuses, solved puzzle stones, and staffs, essences and other magical things in the hand or on the ground ([Glows.cs](../game/client/scenery/Glows.cs)). These lights cast no shadows and go out in the distance, so there can be many.
- **People** start with nothing, in underwear, and look the way their player made them. Hats, coats and shields are worn on top.
- **Making a character** ([CreatorView.cs](../game/client/CreatorView.cs)) comes before joining for the first time. Any part of the face or body can be pulled into shape with the mouse, and everything also has a slider: 77 shapes, colors of skin, lips, hair, its ends, beard and each eye, 58 hairstyles, 7 fringes for any of them, 10 beards, scars, freckles, age and more. Faces, eyes, noses, mouths, chins and ears also come in kinds to begin with, each on one button. There are two bodies, and everything else is open to both.
  - *Sculpting* goes beyond the shapes: on the last page, 64 places on the head can be pulled wherever someone wants, on both sides alike or each for itself. So a face can be uneven, or hardly human.
  - *From photos* ([game/client/selfie](../game/client/selfie)): someone can take pictures of themselves with a webcam or give photos, best from the front, from half to each side, and from the side. Shape, colors and hair are taken from them, everything can be changed afterwards, and the face stays painted like all others. It comes close, but is no exact copy. All of it is worked out on the player's own computer. No photo is saved or sent; others only get the same row of numbers as from any other character. A photo from the side is recommended but not demanded: it brings the profile about a third closer.
  - *Only looks.* Height (1.60 to 1.95 m) and build change neither speed, reach, health nor where one can be hit.
  - *For good.* Whoever someone is when they first come to a world is who they stay there. The server keeps it and ignores anything else later. It can only be made anew before joining another world. People from worlds before this choose once more.
  - *How it works:* a guise is one small row of numbers ([Guise.cs](../src/Cloudwall.Shared/World/Guise.cs)), and every game works out the body, head and hair from it ([game/client/people](../game/client/people)), beside the game so that a crowd doesn't make it stutter. Both bodies share one bald head. Hair and beards grow out of it and follow every shape. Eyes, brows, lips and marks are painted on it by [face.gdshader](../game/shaders/face.gdshader).
  - *To see it:* `--faces folder --ids man/Hair=Bun/Fat=0.8,any/12` takes pictures of people, with `--turn`, `--across` and `--whole`. `@Chin=0:-1:1` pulls a place freely. [test-creator.sh](../tools/test-creator.sh) makes a character with the mouse, joins, comes back as someone else, and makes one from photos.
  - *When the head, its painting or a net of the photos changes,* run `--selfie-show folder --map` with a window. It measures anew how the net sees every shape, in about two minutes. `--trip 14` then tells how well made-up people are found again.
- **Menus:** dark blue glass in chrome frames, drawn when the game starts ([Skin.cs](../game/client/Skin.cs)). Every item has a small picture. Those of tools, clothes and building pieces are taken from their models with `--icons`. The / key shows what every key does.
- **Land and light:** every region has its own ground, plants, rock, haze and color of light. The ground is laid out in painted pictures for each region, blended by one small map painted when the game starts ([LandColors.cs](../game/client/scenery/LandColors.cs)). The shadows of clouds drift over the land. The haze of a region lies low: whoever climbs or flies high sees far. Ground within 150 m is drawn exactly as solid as it is, and only further away are edges smoothed. Measured on an RX 6700 XT with 720 lines: 5 to 7 ms per frame in every region, where 60 frames a second allow 16.6. To take pictures: `--photos folder`, with `--time`, `--weather` and `--stops`.

## Joining a server (Milestone 8)

- **Password:** one for everyone, set on the server with the variable `CLOUDWALL_PASSWORD` or with `--password`. It is typed in the first menu and remembered there. It never travels: the server sends something new each time, and the game answers with a proof that only fits that. After 5 wrong tries, an address waits a minute.
- **Names** belong to the computer that used them first. A secret key in the player's own folder (`player.key`) signs each greeting, and the server only knows its public half. Names from older worlds go to whoever joins with them first. Someone who stays for less than 10 seconds and changes nothing keeps no name.
- **Not covered yet:** what is sent after joining is not encrypted, so someone in between could read or disturb it. Steam's network takes care of that in Milestone 9.

## Finds (endless loot)

Decided by the user: finds are stronger than anything that can be made, the game explains them, they can't be taken apart, they never wear out, and they look believable near the land and stranger further out. The plan is in [plans/endless-loot.md](plans/endless-loot.md). Numbers are under "finds" in `rules.json`, parts and materials in `Finds.cs`, and what each kind does in `Finds.Sorts.cs`.

- **Made of parts.** Nine shapes, ten materials, guard, grip, pommel, ornament, colors and measurements. They decide both the look and what it does: a longer blade reaches further, a heavy one is slow and hits hard, and each material has one property.
- **Three grades.** Odd ones do about 47 damage a second, relics 60 and wonders 70. The best sword that can be made does 52. No blow does more than 48, so a heavy strike never kills someone who is well. Wonders are only found far out.
- **Weapons and shields:** blades, spears, clubs, axes, bows, shields and staffs. They only differ in looks and numbers, never by a strange rule. A found staff has one deed, done in one way.
- **Charms** carry the strange rules: when something happens, it does something, and that takes something. Up to three are worn. Lists are in `Charms.cs`.
- **Found metals** are stronger than any that can be smelted. Whatever is forged from one takes on its color and property.
- **Hats and helmets** come in 20 shapes and are sewn from nine cloths or made of the same materials as weapons. They have numbers only: how much of every blow, of the heat and of the cold they take away, how close one gets to animals, and what they weigh. The numbers follow from shape and material (`Finds.Hats.cs`). Each is built around the same band and leaves room for the same skull (`Headgear.cs`), so any of them fits any head (`Hats.cs`). Decided by the user: generated clothing can only be found, never made, and it can be dyed.
- **Clothes** are worn on the head, body, legs, feet, hands and back. Shirts, coats, armor, trousers, skirts, boots, gloves and capes come in 65 shapes, 15 of them only far out: heavy armor, light armor, everyday clothes, and what is grand and strange. What hangs down goes around whatever is worn under it, and moves with the legs. Capes are blown about by how someone moves (`CharacterView.Blow`). None has a model of its own: `Wardrobe.cs` says how far each reaches on the plain body, and `Tailor.cs` cuts all of them out of the wearer's own shape and sews them into one mesh, with the hidden skin left out. So they fit every body. It happens beside the game. Armor adds up, to 80% at most. Cloaks are worn on the back.
  - *Parts that go with any shape* (`Wardrobe.Parts`), decided by the user: yokes, rolled caps, fur collars and pads on the shoulders, pouches, sashes, straps and pockets, cuffs turned back or wound, cloths over armor. They come from bytes that every find already had, so nothing more is saved and old finds have them too. A third of all clothes have none, so that there is always something plain.
- **The people of an island** are worked out from its seed and the number of each of them (`Islanders.cs`), on the server and by every player alike, so nothing about them is sent. Decided by the user:
  - *Standing around:* people are still nine tenths of the time. They breathe, put their weight on the other leg now and then, and their head follows whoever is near, with only a little of the shoulders. The rest of the time they fidget (`CharacterView.Idle.cs`). It is the same for players, traders, guards and robbers.
  - *Clothes:* everyone wears the same three colors, which go with the look of the place, in two or three outfits. Traders wear a coat and a large hat, and guards metal. Those who mean harm wear red and black everywhere.
  - *Looks:* each has a face and body of their own from the character creator.
  - *Size:* on about one island in five they are dwarfs, on one in five giants up to nearly twice as tall as a player, and on some both. Large ones can take more, hit harder and reach further, and don't fit through doors. Where they fight there are fewer of them, and more where they are small.
  - *How many:* up to 40, more on large islands. But any island can be nearly empty or full, so a small one may be crowded with giants.
  - **Dyes** are things that grow or are dug up: berries make red, charcoal black, sulfur gold. The list is `"dyes"` in `items.json`. Dragged onto a found hat in the pack, or on the head, one of them is used up. The left button colors the cloth, the right one the ribbon and ornaments. Metal takes color only on its ornaments. The color is part of the find, so everyone sees it and it stays when the hat changes hands.
- **Engines** move whoever holds them, and fill up again on the ground: a jet pushes, a kicker throws and a lifter carries up. Movement is predicted (`Locomotion.Engine.cs`), and never faster than 15 m/s.
- **Things to throw** bounce, stick, drift or fall heavily, and better ones do something where they come to rest.
- **Island styles.** The seed of an island decides which shape, two materials, guard, ornament and colors things found there have. What is in which chest stays a secret of the server.
- **Saved as parts**, never as a seed, so that new kinds don't change old finds. Only add to the end of the lists in `Finds.cs`.
- **They replace** the relic swords with traits in all chests. Those that people already have stay as they are, and so do all other relics for now.
- Pirates hunt whoever carries a relic or a wonder, as they are worth more than 120 coins.

### Luck

Decided by the user (2026-12-28): bad luck is a real danger, but it never takes anything away, and by itself it never kills someone who is well. The code is in `Luck.cs`, `GameServer.Luck.cs`, `LuckField.cs` and `Trinkets.cs`, and the numbers are in `rules.json` under "luck".

- **Dice** roll out of the hand as two real things. What they show when they lie still counts. What each number from 2 to 12 brings differs for each pair and stands in the pack. 12 is best, 2 and 3 are worst.
- **Coins of two fates** are flipped in a fight. The sun helps whoever flipped it, and the moon helps their enemy.
- **Decks** have 7 to 12 cards. Each works once, and the deck is gone after the last.
- **Music boxes** play for 24 seconds. Everyone within 16 m hops, runs faster, heals, weakens or floats, or animals stand still.
- **Jars** break where they hit, and nobody knows beforehand what is in them.
- **Luck has to rest** after each use, separately for each sort, also after logging in again. Nobody can use it in the peaceful place where everyone arrives.
- What was thrown over an edge brings nothing. Dice and coins come back, jars don't.
- `tools/test-luck.sh` compares the dice that players see with what the server counted.

### Strange fruits

Decided by the user: a fruit nobody knows beforehand, which gives a power for good. One power per person, kept through death, each with a weakness, and no two people have the same one, though similar ones are fine. Their skin is made of moving signs, to look confusing and strange.

- **A power is a deed, a way, a cue, a price and a weakness**, such as a leap that leaves fire behind, costs food, and makes falls hurt more. The deeds are in `Deeds.cs`, the rest in `Gifts.cs`, and the numbers under "gifts" in `rules.json`. Only add to the end of the lists.
- **There are 78 deeds and about 1300 powers that differ in play**, decided by the user (at least 1000 new ones, not counting price and weakness). `DeedTests.cs` counts them.
- **The cue is what sets a power off**: its button; its button three times before it rests; a blow that is about to land, which then misses, three times; a roll out of the way of a blow; three blows in a row; less than a quarter of health left; or a kill. All but the first two go off by themselves, and no button does them.
- **Four natures, the rarer the stronger**, decided by the user for the first two: Elements are rarest (7%), then Force (15%), then Mind (30%), and Body is most common (48%).
- **Two legendary powers**, decided by the user. There is only one of each in the world at a time, and it is free again when its owner eats another fruit. The code is in `GameServer.Legends.cs`, `Landrise.cs` and `LegendField.cs`.
  - **Raising land:** for as long as the button is held, up to 10 seconds, the ground rises where they look. Holding still makes a hill up to 15 m high and 50 m wide, sweeping along makes a wall 10 m high, and beginning in a gap makes a level bridge. It works anywhere and stays for good. Then it rests for up to 2 hours of real time, less if they held it for less.
  - **Everything reacts to it:** whoever and whatever stands there rides up. A house, cellar or cave rises in one piece on a level terrace of the hill, with everyone in it. Ships in the way are pushed up. Only the very edge of the land stays, as the cliffs hold it.
  - Everyone hears what will rise 0.8 seconds before and works out the rest alike, so nobody on it is jolted.
  - **Holding an island:** one that drifts by stands still for an hour. Glowing chains hang from it, so that all can see it. Then the power rests for 3 hours. Islands that would run into it are held as well.
  - `tools/test-legends.sh` checks both.

### Found ship parts

Decided by the user: figureheads, wheels, sails, engines and cannons can be found. Only figureheads have a strange ability, one for the whole ship. The others are better than plain ones and look different. The code is in `ShipParts.cs`, `GameServer.Figures.cs`, `Fittings.cs` and `FigureField.cs`.

- **Eleven abilities.** Eight are woken with a click at the helm and then rest for 40 seconds to 2 minutes: fog in which pirates lose sight of the ship, a rush ahead, fire, a shout that shoves other ships away, a ward, mending, lightning, and a leap up. Three always work: full wind, faster turning, less weight. The rest belongs to the thing itself, so taking it down and hanging it up again doesn't help.
- **Getting it home:** figureheads, engines and cannons are hauled like other large things. Wheels and rolled-up sails fit into the pack.
- **It never breaks.** Shot off or taken down, it drops whole and anyone can take it. What falls into the void is gone for good.
- **Where from:** pirates have some on their ships and use them, a quarter of the islands with room have a wreck with one good part, large ones lie beside the chests of vaults far out, and a few traders sell one.
- **One figurehead** fits on the tip of a bow, and doesn't count toward the pieces of a ship.
- Near arrivals, nobody can wake one that hurts others (chosen by Claude).
- `tools/test-shipparts.sh` checks them in the game.

### Sculptures

Figureheads, cannons, engines, and the stands and hubs of wheels are sculpted in `art/figures` out of volumes that melt into each other. Each has a simple model and a picture that says which way its fine shape looks, along the axes of the model, and how deep in a fold it lies. `Fittings.Sculpture` stretches and bends that differently for each find, and gives every part of it a surface. The cannon and the engine that anyone can build use the same ones in iron and oak. Sails from relics on have one of the same heads painted on them. `tools/bake-figures.sh` makes all of it anew.

### Surfaces

The user found that everything looked plain. Whatever is built in code says what its surface is like, in `finish.gdshaderinc` and `Finish` in `Arts.cs`: brushed steel, cast iron with rust, hammered bronze, folded steel, polished gold, copper with verdigris, bone, cut glass, cracked ember, pearl, amber, void, enamel, varnished and raw wood, leather, scales, cloth and stone. Metal mirrors a painted sky, horizon and ground rather than the real ones, like chrome in games of the early 2000s. In models with a painted picture, whatever is gray shines. Each material of finds has a surface of its own.

**Gear is plain and painterly**, decided by the user from pictures: weapons, tools, shields, armor and clothes look as if painted by hand (`painted.gdshaderinc`, `Painted.cs`). Colors are muted pigments, cool in the shade and warm in the light, a second color is only a tone of the first, light falls in a few soft steps, and nothing mirrors. There are no signs, inlays, bright patterns or splinters. What tells one cloth from another is the work in it, in its own color: quilting, studs, knitting, rows of plates and rivets. Finished models of gear (`Painted.Models`) are gone over with the same brush in `model.gdshader`. Ships, buildings, fruits and trinkets keep the surfaces above.
- **Strong but beatable**, decided by the user: nothing kills someone unhurt with one use. What stays hurts one person four times at most. The strongest show a ring on the ground first. What runs along the ground can be jumped over, what is aimed at one person can be stopped with a shield, and nothing that takes away all someone can do happens to them again within six seconds.
- **On the server:** `GameServer.Deeds.cs` has one list of everything that powers do at a place. Whoever is under a hex has it in their `MoveState`, so that their own computer knows what they can't do. `DeedField.cs` shows it.
- **Rolled when eaten**, by the server, so that looks tell nothing and nobody gets what someone else has.
- **Used with C**, unless it goes off by itself. The deeds run in the same code as spells of staffs, and movement is predicted (`Locomotion.Gift.cs`, `Locomotion.Deeds.cs`).
- **What lasts, such as walking on water, only starts to rest once it is over**, or it would never end.
- **Another fruit replaces the power.** In the hand it refuses. In the pack it warns first.
- **Any shape**, decided by the user, as long as the stem comes out at the top. `FruitBody.cs` has 20 kinds of body (balls, stars, rings, knots, coils, clusters, hands, cages, corals and so on), with horns, warts, dents or sprouts on them, wound up, bent or leaning. They grow on another thread, as one takes up to half a second.
- **Looks:** `Fruits.cs` and `fruit.gdshader`. Signs stream in columns over a painted pattern and stay the same size on the screen until they would be too small to read.

## The full sky (decided for Milestone 7)

Decided by the user: islands are never permanent, near or far. They always move, their size decides how long they stay, and in the end they fall away or travel so far that they are gone for good. The rest is Claude's, to be confirmed by playing. The numbers are in `game/data/rules.json` under "islands" and "treasure".

- **Near islands** are 45 to 95 m from the middle to the edge. The smallest are within reach for 6 minutes and the largest for 18, whatever way they take, so small ones are fast and large ones slow.
- **Far islands** are 110 to 200 m, pass 400 to 1800 m from the cliffs, and stay for 20 to 75 minutes. There are two for each kilometer from the middle to the cliffs, so 8 at once. No glider gets there from land. Their wind only carries people over the island itself.
- **A falling island** takes along only those who stand on it. Whoever is in the air above it is left behind, so the wind gets gliders home until the last moment.
- **Grapple.** Made at a workbench from iron, hide and cloud silk. 30 m of rope and 150 throws. A click throws the hook where the middle of the screen is, also while climbing, swimming, gliding or falling. It holds on to anything solid: ground, trees, boulders, cliffs, ruins, buildings of wood and stone, ships, and logs and carts that lie still. It lets go when what it held on to moves away. It passes through people and animals. Holding the button pulls at 9 m/s, for 11 seconds on a full bar of stamina. Without it people swing, Ctrl climbs down, and Space jumps off. Out of breath, they fall.
- **Flying animals.** Every one has its own name, colors, speed (50 to 80 km/h), climb, breath (1 to 3 minutes) and health, all from one number. Three for each kilometer circle in front of the cliffs, half of the near islands have one, and all far ones do.
  - *Winning one over:* fly beside it for 15 seconds, and it lets that person get on for the next 40. Or get hold of it in mid-air without asking: it throws itself around for 12 seconds, and whoever leans the wrong way for too long is thrown off, with enough breath left for a glider.
  - *Riding:* W and the mouse steer, Shift hurries, Space climbs, Ctrl descends. Hurrying and climbing each double what it costs in breath. Out of breath it sinks, and 12 seconds on the ground or on water rest it. Getting off for a moment is no rest. Riders can use swords, bows, guns and staffs, except the one that carries people away.
  - *Whose it is:* its owner and their clan can ride it. If its rider jumps off, falls or leaves, it goes to the ground below or back to where it last stood, so a restart neither loses nor doubles it.
  - *Without a rider:* the one ridden or called last goes along with its owner. It sits on the highest thing within 18 m of them, such as a tree, a roof, a mast or a rock, looks around with quick turns of its head, and flies on once they are more than 26 m away. When their owner is far off or has left the game, it stays where it is.
  - *Calling it:* H, or a whistle into the microphone while that is on. It comes from up to 4 km away, lands beside them and waits there for 45 seconds before it goes back up. It also waits that long after someone got off.
  - *Losing one:* anyone else can hurt it, and it dies for good. Blows from below hit the animal, not the rider. Left alone, it heals. Another wild one comes to the cliffs after 20 minutes.
- **Shots between land and sky.** People are seen a moment in the past, but islands where they are now. Every shot remembers that difference, so whoever aims at someone on a moving island hits what they see.
- **More danger, better loot.** Far islands with a vault have 4 to 8 ruins, all of them guarded, by animals as strong as those at the edge of the land. Their chests hold more, and their vaults two essences and relics with two traits each. Sky iron is only found there, and makes the best sword, helmet and mail. None of it draws lightning.
- **Seen to move.** Most do 0.5 to 3 m/s, since faster ones would leave no time for what is on them. Small clouds stream past each, against its way and faster than it goes, which shows the movement from the land and from aboard.
- **How they end.** Two in three drift out of sight. One in three breaks loose at the end of its stay and falls, slowly at first: 17 m in the first ten seconds, and 350 m in 45. Until then anyone can still jump and glide. Whoever stays longer is lost with it. Nobody knows from the start which it will be, but at the first horn they are told that it won't hold, or won't be here, much longer. The horn sounds 3 minutes and 1 minute before, and on far islands also 10 minutes before.
- **The same moment for everyone.** The player's computer now works out moving things for exactly the tick in which the server will play its input. Stepping on or off an island needs no correction any more, however fast it moves.

- **Airships** are built piece by piece, like a house, from up to 150 pieces, at most 27 m long, 15 m wide and 15 m high. Three to a player. The first keel is laid on open ground on the mainland, and everything on the ship belongs to whoever laid it.
  - *The build menu:* B opens it. It shows every piece with what it takes, what the ship nearby weighs, lifts and still needs to fly, and how fast it would be. A piece that was chosen there is made right where it goes, out of what is in the pack, again and again: click builds, R turns, X takes it apart. New pieces taken apart that way come back as all of their materials, and older ones as half. Whoever builds a ship reaches 20 m, up to the top of the highest mast. This needs neither a workbench nor a hammer, but it has to wait for 5 seconds after someone damaged the ship, and a minute if it is moored. Pieces carried on the shoulder go on working as before.
  - *Designs:* any ship of one's own can be saved under a name, and is then in their list. There are no ready-made ones: the ships that pirates fly are only theirs. A design shows as a ghost of the whole ship. One click begins it, and from then on every piece in reach is built as long as the materials last, so its builder only walks around it. A ship that was left half done goes on where it stopped. Designs lie on the player's own computer, in `designs.cfg` beside the settings.
  - *Hulls:* the front, or any other side, can end in a rounded piece that is one, two or three squares wide. Each is as high as a wall, so that those above each other and the walls beside them make one side, or half as high, to go with half walls around an open deck. Quarter walls, only 0.75 m high, are there for whoever wants to look over them. They hang on the edge of the deck behind them and carry nothing. Walls, floors and stairs make as many floors as fit into the height.
  - *Masts* are pillars above each other. A pillar stands on any of nine points of a square: its corners, the middle of its edges, and its own middle, also in houses. It keeps clear of doorways, windows, stairs, cannons and whatever stands in the middle. Sails hang on masts, one on each level: a square one two squares wide, a small topsail, a jib and a slanted lateen sail, which are triangles, a gaff sail, and one with ribs. Two large ones take up two levels, with no deck between them: the great sail, nearly square and far bellied out, and the tall triangle. Balloons are tied to the top. Small sails that stand on a deck are still there as well. All sails are pure white, with no picture on them. Those near someone are cloth that moves: each is a net of 16 by 16 points that hangs on its poles, filled by the wind and pulled by its weight and whatever the ship does. It is never blown against the mast, shakes where the wind does not fill it, goes over to the other side when the ship turns through the wind, and falls open when it is let go. Only for the eye, on each computer by itself.
  - *Balloons:* each floats on one rope, tied to what it was placed on: the middle of a floor, or a pillar or wall. They push each other aside, hang back while the ship flies, and sway in the wind. Everyone works out the same place where each comes to rest, and shots go by that. The swaying is only for the eye, and never more than 1.7 m. Each has two of ten colors and one of five patterns by chance, the same for everyone who sees it. Nobody can stand on them. People push them aside, and grapples hold on to them.
  - *Going up:* each balloon lifts 300 kg. Pieces weigh something, and so does what is in chests and lies on deck. People do not. Too heavy, and it sinks. Balloons need cloud silk, so the first glide to an island comes before the first ship.
  - *Going ahead:* sails are free but depend on where the wind comes from, engines push twice as hard as a sail and burn wood or charcoal. Up to 50 km/h. The view turns with the ship. At the helm the wheel of the mouse moves it from close by to 40 m away, the right button moves it aside, and nothing on ships gets in its way.
  - *At the helm:* W and S set the throttle, which stays as it is, A and D turn the wheel, which stays as well, also when nobody holds it: a ship that was left turning flies in circles. On its way back the wheel stops in the middle. Space and Ctrl climb and sink, X ties the ship up, E lets go. No box of instruments: only a warning when the ship sinks, and a word when the fuel runs out. How a ship is doing is in the build menu (B). With nobody awake aboard for 5 seconds, or once the helm is broken, the throttle goes to nothing.
  - *Everyone else* can walk, build, fight, throw and sleep on deck while it flies. Large things can be put on deck, but no carts, boats or horses. Those stop before it, and whoever jumps onto a deck with one finds it where it last stood on land. There are no beds, benches or fires aboard for now.
  - *Whose it is:* only the owner and their clan can add or take away pieces. Anyone who gets aboard can open doors, chests and engines, and take the helm.
  - *What stops it:* land, water, trees, buildings, islands and other ships, without damage. Islands push loose ships out of their way. Ships can't get over the 60 m where new players arrive, further than 3 km out from the cliffs, or higher than 300 m above them.
  - *Tied up* to land or an island, it is carried along and needs nobody aboard. An island lets go of it shortly before its end. A ship that is not tied up starts to sink after 10 minutes without anyone awake aboard, 3 m a minute, and in the void it is lost with all that is on it. On the ground it falls apart after three days, with all that is on it, unless someone sleeps aboard.
  - *Damage:* axes, cannons, bolts of fire and fire powder break ships piece by piece. The same pieces take three times as much as in a house, and cannonballs hit them harder still: one from a player breaks a wall or a floor, two from pirates do, and splinters harm what is around it. A burnt hole shows where a ball went through, until that piece is repaired. Balloons with holes lift less, down to nothing, and a ship that has become too heavy sinks by at most 2 m a second. The first keel, from which everything hangs, only breaks once nothing else is left. Anyone aboard can repair it with a hammer, 5 seconds after the last hit on that piece. Or they throw things off, land or jump.
  - *Ship cannons* stand against a side of the deck, point out over it and fire through windows and over half walls, 35 degrees to each side. They take the same powder and balls as the ones on wheels, and carry on with the speed of the ship. They hurt ships, people and animals, but nothing that is built on land. They can't be fired where new players arrive.
  - *Ballistas* shoot a harpoon with a rope up to 65 m, once every 6 seconds of loading. It goes through a wall or a hull and sticks there, seen from both sides, and the rope pulls both ships beside each other, the lighter one further, which rocks both. Then people jump across. Anyone who can reach the rope cuts it in 2.5 seconds, also from behind the wall, and the bolt stays in with the end of the rope hanging from it. On its way a harpoon bursts balloons and flies on.
  - *People on a rope:* a harpoon that goes through someone hurts them, and the rope pulls them over until they hang beside the ship that shot, above nothing. They can cut themselves loose and fall, perhaps with a glider, or pull the bolt out, which takes twice as long, hurts, and leaves them with a harpoon. Whoever is beside the ballista can cut the rope and drop them. Pirates do that after 14 seconds. A pirate who hangs there for 12 seconds climbs up and fights.
  - *Moored:* tied up within 8 m of a mooring post that belongs to its owner or their clan, a ship is a part of the base, as tough as a house and no longer quick to repair, so that nobody lives in one to be harder to raid. Only they can open and steer it, and once all of them have been away for 15 minutes it is five times as tough. Tied up anywhere else, anyone can take it, and after a day without anyone aboard it comes loose. If the post breaks, that day begins then.
  - *Stolen ones* still belong to their owner. A mooring post tells its owner, their clan and whoever they let build where all of their ships are.
  - *Rocking:* ships sway a little in the wind, almost a degree on a calm day and up to two in a storm, more so small ones. They lean into turns by about three degrees, lift their bow when they speed up, and swing back past the middle afterwards, large ones slowly and small ones quickly, so that one sees their weight. They also shake when a ball hits them. Everyone aboard goes along. It is only for the eye: nobody slides, and every shot goes exactly where they look. Tied up they hardly move, and not at all on the ground or while someone builds.
  - *How it stays smooth:* the server decides where a ship goes a quarter of a second ahead and tells everyone, so all of them see it in the same place at the same time, and those aboard are never corrected. In return a ship answers the helm a moment late. The wheel turns at once.
- **Sky pirates** fly ships made of the same pieces as those of players, under balloons in all colors like everyone else. They obey the same rules as everyone: only a living crew at its posts can steer and fire. Every one of their ships is thought up anew (`PirateYard`): how long and broad it is, where its deck is higher, whether there are rooms below, platforms for guns, a balcony or a round stern, its bow, windows, stairs, masts, sails and balloons. Players could build all of them. They come in four sizes, and the more people are in the sky the more often the large ones: cutters with two guns, schooners with two to four, corsairs with four to six, and men-of-war with six to eight, some of them ballistas. The crew grows with the guns, and whoever has more than two cannons carries twice the loot.
  - *How many:* one ship for every 6 people in the sky, and at least one. None in the first 8 minutes after someone gets up there, and none for 25 minutes after one was beaten. They come from out of sight.
  - *Whom they hunt:* ships with people and loot aboard worth 120 coins or more, and riders of flying mounts who carry that much, if they are closer than 500 m. Also whoever attacks them, with loot or without. Everyone who is hunted is told, and sees how far away they are.
  - *How to be rid of them:* outrun them, get within 110 m of the cliffs, moor the ship or land on an island, hit them until they sink, or board them. They give up if they hit nothing for 4 minutes, and then leave that ship alone for 10. Whoever only slips away from them has one minute. Once someone is aboard, their ship stops.
  - *How they fight:* they circle whoever hangs in the air, and fly beside whoever flies away, at 30 to 55 m. All cannons of a side fire one after another, every 7 seconds, at balloons, sails and engines, and now and then at cannons. Their first shots go wide and later ones less so. After a while they turn their other side to the enemy. Hit, they rise or sink out of the line of the next shot. With hardly anyone left, or a ship that barely flies, they run. Those with bows go to the rail and shoot at people on deck, but seldom hit from that far. They never come to the land, and never attack bases.
  - *When they board:* brigs, frigates and galleons have a ballista. After 20 to 45 seconds of cannon fire they shoot it at whoever they fight, and once both ships lie side by side some of the crew come over the rope. They go back once nobody is left to fight. Two crews that get close to each other fight as well.
  - *When someone boards them:* everyone leaves the wheel and the cannons and comes for them, up and down the stairs and into every cabin, and nobody steers, loads or fires. Once the deck is theirs again they go back to their posts. They also do so for 40 seconds at a time if nobody can get at whoever is aboard, for example behind a wall. With only archers left, those take the wheel and the first cannons.
  - *The prize:* once the crew is dead, the chest and the ship are for whoever takes them. It belongs to nobody, so nobody can build on it, and it disappears with all that is on it once nobody has been aboard for 10 minutes. At most ten of them are kept.
  - *Hideouts:* two of the eight islands far out have a camp with a chief and eight others. Its chest has sky iron, relics and sometimes a staff or an essence in it, and opens once all of them are dead.

## Working defaults (not yet confirmed by playtests)

- Falling into the void destroys what you carry. Drowning leaves it behind in a bag that floats.
- Dropped things disappear after 60 minutes. A server restart starts the hour again.
- Logs and trunks that nobody touches for 14 days while the server runs rot away, and so do carts and benches that nobody uses for 30, with whatever is in the cart. Otherwise a world that never resets would fill up with them. Logs left on a ship rot as well, but tame flying animals wait for their owner however long it takes. If there are too many all the same, felling and tunnelling stop until some are used up, and the game says so.
- Permanent powers top out at about +30% per stat.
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
| Terrain3D | Not used. Our own ground, drawn coarser with distance, handles digging and the 8 km land. The map is kept squeezed in tiles, and each is only unpacked when someone looks at it |
