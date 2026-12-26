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

# Milestone 2 risk test: loose logs

Run on 2026-12-25 on the development PC, sharing its processor with the bots. **Pass**, so logs stay
physical and the fixed-animation fallback isn't needed.

200 players crowded together with 100 ms lag and 2% loss, on the real land. Every player could see all
the logs, and kept kicking them, so about 100 were rolling rather than the planned 30.

| | No logs | 2,000 logs, about 100 rolling | 2,000 logs, about 215 rolling | Limit |
|---|---|---|---|---|
| Disconnects | 0 | 0 | 0 | 0 |
| Updates within 33 ms | 100% | 100% | 100% | 99% |
| Game update, 99% faster than | 9 ms | 16 ms | 19 ms | 33 ms |
| Slowest step with physics | 13 ms | 20 ms | 26 ms | 33 ms |
| Download per player | 14.2 KB/s | 22.4 KB/s | 23.0 KB/s | 32 KB/s |

The first two columns were measured on the final version, the last on a slightly earlier one. Each run lasted
about 35 seconds. Logs add about 5 ms per update; what takes that time hasn't been pinned down.

Two players, one lagged, dropping, striking, climbing over and digging under 50 logs
(`tools/test-logs.sh`): both end up with every log in exactly the same place,
in 8 of 8 final runs. Earlier runs found logs that shook for ever, half sunk into the ground; those are now lifted out.

- Walking over logs at rest is usually predicted within 3 cm. Bigger slips happen now and then when
  wedged between several logs at once, because the engine frees a character from them in an order that differs
  between computers. In the last 10 runs of `tools/test-logs.sh` the largest was 46 cm and the rest stayed below
  20 cm, so the test allows 60 cm. Slips of 71 to 78 cm were missed jumps, cured by letting a jump work just
  after losing one's footing and just before landing.
- Being on a log when someone knocks it away corrects a lagged player by up to about 1.5 m.
- Rolling logs pass through players.
- Since this test, logs also float and are saved. They only exist on the mainland, not on islands.

## Delays under packet loss (Milestone 2, gathering)

How long a request takes to be answered, such as picking something up. 134 requests per run, on the 100 ms simulated line:

| Packets lost | Typical | 99% faster than | Slowest |
|---|---|---|---|
| 0% | 0.17 s | 0.19 s | 0.19 s |
| 2% (two runs) | 0.17 s | 0.45-0.51 s | 0.57-0.59 s |
| 8% (two runs) | 0.17 s | 1.4-1.6 s | 1.7-2.0 s |

These messages arrive in order, so one lost packet holds up the ones behind it, and the network library waits
longer each time as its estimate of the ping grows. Moving isn't affected. Look at this again when
Steam's networking is tried, or if players on bad connections complain.
