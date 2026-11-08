# First-person hand fitting

Open a `*_WORKING.blend` file in this directory. These are artist copies; the generated `*_Cleanup.blend` files remain untouched.

## Start

1. Work on frame 1.
2. Press Numpad 0 for the gameplay camera.
3. Press `Z`, then choose **Rendered** to judge the actual silhouette and lighting.
4. Use `Alt+Z` for X-ray while a control is hidden behind the gun.

The Outliner is organized into controls, weapon, hands/rig, and review camera/lights. `CTRL_Wrist_Right` is selected when the file opens.

## Right hand: fit in this order

1. Move `CTRL_Wrist_Right` so the hand reaches the pistol/rear grip.
2. Rotate `CTRL_Palm_Right` so the palm and wrist naturally wrap the grip.
3. Move `CTRL_ElbowPole_Right` down, right, and back toward the player's right shoulder. This controls which way the elbow bends.
4. Leave `CONTACT_Right_TriggerGrip` on the trigger/contact point. The right index fingertip is constrained to it.
5. Select `RIG_Tactical_Hands`, enter Pose Mode with `Ctrl+Tab`, and curl the thumb, middle, ring, and pinky bones around the grip if needed.

Use `G` to move and `R` to rotate. Add `X`, `Y`, or `Z` to constrain an operation. For precise work, open the Item panel with `N`.

## Left hand

Repeat the same order with `CTRL_Wrist_Left`, `CTRL_Palm_Left`, and `CTRL_ElbowPole_Left`. The left hand is the support hand, so prioritize a convincing palm contact and a relaxed elbow path toward the left shoulder.

## Validate

1. Return to the gameplay camera with Numpad 0.
2. Check that the right hand visibly owns the trigger/grip rather than approaching from the left side of the body.
3. Check the wrist for an unbroken forearm-to-hand line.
4. Check that neither elbow cuts across the weapon or camera.
5. Scrub frames 1–72. The hands must remain attached throughout weapon motion.

## Do not

- Do not move `CTRL_Weapon_Motion` to fix a hand pose.
- Do not Apply Transforms to the weapon, controls, armature, or hand mesh.
- Do not edit the armature rest pose.
- Do not delete constraints.
- Do not move `CONTACT_Right_TriggerGrip` unless the audited trigger/contact point is genuinely wrong.
- Do not overwrite a generated `*_Cleanup.blend` file.

Save versions with `Ctrl+Shift+S`, for example `_v02.blend`. When a gun is ready, keep frame 1 as its final cleanup pose and save normally.
