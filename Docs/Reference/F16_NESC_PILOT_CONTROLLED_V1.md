# F-16 (NASA NESC model), pilot-controlled V1

Configuration id: `F16_NESC_S119_PILOT_CONTROLLED_V1`.

This is the first powered F-16 a person can fly on Maverick's 6-DoF path. It is the first stage of the decision (2026-12-01) to bring the F-16 to completion before the F-15.

It is a **dedicated aircraft**: its own prefab, its own scene and its own ownership state. The game scenes, the legacy flight code, the frozen Morelli/TP-1538 F-16 and `MavF16SelectionAutoSetup` are untouched. Integrating it into `Mav_InGame` is a later phase.

---

## 1. What it is

| Part | Content | Source / status |
|---|---|---|
| Aerodynamics | NASA NESC F-16 tables: CX(α,δe), CZ0(α) with the β/δe terms, Cm(α,δe), the \|β\| Cl/Cn tables with sign(β), aileron and rudder control power, damping tables | `F16_aero.dml`, SHA-256 `82796577…7e51`, generated into `F16Nesc/MavF16NescTables.cs` |
| Moment reference | the tables are about 35 % MAC; moments are transferred to the CG at 25 % MAC as r × F: Cm += 0.10·CZ, Cn −= 0.10·(c̄/b)·CY | NESC convention (Vol II; the DML leaves the transfer to the host) |
| Thrust | T_IDLE / T_MIL / T_MAX over Mach 0–1 and 0–50 000 ft. PWR = 100·throttle, so military power is at throttle 0.5. Static thrust is included | `F16_prop.dml`, SHA-256 `e5fd7772…15c6` |
| Engine dynamics | **none**: thrust follows throttle instantly, as in the NESC model | not invented |
| Mass, inertia | 637.1595 slug (9 298.6 kg); Ixx 9 496, Iyy 55 814, Izz 63 100, Izx 982 slug·ft² | `F16_inertia.dml`, SHA-256 `e11d4eba…3c4a` |
| Geometry | S 300 ft², b 30 ft, c̄ 11.32 ft | same |
| Surface limits | elevator ±25°, aileron ±21.5°, rudder ±30° | NESC check-case mixer |
| Actuators | none (no rate limit, no lag): the NESC model has none | stated |
| Atmosphere | the shared standard atmosphere (`MavAtmosphereModel`, geometric altitude) | Maverick convention, unchanged |
| Gravity | standard g0 = 9.80665 m/s², carried once through the load set; Rigidbody gravity off | the same constant the trim solver uses |
| Control law | Maverick Mach governor + the existing Maverick F-16 control law v0.1 (load-factor stick, 270°/s roll, sideslip pedal, yaw damper, AoA/g/roll limiters), called through `MavF16ControlLawV01.Compute` without editing it | **MAVERICK_TUNED_NON_AUTHORITATIVE**, not the F-16 FLCS |
| Spawn | powered straight-and-level trim at the NESC case-11 condition (10 013 ft, 565.7 ft/s, about Mach 0.51) | `MavF16NescTrimReference` |

**Three masses, kept apart:**

| Value | Where it comes from | Used here |
|---|---|---|
| 637.1595 slug | NESC DML | **yes** |
| 637.16 slug | Maverick's frozen F-16 (TP-1538) | no, untouched |
| 637.26 slug | NASA Vol II Table 7 | no |

**Lineage of the data** (`Docs/Validation/NASA/R2_RESEARCH/R2_DF_LINEAGE.md`):
- TP-1538 (1979) → Stevens & Lewis → Morelli `f16_aero.m` → Garza & Morelli TM-2003-212145 → NESC DAVE-ML.
- These are the same numbers Morelli's 1998 polynomial was fitted to. The tables do not carry that polynomial's fit errors (D-F1…D-F3) or its asymmetry for negative β.

---

## 2. What it does not claim

- It is **not the F-16 FLCS.** The control law is Maverick tuning.
- It is **not valid above Mach 0.6.** The public model has no Mach effects. The Maverick Mach governor keeps the aircraft below that limit:
  - Throttle is limited from Mach 0.55 and reaches idle at Mach 0.60.
  - Above Mach 0.60 it raises the nose, up to 0.3 of stick.
  - It adds no force and no drag.
  - In a steep dive the aircraft can still overspeed. The HUD then shows a red "beyond Mach 0.6" line, the peak Mach and the time spent over the limit.
