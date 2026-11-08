# Movement — owner feel contract

## Current decision (2026-08-23)

Momentum and immediacy outrank the older glide-jet tuning notes. The owner play-tested the
2026-08-20 restoration and rejected it because movement felt slow and clunky.

- `PlayerMotor` intentionally does **not** enforce `jetForwardSoftCap` or
  `jetVerticalSoftCap`. The serialized fields remain for compatibility, but they are inactive.
- Jet thrust must not clamp total velocity or trim momentum earned from skiing, falling, impacts,
  or another source.
- Diving intentionally uses ordinary `ApplyAirControl`; do **not** automatically call
  `ApplyDiveSteer` or force the player toward a sampled fall line.
- `MovementTests.Jetpack_GroundedHold_LiftsOffQuickly` remains a known expected red while its old
  capped-glide assertions describe rejected behavior. Do not make it green by restoring caps.
- Findings F0060/F0061 and the 2026-08-20 movement review are historical records, not current
  implementation instructions.

Do not reintroduce any of those hooks as a cleanup, regression fix, test repair, or documentation
reconciliation. Changing this contract requires a new explicit owner decision followed by a live
feel test in the Unity Editor; compile success and numeric reasoning alone are insufficient.
