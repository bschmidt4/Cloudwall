# Milestone 0 risk tests

Run on 2026-12-25 on the development PC, with bots and servers sharing its processor. These numbers
are a guide only; a rented server gives the real ones in Milestone 8.

## 200 bots for 30 minutes: pass

Two servers ran side by side, using a build from before digging was added.

| | Crowded, 100 ms lag, 2% loss | Spread out | Limit |
|---|---|---|---|
| Disconnects | 0 | 0 | 0 |
| Updates within 33 ms, average | 99.97% | 99.99% | 99% |
| Updates within 33 ms, worst 10 seconds | 94.33% | 98.00% | |
| Slowest update | 138 ms | 110 ms | |
| Download per player | 14.2 KB/s | 1.0 KB/s | 32 KB/s |

Updates ran late in only two 10-second reports, at 940 s and 1050 s. Both servers slowed down in the
same reports, so the cause was probably other work on the PC, but it was not identified. Watch for it
when testing on a rented server.

## Moving island at 1 m/s: pass

Two automated players, 100 ms lag, 2% loss: no position corrections, no visible jerks, and all 34
swings landed in the last run.

## Digging: pass

Two players and the restarted server had identical ground, and the cellar stairs worked. A player can
be corrected by up to about 3 m when the ground changes under them.

## Look: speed passes, style awaiting approval

11-12 ms of graphics time per frame at 3277x1440 on an RX 6700 XT. 60 fps allows 16.7 ms.