- **No engine lag, no actuator dynamics, no landing gear or ground, no fuel burn.**
- α outside −10…45°, |β| above 30° and the elevator beyond ±24° hold the tables at their edge, as the source specifies. The HUD shows this in red.
- It does not match real-aircraft flight tests. The NESC model is itself a simulation model built from 1979 wind-tunnel data.

---

## 3. Ownership

- **New owner state:** `MavFlightPhysicsOwner.F16NescPilotControlled = 6`, mirroring the F-15 pilot owner (5).
- **Entry:** only through `MavFlightPhysicsOwnership.TryEnterF16NescPilotControlledOwnership`, behind its own safety hold `allowF16NescPilotControlledOwnership`. The hold is OFF by default; the rig releases it only on its own authority.
- **Refusal conditions.** Entry is refused unless every one of these holds:
  - the configuration id matches exactly;
  - density comes from the standard atmosphere;
  - g0 is carried through the load set;
  - no other six-DoF body is armed;
  - legacy writers are quiet;
  - the aircraft-layer grant (`MavF16NescPilotOwnershipGrant`) agrees.
- **The grant itself** requires exactly NESC aero + NESC thrust + `MavF16ControlActuator` + one enabled NESC pilot law. It refuses if the Morelli, TP-1538, Garza–Morelli, V01, auto-setup or reference-rig components are present.
- **Every step:** all of the above is re-checked. Any loss sends the owner to Fault, which disarms the body.
- **Mach is not a grant condition**, so overspeed never removes physics in flight.
- **Other owners are unchanged.** Legacy, Shadow, F16Replacement (still Unity gravity), Fault and the two F-15 owners keep their rules. Each of them now also refuses entry while the NESC F-16 owns physics, and the NESC F-16 refuses entry while any of them does.

---

## 4. How to fly it

**From the scene:**
1. Open `Assets/MaverickFresh/Scenes/F16Nesc/F16Nesc_PilotFlight.unity`.
2. Press Play.

**Alternatively:**
1. Open an empty scene.
2. Run **Maverick / F-16 NESC / Place Pilot-Controlled F-16 In Scene**.
3. Press Play.

**Rebuilding the assets.** Use **Build Pilot-Controlled Prefab** and **Create Flight Scene**. Headless: `-executeMethod MaverickFresh.FlightDynamics.EditorTools.MavF16NescPilotPrefabBuilder.BuildAllBatch -quit`.

**Controls:**

| Key | Control |
|---|---|
| W / S or ↑ / ↓ | pitch. The stick commands load factor: neutral holds 1 g, full aft 9 g, full forward −3 g |
| A / D or ← / → | roll. Full stick commands 270°/s |
| Q / E | pedals |
| Shift / Ctrl | throttle. Starts at the trim throttle; 0.5 = MIL, 1 = MAX |
| F1 | hide the HUD |

**HUD:** Mach, KEAS, TAS, altitude, α, β, nz, surfaces, throttle/PWR and thrust. It also shows the governor's state, the peak Mach and the time beyond Mach 0.6, table-edge holds, the owner and the start status.

**Visual.** The existing `Assets/F16.prefab` model is copied as a child with colliders removed. Its renderer-bounds centre sits at the CG. This placement is an asset convention, not a measurement.

---

## 5. Validation

**Edit-mode suite: `Validation/MavF16NescPilotValidation`.**
- Every production number is checked against NASA's check-shots or `MavDaveMlEvaluator`. The evaluator is an independent DAVE-ML interpreter that reads NASA's files at run time.
- NASA's files are not committed. They are read from `MAVERICK_NESC_F16_AERO_DML` or `-nescF16AeroDml`, with pinned hashes. Without them the suite reports NOT RUN as a failure.

