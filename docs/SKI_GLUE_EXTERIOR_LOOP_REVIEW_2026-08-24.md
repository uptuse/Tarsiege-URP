# Ski Glue Exterior Loop Review — 2026-08-24

## What changed

`ReliquaryBaseForge` now authors a large exterior wall-loop on the south side of
Crown Relay (`CarvedBroadside_Exterior_WallLoop`). It is a 30 m centreline-radius,
24 m-wide U-trough with a long eastern lead-in and a 315-degree loop ending in an
open momentum exit.

This is a level-geometry test feature. The loop addition did not change movement
physics, armor values, speed limits, ski glue, flight, or bomb-dive code.

## Video review

Review video:

`Captures/SkiGlueExteriorLoop/ski_glue_exterior_loop_review.mp4`

Capture conditions:

- production Medium player prefab and production loop collider;
- deterministic 120 Hz motor ticks recorded at 30 fps;
- 40 m/s westbound entry;
- ski + thrust held continuously;
- zero steering input;
- cyan wake retained so the travelled line remains readable through the deep
  trough wall.

## Current verdict

**The 40 m/s traversal does not complete the loop.** Ski glue engages on the
lead-in and carries the character up the left wall, but speed falls below the
hold threshold before the crown. The character peels and falls back into the
bottom of the loop.

Do not describe the exterior loop as a successful ski-glue traversal yet. The
video is evidence of the current failure mode, not a passed acceptance take.

## Reproduction harness

`Assets/Scripts/Runtime/Playtest/SkiGlueLoopVideoDirector.cs` is marker-gated and
does nothing during normal play. To capture again, create
`Tools/playtest/SKI_GLUE_LOOP_VIDEO_ENABLE`, enter Play Mode in
`TarsiegeSandbox`, wait for the DONE log, then remove the marker before normal
development continues.
