# Inventory Icon Approval Set

Each PNG compares two renders of the same authoritative in-game weapon model:

- **A** — polished production render retaining the live model's materials and silhouette.
- **B** — cyan holographic/blueprint render of the same model and angle.

The Drop Bomb and Pulse Cannon are represented by their actual runtime forms. Drop Bomb uses the wired faceted projectile; Pulse Cannon uses the Dart's twin forward-mounted system because neither weapon has a handheld viewmodel. Their internal asset IDs remain `HavocBomb`, `VehicleBlaster`, and `Shrike` for compatibility.

These are approval sheets, not live station icons. After approval, the selected halves should be exported with true alpha and installed under `Assets/Resources/UI/Inventory/Weapons/`.

Generated with built-in ImageGen from Unity MCP captures. Prompts required exact silhouette/proportion preservation, no invented attachments, a faithful production render for A, and a matching holographic render for B.
