# Milestone 8: closed tests with friends

**Status:** done 2026-12-27, except for a try on a real Linux server. The user decided what is marked as decided below. The other rules were chosen by Claude.

**Goal:** friends can join a server over the internet, nobody can play as somebody else, the admin can keep order from inside the game,
and nothing is lost when something breaks. The first plan had Steam in this milestone. That moved to Milestone 9.

## Decided by the user

| Topic | Decision |
|---|---|
| Steam | Not yet. Closed tests use names and one shared password |
| Server | Where it runs is decided later. Everything is prepared for any Linux server |
| Testers | Only friends |
| Cheating | The server flags what is suspicious, players can report others, and an admin decides. No extra program, no automatic bans |
| Admin tools | A window in the game: players online, reports, go to someone, watch unseen, kick, ban, give back lost items, announce. No web page |
| Test world | May be reset, if that is announced. "Never resets" begins with Early Access |
| Extras | Problem reports, and a settings menu |

Sound, music and a better first hour were offered and not chosen for now.

## Rules

| Topic | Rule |
|---|---|
| Password | Set on the server, typed once in the first menu and remembered. It is never sent: the game only proves that it knows it. After 5 wrong tries an address waits a minute |
| Names | The first computer that uses a name keeps it, by a secret key in the player's own folder that never leaves it. An admin can free a name, for a new computer |
| Admins | Listed by name on the server, and only once that name has its key, so nobody can become admin by being first |
| Bans | By key and by address, with a reason and an end, or for good. A banned friend sees why |
| Full server | A queue that shows the place in it. Whoever lost their connection comes first for 5 minutes. Admins never wait |
| Watching unseen | The admin has no body meanwhile, can't touch anything, and it is written down |
| Giving back items | From what the server wrote down about deaths and losses, so an admin gives back what was there, and nothing else by accident |
| Suspicion | Aim that follows people too exactly, hits far above what is usual, and requests a real game never makes. It only makes a line in the reports |
| Backups | A copy of the world each hour and at each start. The last 24 hours and one a day for 14 days are kept. Going back is one command |
| Problem reports | A key opens a note. A picture is only added if the player leaves that ticked. After a crash the game offers to send what happened the next time it starts |
| What is kept | Reports hold the name, the note, the game version, the place and the last events. No address, and nothing else about the computer than its graphics card and system |

## Build order

Each step ends with something you can try, passing tests, a review and a commit.

| # | Step | Finished when |
|---|---|---|
| 1 (done) | **Joining safely.** Password, names that belong to a computer | A wrong password and a stolen name are both refused, also by someone who listens in |
| 2 (done) | **Admins.** The window, going to and watching people, kick, ban, free a name, announce, a record of what admins did | An admin finds and bans someone, who can't return, and sees it in the record |
| 3 (done) | **Reports and suspicion.** Players report others, the server flags, lost items can be given back | A bot with perfect aim is flagged, and 200 usual ones are not |
| 4 (done) | **Queue and backups** | The 201st waits and gets in, and a world comes back from a copy after its file is destroyed |
| 5 (done) | **Settings menu.** Volume, mouse, keys, graphics, window | Every setting works at once and is still there after a restart |
| 6 (done) | **Problem reports** | A note with a picture, and a crash, both reach the server |
| 7 (done) | **Any Linux server.** One folder, one settings file, starts by itself again, instructions | It runs from the instructions alone. Tried on this computer with the game for Windows only, never yet on a real Linux server |
| 8 (done) | **Review and full checks**, new builds and a page for your friends | Everything passes. The checks that measure smoothness only do so while the computer is not busy with something else. The guide is in `docs/friends` |

## Not part of it

Steam, an anti-cheat program, a web page for admins, sound and music, recruitable helpers.
