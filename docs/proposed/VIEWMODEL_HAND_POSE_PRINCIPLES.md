# First-person viewmodel hand/arm principles (proposed)

Status: PROPOSAL — distilled 2026-08-13 from reference-game research (Halo Reach, Tribes 3 Rivals,
CS2/Source, Halo MCC animation docs, Destiny/Overwatch GDC talks) plus a quantitative audit of
Tarsiege's seven core guns. Drives `FirstPersonArmPresentation` + Pose Studio authoring.
Viewport convention: x 0→1 left→right, y 0→1 BOTTOM→top.

## What the player may see
- Allowed: weapon · hands/gloves · distal forearms (partial) · wrist cuffs.
- NEVER: elbows, upper arms, shoulders/pauldrons, torso, jetpack, head. The fake anatomy ends at
  the forearm; the mesh cut must project off-screen at every bob extreme.
- Forearms exit the frame through the BOTTOM edge (support ≈ x 0.50–0.66, trigger ≈ x 0.75–0.95)
  or the bottom-right corner. Never the left/top edges, never the right edge above y 0.08.
- No arm pixel above y ≈ 0.32. Crosshair keep-out: no viewmodel geometry within 0.12 of (0.5,0.5).

## Canonical numbers (extracted from the accepted Spinfusor frame)
- Support glove center ≈ (0.58, 0.23); apparent width 0.063–0.082 viewport widths.
- Trigger glove center ≈ (0.80, 0.08), often mostly off-frame.
- Forearm screen axis 80–88° from horizontal (near vertical drop to the bottom edge).
- Camera-space wrist rotations are ANATOMY, not per-gun data — canonical values (camera space):
  support L euler (298.1, 262.3, 233.0), trigger R euler (0.9, 359.7, 354.8).
  Overhand carry-handle grip (mortar): LookRotation(barrelForward, worldUp).

## Arm direction rule (the one that kills "arm aims at the camera")
- Virtual shoulders sit BELOW and slightly BEHIND/AT the eye (rig override (0, −0.17, +0.04);
  never in front at eye height — that folds elbows around the near plane).
- Elbow poles: down and slightly forward, hints ≈ L (−0.05, −0.25..−0.30, +0.10),
  R (+0.10, −0.20, +0.05). Elbows must project below the frame.
- Screen test: wrist→elbow direction ≥ 30° below horizontal; forearm Δy(down) must exceed |Δz|.

## Hands & fingers
- Palm flush to the surface (gap ≤ 5 mm, penetration ≤ 2 mm); support fingers wrap the FAR side,
  thumb near side; trigger index extended. No splayed "spider" fingers (enable finger grip,
  curl 52–70 support / 80 trigger; lower the contact rather than letting tips crest the silhouette).
- If a grip can't be reached within wrist limits, MOVE THE CONTACT on the gun, not the wrist.
- Reach budget: arms total ≈ 0.49 m from the rig; support contacts must sit within ~0.90×reach of
  the left shoulder or the solver clamps/pulls (ResolveReachableGrip). Prefer contacts ≤ 0.40 m
  from the camera; distant muzzle grips are unreachable and produce hidden/short hands.

## Per-archetype
- Two-hand rifle: support under fore-end mid-frame, trigger low-right; both forearms exit bottom.
- Heavy tube (mortar): support hand OVERHAND on the carry handle (the one "hand on top" exception);
  trigger at rear grip, corner exit; thickest forearms.
- Pistol/blaster: support cup low, higher cant; single visible forearm may be thicker.
- Disc launcher: keep hands clear of the disc aperture in screen space.

## Movement/bob invariants (check at bob extremes, not just rest)
- Gun and hands move as one unit (socket-anchored targets); hands never slide on the grip.
- Arms may translate but must keep exiting the bottom edge; nothing new enters the frame.
- Screenshot eval: idle + ≥2 moving frames per gun before calling a pose done.

## Failure checklist (screenshot-checkable)
disembodied hand · arm-aimed-at-camera · elbow on screen · shoulder/torso/jetpack in frame ·
near-plane slice · fingers through mesh · wrist kink > 30° · floating hand (no contact) ·
wrong grip feature · wrong-edge exit · stick/blob forearm · crosshair intrusion ·
hand-gun slip under bob · spider fingers · viewmodel not on locked FOV.

## Known engine facts backing these rules (Tarsiege-specific)
- The 1P arm meshes carry shoulder armor: any solve that lifts upper arms into the frustum shows
  "jetpack pods / pauldrons". Keep elbows below frame and it cannot happen.
- `SetArmRenderersVisible` allowlists `arms_*` meshes; legacy `Geom_Terraformer_*` skinned weapon
  meshes stay permanently hidden.
- Support offsets are world metres in Grip_L orientation (scale-independent) as of 2026-08-13.
- When authoring `gripL` at runtime, also write `authoredGripLPosition` or the next weapon switch
  reverts the contact (ViewmodelController.BindLeftHandTarget → ResolveReachableGrip).
