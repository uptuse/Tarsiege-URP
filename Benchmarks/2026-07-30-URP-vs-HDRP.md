# Tarsiege URP vs HDRP — macOS FPS comparison

Date: 2026-07-30

Hardware: Mac mini, Apple M4 (10-core CPU), 24 GB unified memory

Runtime: Unity 6000.5.3f1, Metal, 1920×1080 window, vsync and target-frame-rate
caps disabled, Showcase features enabled, 180 warmup frames followed by 600
measured frames. The player window was explicitly foregrounded for both runs.

## Equal internal resolution (native 1920×1080)

| Pipeline | Average frame | Median | p95 | p99 | Presented FPS |
|---|---:|---:|---:|---:|---:|
| Upgraded URP | 28.10 ms | 27.20 ms | 32.26 ms | 34.89 ms | 35.6 |
| HDRP | 40.68 ms | 40.41 ms | 42.42 ms | 44.04 ms | 24.6 |

At equal internal resolution, upgraded URP delivered 44.8% more frames per
second and reduced average frame time by 30.9%.

FrameTimingManager reported 26.87 ms GPU time for URP and 60.99 ms for HDRP.
These timings can include Metal queue/presentation behavior, so presented FPS
and wall-clock percentiles are the primary comparison.

## Current Showcase presets (not resolution-equivalent)

| Pipeline | Internal scale policy | Average frame | Presented FPS |
|---|---:|---:|---:|
| Upgraded URP | Fixed 125% | 33.33 ms | 30.0 |
| HDRP | Dynamic 72–100% | 23.35 ms | 42.8 |

This preset comparison favors HDRP throughput because it can shade far fewer
pixels. At the endpoints, URP's 2400×1350 internal buffer contains 4.34× as
many pixels as HDRP's 1382×778 minimum internal buffer.

## Caveat

HDRP emitted a Metal pipeline-state error for `Hidden/InternalClear` with an
`R8Uint` attachment in every measured run. The player continued and completed
the benchmark, but the failed pass may affect HDRP visual correctness and cost.
