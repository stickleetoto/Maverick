# F-16 (NASA NESC model): War-Thunder-style simulation layers — V1

The third stage of the F-16, after `F16_NESC_GAME_INTEGRATION_V1.md`.

**User decision (2026-12-05).** Following the research "War-Thunder-style jet air combat" (private research notes, summarised in §8), the user chose to build **all four** next stages:
1. pilot and instructor layer;
2. combat loop;
3. take-off and landing;
4. supersonic extension (provisional).

War Thunder is the reference for the *kind* of game: Realistic-battle style air combat flown with a protective mouse-aim instructor. Its public mechanics were studied. Nothing of War Thunder's data, files, assets or names is used.

**Untouched:**
- scenes, prefabs and models;
- hangar and lobby;
- legacy flight code;
- the frozen F-15 files;
- the NESC aerodynamic and thrust tables.

**One shared-core change:** an optional ground-reaction channel (§2.3).

---

## 1. Controls (in `Mav_InGame`, F-16C selected)

| Input | Effect |
|---|---|
| Mouse | Aim. The instructor flies toward it (unchanged). An aim far off the nose now rolls the lift vector onto it, then pulls. |
| W/S, A/D, Q/E | Pitch, roll and pedal overrides (unchanged). On the ground, the mouse steers and rotates. |
| Shift/Ctrl, wheel | Throttle lever, with AB above 100 % (unchanged) |
| **I** | Instructor protections on/off: G protection and ground avoidance |
| **G** | Gear up/down. Retraction is inhibited with weight on the wheels. |
| **B** | Wheel brakes. A runway start holds the parking brake until the lever passes 15 %. |
| **Left mouse button** | Gun |
| **Space** | Infrared missile. Needs a seeker LOCK, which slaves to the radar lock when it can. |
| **F** | Flares (a pair) |
| **R / F9 / F10** | After a crash: restart where the sortie started, on the runway, or in the air |
| F12 | Hide the HUD |

---

## 2. What was built

### 2.1 Pilot and airframe

**`FlightDynamics/Sim/MavPilotGTolerance`.** Built on the structure of the FAA CAMI **CGEM** model (Copeland, DOT/FAA/AM-23/5, 2021, US Government public domain).
- Perfusion pressure at the eye and the brain is the heart pressure, minus the hydrostatic column (0.7335 mmHg/cm/g, from CGEM), minus the local back-pressure (22 / 9 mmHg, from CGEM).
- It also includes:
  - a heart response above 1.4 G with a 2.5 s time constant;
  - anti-G suit and straining protection;
  - a push-pull penalty after negative G (5 s window).
- Oxygen "reserve banks" drain while flow is below demand. That gives, in order: grey-out, then blackout, then **G-LOC**. Recovery needs a full reserve and at least 6 s.
- Negative G causes redout.
- Tuned against published magnitudes: without suit or straining it blacks out at 3.5 g held for 60 s (relaxed tolerance is usually quoted at about 3.5–4.7 G; Whinnery & Forster 2013 give 4.7 G for G-LOC), and G-LOC comes about 9 s after a rapid onset to 9 G (their mean 9.1 s). The model gives grey-out at 1.3 s, full blackout at 4.8 s and G-LOC at 7.7 s, and recovery 7.1 s after returning to 1 g.
- All values other than CGEM's own are MAVERICK_TUNING. It is a game model, not a medical one.

**`FlightDynamics/Sim/MavStructuralLimits`.**
- +9 g limit (USAF fact sheet) with a 1.5 ultimate factor. Between limit and ultimate the airframe accumulates damage; at ultimate it fails at once.
- Overspeed past 800 KCAS or Mach 2.05 accumulates damage. Both figures are **community-reported**: the flight manual is distribution-limited.
- The law's own 9 g limiter normally keeps the airframe intact.

**`F16Nesc/MavF16NescPilotState`.** Steps both models from the body's published pilot-seat load factor (specific force), Mach and static pressure. It is read-only with respect to physics.

**Game effects:**
- A grey vignette, a black-out, a red-out, and a black "G-LOC" screen (`MavF16NescGEffectsOverlay`).
- A G-LOC'd pilot lets go of the controls: the command source gives hands-off pitch, roll and yaw, as in War Thunder Realistic.
- A structural failure ends the sortie.

### 2.2 Instructor (`F16Nesc/MavF16NescInstructor`, in the mouse-aim source)

All three protections are MAVERICK_TUNING game assists, not the F-16 FLCS or Auto-GCAS.