| Section | What it checks |
|---|---|
| N0 | source hashes |
| N1 | every node of the 21 tables against the evaluator |
| N2 | the 16 NASA aero check-shots |
| N3 | a 5 000-point sweep, including points outside the tables |
| N4 | the CG transfer against an independent r × F |
| N5 | the Unity component's unit conversion and the surface signs V01 relies on |
| N6 | thrust check-shots, a sweep, PWR mapping, monotonicity and the load shape |
| N7 | mass, and an inertia tensor rebuilt independently (Ixz sign) |
| N8 | profile and environment, granted and refused |
| N9 | trim against an independent double-precision trim on the evaluator; NASA case 11 reproduced with NASA's own conventions |
| N10 | the ownership matrix, including the per-step fault |
| N11 | governor properties |
| N12 | the pilot law equals V01 bit for bit below Mach 0.55 |

**Play Mode: `Validation/MavF16NescPilotFlightValidationRunner`**, driven by `Editor/MavF16NescPilotFlightValidation` (batch `-f16npOut`).

| Scenario | What it checks |
|---|---|
| S1 / S9 | a 60-s hold, twice: mechanics every step, drift, bit-identical repeat |
| human prefab | the prefab holds the trim |
| S3 | pitch |
| S4 | roll ± |
| S5 | pedal |
| S6 | throttle idle → MIL → MAX: thrust equals the table |
| S7 | governor, both in level flight at MAX and in a dive |
| S8 | tampering in flight causes a Fault and no further loads |
| S10 | an armed F-15 pilot rig blocks entry |

Results: §7.

---

## 6. Files

| File | |
|---|---|
| `Tools/nasa_6dof/extract_nesc_f16_tables.py` | generator (stdlib, hash-pinned, refuses any other file) |
| `F16Nesc/MavF16NescTables.cs` | generated tables (do not edit) |
| `F16Nesc/MavF16NescAero.cs`, `MavF16NescAeroModel.cs` | aerodynamics (pure double-precision code, Unity component) |
| `F16Nesc/MavF16NescThrust.cs`, `MavF16NescThrustModel.cs` | thrust |
| `F16Nesc/MavF16NescMassReference.cs` | mass, inertia, geometry |
| `F16Nesc/MavF16NescTrimReference.cs` | trim plant and spawn trim |
| `F16Nesc/MavF16NescPilotIdentity.cs`, `MavF16NescPilotFlightDynamicsProfile.cs`, `MavF16NescPilotAuthority.cs` | identity, profile and environment, grant |
| `F16Nesc/MavF16NescMachGovernor.cs`, `MavF16NescPilotControlLaw.cs` | governor and pilot law |
| `F16Nesc/MavF16NescPilotRig.cs`, `MavF16NescPilotHud.cs` | rig and HUD |
| `Core/MavFlightPhysicsOwnership.cs` | owner 6 (the only shared-core edit) |
| `Editor/MavF16NescPilotPrefabBuilder.cs`, `MavF16NescPilotFlightValidation.cs`, `MavF16NescPilotValidationMenu.cs` | builders and drivers |
| `Validation/MavF16NescPilotValidation.cs`, `MavF16NescPilotFlightValidationRunner.cs` | suites |
| `Prefabs/F16Nesc/F16_NescPilotControlled_V1.prefab`, `Scenes/F16Nesc/F16Nesc_PilotFlight.unity` | the generated aircraft and scene (scene not in Build Settings) |

---

## 7. Results

Unity 6000.3.16f1. The regressions ran in a throwaway worktree at `9507d25`.

### 7.1 New suites

| Suite | Result |
|---|---|
| Edit mode `MavF16NescPilotValidation` | **56 / 0** |
| Play Mode `MavF16NescPilotFlightValidationRunner` | **39 / 0**. Two separate Unity launches produced byte-identical reports |

**Key numbers:**

| Check | Result |
|---|---|
| NASA aero check-shots | 16/16, worst error 8.2 × 10⁻¹² |
| NASA propulsion check-shots | 9/9, worst error 5.7 × 10⁻⁴ lbf |
| 5 000-point sweep vs the evaluator | worst relative difference 6.7 × 10⁻¹⁶ (2 761 of the points have an input outside its table) |
| CG transfer vs an independent r × F | 2.2 × 10⁻¹⁶ |
| Unity component (float) | 5.6 × 10⁻⁸ relative |
| Spawn trim (Maverick conventions) | α 2.65464°, elevator −3.24140°, throttle 0.13901, thrust 2 366.1 lbf. Equal to the independent trim to the 5th decimal |
| NASA case 11, independent trim with NASA's conventions (US 1976 at geopotential altitude, flat-equivalent g 32.0531 ft/s²) | α **2.63861°** vs SIM 04 2.63873°; thrust 2 360.7 vs 2 364.65 lbf |
| Production minus NASA | α +0.016°, from g 9.80665 vs 9.76979 m/s² and the atmosphere convention. Not a model difference |

