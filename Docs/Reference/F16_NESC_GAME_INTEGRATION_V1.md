# F-16 (NASA NESC model) in the game scene — V1

This is the second stage of bringing the F-16 to completion, after `F16_NESC_PILOT_CONTROLLED_V1.md`. It lets the player fly the NESC F-16 in `Mav_InGame`.

User decisions (2026-12-01):
- Selecting the **F-16C always flies the NESC F-16**; every other aircraft keeps the legacy path.
- **Mouse aim with keyboard override.**
- Scope: **flight, a judder-free camera, a game HUD, and the existing air-to-air radar and lock.** Air-to-ground stays frozen.

**Untouched:**
- Hangar, lobby and every scene asset.
- Legacy flight code. The one exception is a single guard line at the top of `MavFreshBootstrap.Awake`.
- `F16/*`, `MavSixDoFBody`, the atmosphere, and the NESC physics and control law.

---

## 1. How it works

**The takeover.** `MavFreshBootstrap.Awake` first calls `MavF16NescGameEntry.TryTakeOver(this)`.
- It takes over only in `Mav_InGame`, with `setupOnAwake` on, a selection present, and the F-16C selected.
- When it does, the bootstrap returns at once, so the legacy stack is **never built**:
  - no jet, aero body, engine, instructor, Rigidbody rewrites or air start;
  - the scene's applier never applies the F-16C, so the frozen Morelli auto-setup builds nothing.
- If anything throws while building, the NESC objects are destroyed and the legacy path runs as before.

**What gets built:**

| Object | Content |
|---|---|
| `Mav_Player` (physics) | `MavF16NescPilotRig` with the mouse-aim command source. Starts straight and level from a NESC trim at **1 500 m, 165 m/s (Mach ≈ 0.49)** under its own ownership authority (owner `F16NescPilotControlled`). No collider, renderer or camera. It takes the name `Mav_Player`, so the player resolver, enemy AI and the air-to-air stack find it. |
| `Mav_Player_RenderPose` | `MavF16NescRenderPoseFollower` plus a copy of the scene's F-16 visual (`Assets/F16.prefab`, colliders stripped, bounds centred on the CG). It records the physics pose every step and interpolates every frame, before the camera reads it. |
| `MaverickFresh_MouseFlightRig` (existing) | Now follows the render pose, so the camera and the aim reticle are interpolated, never stepped at 50 Hz. |
| `Mav_F16Nesc_GameSession` | `MavF16NescGameSession` (aim centring, start status, ground impact and restart) and `MavF16NescGameHud`. |
| Air-to-air | `MavF22SensorSuite` and `MavRadarSignature` (team 0), plus the track owner, radar and lock authority from `MavCASStarterBootstrap.Setup`. |

**Legacy objects.** The old `Mav_Player` is renamed `Mav_Player (legacy, inactive: NESC F-16 flying)` and deactivated. `MavFreshHud` is disabled.

---

## 2. Controls

| Input | Effect |
|---|---|
| Mouse | Moves the aim reticle. The aircraft pitches and rolls toward it (see the mapping below) |
| W / S | Pitch override (load factor), held |
| A / D | Roll override, held |
| Q / E | Pedals (sideslip) |
| Shift / Ctrl, mouse wheel | Throttle lever 0–110 %: 100 % = MIL, above 100 % = AB |
| C / LeftAlt | Free look (unchanged) |
| X / Z / Backspace | Radar: cycle target, mode, clear lock (unchanged) |
| F12 | Hide the HUD |
| R | Restart after a ground impact |

**Mouse mapping (`MavF16NescMouseAimPilotCommandSource`):**
- **Pitch.** The aim elevation error *e* gives a pitch-rate demand q = 2.5·*e* (at most 0.6 rad/s). That becomes a load-factor increment Δn = V·q/g0. Δn is divided by the control law's load-factor range on that side of neutral stick, so an aim on the nose gives exactly zero stick. Mouse pitch is limited to −0.5…1.
- **Roll.** Near the nose the mouse levels the wings; off the nose it banks toward the aim, blending over 10° off-axis. Mouse roll is limited to 0.6 stick, about 160°/s.
- **Yaw.** None from the mouse.
- **Keys.** A held key takes its axis over at 6/s and gives it back when released.
- All of this is **MAVERICK_TUNED_NON_AUTHORITATIVE** game feel. It touches no physics.

**Throttle (`MavF16NescThrottleLever`):**

| Lever | NESC throttle | Meaning |
|---|---|---|
| 0–100 % | 0–0.5 | idle to MIL |
| 100–110 % | 0.5–1.0 | MAX (afterburner) |

The lever starts at the trim throttle.

**HUD:**
- KTAS and KEAS, Mach, altitude, G, AoA.
- Throttle percentage, with "AB" in the afterburner range, and thrust.
- Amber **MACH LIMIT** while the governor is acting.
- Red **BEYOND MODEL MACH 0.6** when the aircraft is past the model's limit.
- The lock line from the existing lock authority.
- Boresight, aim and flight-path markers drawn at the render pose.

---

## 3. Standalone prefab: judder fixed

In `F16_NescPilotControlled_V1.prefab` the chase camera was a rigid child of the uninterpolated 50 Hz physics root. That makes the view step at 50 Hz. The same structure in the F-15 R2 prefab is the likely cause of the "vibration" reported in PR #33.

The visual and the camera now sit under a `Render Pose` child that detaches on Awake and interpolates. The flight physics is unchanged.

---

## 4. Validation

(Results are recorded in §6 after the run.)

**Edit mode: `MavF16NescGameIntegrationValidation`**

| Check | What it verifies |
|---|---|
| G1 | the takeover decision table |
| G2 | the lever mapping |
| G3 | mouse mapping: signs, zero on the nose, magnitudes, limits, no mouse yaw |
| G4 | key override and the blend back to the mouse |
| G5 | the source contract |
| G6 | the MouseAim rig has a single command source |
| G7 | the spawn trim and envelope; the case-11 trim is unchanged |
| G8 | the follower's interpolation fraction |
| G9 | the prefab structure |

**Play Mode: `MavF16NescGameSceneValidationRunner`.** The driver is `MavF16NescGameSceneValidation`, run with `-f16ngOut`. It loads the real `Mav_InGame` scene.

| Check | What it verifies |
|---|---|
| Census | one camera and one listener, one armed body, owner 6, one operational source, no active legacy component, resolver, HUD, body flags, air-to-ground frozen, air-to-air installed |
| Judder at 144 fps | the render pose's speed matches the physics speed within ±5 %; the raw physics pose is shown to judder |
| Flight with injected aim and keys | hold, aim up, aim right, W, AB on the HUD |
| Radar | a target ahead is tracked, locked, and appears on the HUD |
| Mach governor | a dive at 110 % lever triggers the governor and the HUD warning |
| Legacy unchanged | F-22A and no-selection (with F-16C still stored as the aircraft) keep the legacy stack |

---

## 5. Limits

- **No human flight yet.** Gains, mouse mapping and camera feel need a person flying them. The V01 gains are still untuned for this aircraft.
- **No ground model.** Below 2 m the game freezes; press R to restart.
- **No targets in `Mav_InGame`.** Locking is exercised by the test target. In play, a lock needs a target spawned into the scene.
- **Dives can overspeed.** A steep dive can still exceed Mach 0.6. The HUD shows red, and nothing is hidden.
- **Remembered selection.** The F-16C choice persists in PlayerPrefs, so opening `Mav_InGame` directly flies the NESC F-16 if it was the last aircraft chosen.

## 6. Results

(Filled in after the run.)
