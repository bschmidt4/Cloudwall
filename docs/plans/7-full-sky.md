# Milestone 7: the full sky

**Status:** started 2026-12-26. The user decided what is marked as decided below. The other numbers were chosen by Claude, and are to be
confirmed by playing.

**Goal:** the sky is a place to travel, fight and live dangerously in, and no longer only a place to visit from the cliffs.
The decisions behind this are in [DESIGN.md](../DESIGN.md).

## What you will be able to do

1. See islands of all sizes come, stay for minutes or hours, and end: some drift out of sight, others break loose and fall.
2. Pull yourself up to things and swing from them with a grapple.
3. Solve four new kinds of puzzle, some of them only together with others.
4. Win over a wild flying animal by beating it in a contest, and ride it. No two are alike.
5. Build an airship piece by piece, fly it with friends, and lose it if you are careless.
6. Reach large, dangerous islands far out, which hold the best loot in the game.
7. Fight sky pirates, who hunt ships that carry loot and hold islands of their own.

## Decided by the user

| Topic | Decision |
|---|---|
| Islands | Never permanent, near or far. They always move, and their size decides how long they stay. In the end they fall away, or travel so far that they are gone forever |
| Far islands | More of them and further out, on top of the near ones. Larger, more dangerous, with the best loot, and only mounts and ships reach them |
| Grapple | Pulls and swings. Holds on to rock, wood and ships, costs stamina, and can't be used on other people |
| Puzzles | Physics, group, fire and water, and light beams |
| Flying mounts | Won by beating a wild one in a contest: a race, or landing on it in mid-air. Many, each with its own color, size and strengths. They can die for good. Riders can fight with everything |
| Airships | Built from pieces, up to about 60. Balloons and sails work as well as engines and fuel |
| Damage to ships | A damaged ship sinks slowly and can be saved: repair it, land it or jump. One that falls into the void is lost with everything aboard |
| Mooring | At a post in one's own base a ship is as tough as the base. Anywhere else, anyone can damage it |
| Capture | Enemies can steer and loot a ship, but it stays its owner's |
| Raiding | Ships bring raiders, but no bombs. Their cannons hurt ships, creatures and people, not buildings |
| Sky pirates | They patrol and attack whoever carries loot, and hold islands with a chief and better loot |

## Rules and starting numbers

| Topic | Rule |
|---|---|
| Near islands | As many as now (24 around the large land), 45 to 95 m from the middle to the edge. The smallest stay within reach for about 8 minutes, the largest for 35 |
| Far islands | 8 around the large land, 110 to 200 m, between 400 and 1800 m from the cliffs. The smallest stay for 1 hour, the largest for 4 |
| How they end | Two in three drift out of sight. One in three trembles, sinks faster and faster, and is gone. The horn sounds for both, and the countdown says which it will be |
| Falling | It takes about a minute until it is too deep to escape. Anyone can still jump and glide in that time |
| Grapple | 30 m of rope. Lasts 150 throws |
| Wild flyers | A few circle near the islands and cliffs. Whoever lands on one has to stay on while it bucks. Whoever keeps up with one for long enough wins the race. It then trusts them |
| Mounts tire | They fly for a few minutes at a time and then have to land, so far islands need a rest on the way or a strong animal |
| Ship lift | Balloons carry weight. Too little lift, and it sinks. Sails are free but depend on the wind, engines burn wood or coal |
| Ships and islands | Ships can dock at islands and are carried along by them, but have to leave before the end |
| Ships at rest | A ship stays where it is left. One with nobody aboard and no post loses height slowly |
| Pirates | One ship at a time for every 6 players in the sky, at least one. Two of the far islands are hideouts |

## Build order

Each step ends with something you can try, passing tests, a review and a commit.

| # | Step | Finished when |
|---|---|---|
| 1 (done) | **Islands of every size.** How long they stay, how they end, far islands with their own dangers and loot | Islands come and go by size over simulated days, nobody is lost without warning, and falling feels smooth with 100 ms of lag |
| 2 (done) | **Grapple** | Pulling and swinging are smooth with 100 ms of lag, on land, on islands and from one to the other |
| 3 (done) | **New puzzles** | A program solves 10,000 of each kind, with as many people as each needs, and no answer is sent to a client |
| 4 (done) | **Flying mounts** | Someone wins one over, crosses to a far island and comes home |
| 5 (done) | **Airships fly.** Building, balloons, sails, engines, steering | Four people walk about on a ship that turns and climbs, with 100 ms of lag |
| 6 (done) | **Airships fight.** Damage, sinking, repair, mooring, cannons, capture | A ship can be shot down, saved, stolen and claimed back |
| 7 (done) | **Sky pirates** | One pirate ship can be beaten by a small crew, or escaped from |
| 8 (done) | **Review and full checks**, and new builds | Everything below passes |

## Checks

- **Server:** all load tests, and a new one with 10 ships and 60 people in the sky. 99% of updates within 33 ms, and under 32 KB/s per player without voice.
- **Fairness:** grapple, mounts and ships feel smooth with 100 ms of lag and 2% packet loss.
- **Cheating:** the server alone decides on lift, damage, taming and loot.
- **Saving:** ships, what is on them, mounts and islands are neither lost nor doubled when the server is killed.
- **Old worlds** open and play as before.

## Not in this part

- Steam, queues and admin tools: Milestone 8.
- Better looks for ships, animals and people: later.

## Main risks

1. **Ships that turn.** Until now, moving things only slide in a straight line. Everything aboard has to turn along, for everyone, at the same moment.
2. **Size.** Building ships is nearly a second building system. It uses the pieces and rules of houses wherever it can.
3. **An empty sky.** With few players, pirates, wild flyers and far islands have to make it worth the trip.
4. **Patents.** Taming and riding wild flyers is close to what the lawsuit against Palworld seems to be about. Get legal advice before releasing the game. Nothing is thrown to catch an animal here.