**Flight test (scripted commands from the trim; dt 0.02):**

| Scenario | Result |
|---|---|
| Hands-off hold, 60 s | ΔV −0.39 m/s, Δh +7.6 m, Δθ 0.10°, bank 0.00°, nz 1.00 |
| Pitch +0.3 / −0.15 stick | peak nz 2.39 g at α 8.2°; minimum nz 0.68 g; back to 1 g within 0.09 g |
| Roll ±0.5 stick, 2 s | peak 70.8°/s, about 89° of bank; rate below 0.6°/s after release |
| Pedal +0.5 | β −3.3°; below 0.07° after release |
| Throttle idle → MIL → MAX | thrust equals the table in the same step (9 × 10⁻⁸) |
| Level flight at MAX, 90 s | peak Mach **0.590** |
| Dive at MAX | peak Mach 0.594 |
| Tamper | a second aerodynamic model added in flight causes a Fault and zero loads afterwards |
| Armed F-15 pilot rig | blocks entry; nothing armed |

Every step of every run had owner 6, the body armed, exactly one load application, and g0 in the load set equal to the effective gravity.

**Run history.** The gates below were wrong in the first run and were re-based. No production value changed.

| Gate | First run | Fix |
|---|---|---|
| N1 table nodes | required a difference of exactly 0; failed at 2.8 × 10⁻¹⁷ | a 1 × 10⁻¹⁵ rounding gate |
| N10 armed-body block | the test rigs were hidden objects, which `FindObjectsByType` does not see | visible rigs |
| N10 effective gravity | asserted in edit mode, where no physics step fills the body's environment | moved to the Play Mode `[M]` check |
| S6 thrust match | relative error vs max(1 lbf, T), which blows up where idle thrust crosses zero | relative to max(1 000 lbf, T) |

### 7.2 Regressions (all unchanged)

| Set | Result |
|---|---|
| Official Baseline v1 gate (`Tools/run_fdm_validation.ps1`; manifest with the 5 new surfaces, 87 HEAD `.cs` surfaces) | **PASS**: 1 585 / 0 over 25 counted suites, plus 3 Python checks |
| 17 frozen F-15 suites | **757 / 0** |
| F-15 pilot V1, headless / Play Mode | 49 / 0 / 31 / 0 |
| F-15 pilot V2, headless / Play Mode | 54 / 0 / 57 / 0 |
| F-15 research closeout | 39 / 0, **byte-identical** to `Docs/Reference/Data/F15/runtime_closeout/f15rt_playmode_report.txt` |
| NASA R1: brick | 83 / 0 |
| NASA R1: F-16 static aero | 37 / 1. The one failure is D-F3, the Morelli polynomial's Cn_β, kept as FAIL on purpose |

## 8. Known limits and next steps

**Limits:**
- **Untested gains.** The V01 gains have not been tuned for the NESC aircraft. At the spawn condition the q̄ schedule scales them ×1.79, and the law sees the state one 50 Hz step late. A human flight test decides whether a labelled NESC gain set is needed.
- **Rotation is integrated at first order.** The R1 measurement applies: about 1 % of rate per second of tumbling at 50 Hz for strong rotation. The candidate fix is in `R2_ROTATIONAL_INTEGRATION.md`; it would be a physics change.
- **Atmosphere convention.** The geometric-altitude atmosphere gives about 1.5 × 10⁻⁴ density difference from US 1976 at the spawn altitude. The resulting trim offset against NASA case 11 is reported, not corrected.

**Next steps:**
- NASA case 11 and 13.x trajectory comparisons, using `R2_CASE11_13_PREREQ.md`.
- Game-scene integration.
- Landing gear and ground.
- A sourced engine lag, if one is wanted.
