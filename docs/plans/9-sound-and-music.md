# Milestone 9: sound and music

**Status:** built and checked 2026-12-28. Still open: new builds, and nobody has judged the sounds and music by ear yet. The user decided what is marked as decided below. The other rules were chosen by Claude.

**Goal:** the world can be heard. With eyes closed, a player can tell what they walk on, where a wolf is, that rain has begun and that a cannon
went off behind them. Now and then there is quiet music, and most of the time there is none.

## Decided by the user

| Topic | Decision |
|---|---|
| Sounds | Free recordings that anyone may use for anything (CC0), with a list of where each came from. No AI service |
| Music | Like that of Minecraft or Valheim: calm, sparse, with long silences. Our own pieces, never copies of theirs |
| When music plays | Now and then while exploring, and in the first menu. Not in fights, and no theme of its own for the sky |
| Voices | Players grunt, gasp and breathe hard, without words. Bandits and pirates shout without words |

## Rules

| Topic | Rule |
|---|---|
| Who hears what | Only what the game already shows a player makes a sound, so sounds never tell cheaters more. The server sends nothing new |
| Warnings | What an animal or a bandit is about to do can be heard as well as seen: a growl before a leap, a shout before a blow |
| Steps | By what is under the feet: grass, leaves, dirt, sand, stone, snow, mud, wood, water. Sprinting is louder and sneaking up behind someone still can be heard |
| Repeats | Each sound that is heard often has several recordings, never the same twice in a row, with a little difference in pitch |
| Walls | Whatever is behind walls or rock sounds muffled, like voices do already |
| How many | At most 40 at once. The furthest and quietest make room |
| Surroundings | Wind that grows with height and weather, birds by day, crickets by night, frogs in the swamp, rain on roofs, fire, streams and falls, drops in caves. They fade into each other within seconds |
| Music | One piece, then 4 to 9 minutes of nothing. It never begins in a fight, and fades away when one starts. Calmer pieces at night |
| Settings | Sliders for everything, sounds, music and voices |

## Build order

| # | Step | Finished when |
|---|---|---|
| 1 (done) | **Recordings.** A tool that fetches, cuts and evens them out, and writes the list of sources | One command makes every sound again from its source |
| 2 (done) | **Steps, bodies, work, fights** | Everything a player does can be heard, also when others do it |
| 3 (done) | **Animals, bandits, pirates, ships and guns** | Every warning can be heard |
| 4 (done) | **Surroundings and weather** | Each region, night, cave and storm sounds different |
| 5 (done) | **Menus and windows** | Every click answers |
| 6 (done) | **Music** | Seven pieces, in the menu and now and then while exploring |
| 7 (done) | **Review and full checks**, new builds | Everything passes, and it costs next to nothing in frame time |

## Not part of it

Spoken words, music in fights, a theme for the sky.