| Protection | Behaviour |
|---|---|
| **G protection** | The commanded G is held at what the pilot can sustain (about 7.5 g) once his vision or consciousness reserve runs low. |
| **Lift-vector steering** | Above 35–70° off the nose, the instructor rolls the lift vector onto the aim, then pulls. The roll direction is held when the aim is straight behind. |
| **Ground avoidance** | When a descent would hit the ground sooner than an estimated recovery (roll level, then pull 6 g, × 1.5 margin), it rolls level and pulls. It holds until the aircraft is climbing. It stands aside with the gear down near the ground. |

### 2.3 Landing gear (`F16Nesc/MavF16NescLandingGear` + core channel)

**Core change.** `MavSixDoFBody` gains an optional `groundReactionModel`. Its loads go into a new `MavFlightDynamicsLoadSet` ground-reaction channel: one contribution per step, part of the specific-force total, and applied through the same single application.
- Without a model nothing is added.
- The duplicate-refusal strings are unchanged.
- No `WheelCollider` is used: it would push on the Rigidbody behind the load boundary.

**Per wheel** (method from AGARD-AG-333 and NASA TR R-64):
- A ray along the strut finds the static ground. Colliders with a Rigidbody are skipped, so another aircraft is never taken for the runway.
- The strut is a spring-damper that never pulls.
- The tyre has rolling, brake and side friction, regularised at low slip so a parked jet does not chatter.
- The nosewheel steers ±32°, fading with speed.
- Moments are r × F.

**Geometry:**
- Wheelbase about 4.0 m and track about 2.37 m, from secondary public sources: **PROVISIONAL**.
- Rates, heights, friction, the 6 s gear transit and the 300 KCAS gear limit (community-reported) are MAVERICK_TUNING.

**Crash detection.** Any of the following ends the sortie:
- nose, belly or wingtip contact;
- a hard landing faster than 4.5 m/s sink;
- a strut past its stroke;
- gear torn off by overspeed.

A gentle nozzle touch is a *tail scrape*, not a crash.

**On the wheels the law goes direct** (`MavF16NescPilotControlLaw.GroundLaw`). Stick and pedals drive the surfaces, and the pitch integrator is held at the surface so lift-off is continuous. The mouse rotates and steers.

**Runtime airfield** (`MavWtAirfield`):
- A 3 000 × 45 m runway is drawn on the scene's ground, visual only, with no collider.
- A full stop on the wheels for 3 s rearms and repairs. This is the War Thunder Realistic loop; there is no fuel model.
- F9 starts on the runway at rest.

### 2.4 Combat (`Scripts/Game/F16Nesc/Combat/`)

**`MavWtCombatant`.** A registry of combat aircraft: team, hit radius, IR signature (×2 in AB), damage receiver, and the last step's motion.

**`MavWtGun`.**
- Public M61A1 figures: 100 rounds/s, about 1 050 m/s, 511 rounds.
- Drag, dispersion and damage are tuning.
- Rounds are plain data, swept-tested against each target's motion over the same step, so nothing tunnels.
- Tracers are drawn with `LineRenderer` (URP).

**`MavWtMissileSystem`.** A generic short-range IR missile, MAVERICK_TUNING with AIM-9-class magnitudes. It claims to be no real missile.
- It has its own integrator, never an aircraft's load boundary.
- Propulsion and drag: motor, Mach-dependent drag, and induced drag from the turn.
- Turning is lift- and structure-limited through a first-order autopilot.
- Guidance is 3-D **proportional navigation**, N′ = 4 (Zarchan; JHU APL Tech. Digest 29(1)).
- The seeker has a gimbal, field of view and track-rate limit, and aspect-dependent detection.
- Flares compete inside the field of view. Each flare is rejected with a counter-countermeasure probability of 0.35.
- The proximity fuze uses the closest approach between the two motion segments.

**Weapon users:**
- **`MavWtPlayerWeapons`:**
  - gun, missiles and flares;
  - seeker LOCK, slaved to the radar lock;
  - MISSILE approach warning, a game assist (IR missiles give no RWR warning);
  - a simple RWR: an enemy within 40 km whose nose points within 60° of the player.
- **`MavWtAiWeapons`:**
  - the enemy fires its gun on a lead solution;
  - it launches IR missiles in its forward cone;
  - it drops flares when a missile guides on it.

**`MavWtCombatScenario`.** An enemy F-15 (the existing enemy AI on its own legacy stack and Rigidbody) appears 8 s after the start, about 7 km ahead. When it is shot down, another follows 15 s later. Kills are counted.

**Not touched:** the air-to-ground freeze (`MavCombatScopePolicy`). The A2A-freeze validation's "premature declaration" list was **not** edited.

The missile and guidance code is a deliberate, user-approved start of air-to-air weapons for the NESC F-16 game path. It lives in its own `MavWt*` classes under `Scripts/Game/F16Nesc/Combat/`, separate from the frozen combat core.

### 2.5 Supersonic (PROVISIONAL)

