# Performance workbench

This checkout tracks VibeSkua v2.1.7 on the local branch `codex/performance-lab`. The installed client is not changed by this checkout.

## Goal

Reduce CPU, GPU, and memory use for six or more clients while preserving login, scripts, combat, and account state. “Negligible” usage is not a realistic absolute target while the AQW client and scripts continue doing work. We need a measured target against the current release before choosing tradeoffs.

## How to compare changes

Use the same PC, map, server, script, account count, and time window for each run. After a two minute warmup, record a 60 second average and peak for:

- CPU per client and for the manager, plus total system CPU
- GPU 3D and Copy engine use
- private bytes / working set per client and total memory
- launch time and script responsiveness

The first local capture helper is `tools/Measure-VibeSkua.ps1`. With the accounts running, use `pwsh -File .\tools\Measure-VibeSkua.ps1 -Seconds 60`; it writes per-process CPU, working set, private bytes, and GPU 3D/Copy samples to a CSV. GPU columns can be empty on systems without the Windows GPU Engine counters. Compare CSVs from a one-client and six-client run; don't treat the capture itself as a benchmark verdict.

Compare 1, 3, and 6 clients in these states: foreground, hidden tabs, and headless. Also compare idle accounts with accounts running scripts. Repeat each case so a transient game or server load does not decide the result.

## Findings in the v2.1.7 source

- Hidden tabs and headless mode already cap Flash to 2 FPS and LOW quality. Headless also mutes the game.
- The tab status poll batches game values into one `GetGameObjects` call per second. Its comment says this replaced about 25 calls per second on the game drawing thread; preserve this batching.
- Each client still runs a one second UI timer for status/army coordination and to reapply graphics limits. `ClientLimits` reads Flash stage settings on that timer. Measure the COM/game-thread cost before changing the interval or retry behavior.
- Hiding a client can force a compacting GC and trim the working set. That can lower the reported resident memory, but may raise CPU on later page faults. Treat it as a memory versus CPU tradeoff and measure both.
- The release includes an experimental 32-bit-client mode for lower memory per client. It is not a CPU optimization and can increase address-space pressure; evaluate separately.

## Candidate work, in order

1. Establish repeatable per-process CPU/GPU/memory baselines before changing scheduling.
2. Find costly polling and repeated Flash/COM reads. Batch reads and make unchanged status updates event-driven where the game exposes reliable events.
3. Back off nonessential background UI/status work for hidden clients, while keeping script and network work responsive.
4. Reduce allocations and copies in packet, status, and UI update paths; use bounded caches and pooled buffers only where profiles show allocation pressure.
5. Keep CPU-bound analysis off the Flash/UI thread. Parallelize independent startup or offline parsing work, not calls into Flash/COM or per-frame game operations.
6. Test Windows EcoQoS/background priority as an opt-in fairness control only if hidden clients are starving the foreground account. It can make background scripts slower and does not remove their total work.

## Constraints

- Lower FPS and headless rendering reduce rendering cost; they cannot remove game logic, networking, or script CPU work.
- More parallelism can increase contention and total CPU usage. Prefer fewer operations and fewer wakeups over more threads.
- Never run `BuildProject.bat` on `main`: the repository README says that path can pull, merge, and push remotes. Build only from this feature branch after reviewing the script.
- No performance claim is accepted without a before/after measurement on the same workload.