**There is no public F-16 transonic data.**
- The NESC / NASA TP-1538 tables are valid below about Mach 0.6.
- The only public F-16C supersonic anchors found are plots at Mach 1.6+ in NASA TP-3355. They are not digitised here.

**`MavF16NescMachEffects`.** Applies provisional shapes from linear theory and generic fighter behaviour. Every one is the identity at and below Mach 0.6:
- lift slope (Prandtl–Glauert rise, then the supersonic fall);
- transonic zero-lift drag rise;
- aft aerodynamic-centre shift;
- loss of control effectiveness.

**`MavF16NescGameAeroModel`.** Wraps the unchanged NESC model. Below Mach 0.6 it returns the NESC coefficients bit for bit (checked). The NESC ownership grant accepts this wrapper only around the NESC model on the same aircraft.

**Thrust** above Mach 1.0 is the NESC table held at its edge, which is the source's own rule. Nothing is invented.

**The governor allows about Mach 2** (fact sheet "Mach 2 at altitude"). The HUD labels the provisional model whenever it is active.

**Mach gain schedule (MAVERICK_TUNING).** The provisional model stiffens pitch and weakens the surfaces, so V01's 1/q-scaled integrator could not wind in a pull. Above Mach 0.6 the effective pitch integral gain rises to 40 °/(rad/s)/s by Mach 1, its limit rises to 25°, and the rate gains are divided by the control effectiveness.

**Game-only margin gain (MAVERICK_TUNING).** V01's measured-load-factor margin gain of 1 settles a wings-level pull near 5 g; the game uses 8, which settles near 8 g. The standalone NESC pilot aircraft keeps V01's 1.

---

## 3. Ownership and safety

- **One physics writer.** `MavSixDoFBody` stays the only physics writer. Gear, pilot, instructor, weapons, AI weapons and HUD only read or return loads.
- **Missiles, rounds and flares** have their own integrators.
- **Enemies** fly on their own Rigidbodies with the existing legacy enemy stack, which never shares the player's body.
- **The standalone NESC pilot aircraft is unchanged.** Every new layer is behind a rig switch that is off by default.
- **Source scan clean:** no `AddForce`, `velocity =`, `MovePosition(`, `linearVelocity =`, `simulationEnabled = true` or `ArmedForLiveFlight =` in any new runtime file, and no `UnityEditor` in runtime code.

---

## 4. Validation

**Edit mode: `MavF16WtSimValidation`, 65 checks.**

| Check | What it covers |
|---|---|
| W1 | G tolerance |
| W2 | instructor |
| W3 | structure |
| W4 | CAS (calibrated airspeed) |
| W5 | provisional Mach, including the game aero model being bit-identical to NESC at Mach 0.47 |
| W6 | ground law signs |
| W7 | gear geometry, static loads, 50 Hz stability, moment-axis inverse |
| W8 | ground-reaction channel and duplicate refusal |
| W9 | weapons math: swept hit, PN, lift limit, IR aspect, gun lead |
| W10 | governor modes and the Mach gain schedule |
| W11 | ground mouse mapping |

**Play Mode: `MavF16WtSimSceneValidationRunner`, 30 checks, real `Mav_InGame`.** The driver is `MavF16WtSimSceneValidation`, run with `-f16wtOut`.

| Group | Checks |
|---|---|
| Air start [S] | census of every layer |
| Air start [P] | pilot model live; forced G-LOC releases the controls with W held; G protection caps W at the sustainable G; protections-off pull at Mach 1.05 |
| Air start [B] | gun hits; missile kill; flare decoy; enemy F-15 armed and shot down; MISSILE and RWR warnings; flares |
| Air start [M] | level afterburner past Mach 1.0 with the provisional label |
| Air start [A] | 25 s aimed 45° at the ground, and the instructor always pulls out |
| Runway start [G] | parked stability; take-off roll and rotation; gear retraction; slow-down and gear down below the gear limit; −3° approach with a flare; touchdown; braking to a stop; rearm |

---

## 5. Results

Unity 6000.3.16f1.

**New and affected suites:**

| Suite | Result |
|---|---|
| `MavF16WtSimValidation` | **65 / 0** |
| `MavF16WtSimSceneValidationRunner` | **30 / 0** |
| `MavF16NescGameSceneValidationRunner` | 27 / 0. The dive check now expects the provisional Mach model past Mach 0.6 instead of the 0.55 governor. |
| `MavF16NescGameIntegrationValidation` | 32 / 0 |
| `MavF16NescPilotValidation` | 56 / 0 |
| NESC flight test | 39 / 0 |

**Key numbers (Play Mode):**

| Check | Result |
|---|---|
| Gun | 139 rounds in 1.4 s; target 400 m ahead destroyed |
| Missile | tail-aspect launch at 3 km; proximity kill in 6.8 s |
| Flares | the missile was decoyed and detonated on a flare; the target survived |
| Level AB at 1 500 m | Mach 1.05 after 24.6 s (645 KCAS) |
| Protections-off pull at Mach 1.05 | about 8 g |
| Ground avoidance | aimed 45° down for 25 s; engaged at about 2 240 m AGL; lowest point 339 m |
| Parked | centre of mass 1.75 m above the ground; wheel loads 16.0 / 37.6 / 37.6 kN (nose 17.5 %) |
| Take-off (AB) | lift-off after 9.2 s at 172 kt, on the centreline |
| Landing | approach at 95 m/s; touchdown sink 1.24 m/s; stopped after 29 s of braking; rearmed |

**Run history** (the first runs failed; this is what changed):

| What failed | Cause | Fix |
|---|---|---|
| Both game suites refused to start | the NESC ownership grant only accepted `MavF16NescAeroModel` | the grant also accepts the game wrapper, only around the NESC model on the same aircraft |
| Gun 0 hits, G-protection check | test mistakes: target on the flat heading instead of the gun line; key held for only 2 frames | tests fixed |
| "CG 2.25 m" while parked | the scene's ground is at y = 0.5, not 0 | the test measures height above the ground |
| Approach crash | the test lowered the gear at about 300 KCAS, so the gear limit tore it off | the test slows down first (a real procedure) |
| Supersonic pull only 1.3 g; ground avoidance too late | V01's 1/q integrator against the provisional stiffening; the avoidance arming height was 900 m | Mach gain schedule; arming height 6 000 m |
| Pull stuck near 5 g | V01's measured-margin gain 1 | game margin gain 8 |
| Avoidance bottomed at 6 m | released mid-recovery while the mouse still pointed down | latched until climbing |

**Regressions:** see §6.

---

## 6. Regressions

Run in a throwaway worktree at `eba74d2`. Every result is unchanged from the previous stage.

| Set | Result |
|---|---|
| Official Baseline v1 gate (94 HEAD `.cs` surfaces) | **PASS: 1 585 / 0**, physics delta NONE |
| 17 frozen F-15 suites | 757 / 0 |
| F-15 pilot V1 / V2, headless and Play Mode | 49 / 0, 31 / 0 / 54 / 0, 57 / 0 |
| F-15 research closeout (Play Mode) | 39 / 0, **byte-identical** to the previous regression's report |
| NASA R1 | brick 83 / 0; F-16 37 / 1. The failure is F6 / D-F3, kept on purpose and unchanged. |
| NESC pilot suites | 56 / 0; flight test 39 / 0 |
| Game integration | 32 / 0; game scene 27 / 0 |
| New suites | 65 / 0; 30 / 0 |

The F-15 and NASA results being unchanged confirms that the core ground-reaction channel does nothing without a model.

---

## 7. Limits

- **No human flight yet.** Every number above is from automated flights with injected inputs.
- **Supersonic aerodynamics are provisional shapes, not F-16 data.**
  - Thrust above Mach 1.0 is held at the Mach 1.0 table edge, which understates afterburner thrust at speed.
  - The Mach gain schedule and the game margin gain are tuning.
- **No gear drag or flaps.** Gear and flap aerodynamics are not in the NESC data. Approaches are flown with the throttle.
- **No fuel model.** Rearm and repair only.
- **Damage.** Aircraft damage is a single health value (the existing `MavAircraftDamageState`), not War Thunder's module damage.
- **Missile, gun and IR values are tuning.** The AI's missile and flare logic is simple.
- **Pilot G model.** It is a game model anchored to two public numbers. It has no stamina or fatigue.
- **One opponent at a time.** No friendly AI.

---

## 8. Research basis (summary)

**War Thunder (public wiki and devblogs; community posts marked as such):**
- Realistic battles: one life, rearm by landing, over-G and stall consequences.
- Instructor protections.
- G tolerance and G-LOC.
- Radar, RWR, missile families and flares.

**Implementation:**
- FAA CGEM (G-effects).
- Whinnery & Forster 2013 (the G-LOC curve).
- MouseFlight (MIT) and vazgriz FlightSim (MIT): methods only, no code copied.
- AGARD-AG-333 and NASA TR R-64 (landing gear).
- Zarchan; JHU APL Tech. Digest 29(1) (proportional navigation).

**F-16 data:**
- NASA TP-1538, the source of the NESC data (valid below Mach 0.6).
- NASA TP-3355 (F-16C plots at Mach 1.6+, not used yet).
- USAF fact sheet (9 g, Mach 2, fuel).
- USAF 2017 mishap report (approach and landing speeds).

JSBSim and AeroBench data were not used.
