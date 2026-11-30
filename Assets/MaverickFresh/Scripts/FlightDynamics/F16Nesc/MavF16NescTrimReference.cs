using UnityEngine;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// Trim entry point for the NESC-configuration F-16: a <see cref="MavTrimPlant"/> built only from the
    /// frozen NESC data, solved by the aircraft-independent <see cref="MavSteadyFlightTrimSolver"/>.
    ///
    ///   aerodynamics : <see cref="MavF16NescAero"/> at zero body rates, moments about the 25 % MAC CG
    ///   thrust       : <see cref="MavF16NescThrust"/> (steady, PWR = 100*throttle), authoritative
    ///   mass, geometry, surface limits : <see cref="MavF16NescMassReference"/> / the NESC mixer limits
    ///
    /// The solver uses its own constants (standard gravity 9.80665 m/s^2, the shared standard atmosphere
    /// at the condition altitude) - the same ones the live NESC pilot aircraft flies with
    /// (<see cref="MavF16NescPilotFlightDynamicsProfile"/>), so the trim is the live aircraft's trim.
    /// NASA's own case 11 flies a rotating WGS-84 Earth with J2 gravity and the US 1976 atmosphere at
    /// geopotential altitude; the differences are reported by validation, never folded in here.
    ///
    /// Pure: no component is read or written.
    /// </summary>
    public static class MavF16NescTrimReference
    {
        public const string PlantId = "f16-nesc-s119-cg25-v1";

        /// <summary>NESC case 11 altitude, 10 013 ft, in metres.</summary>
        public const float Case11AltitudeM = 10013f * 0.3048f;

        /// <summary>NESC case 11 true airspeed: north and east 400.010306117 ft/s each (SIM 04 t=0), in m/s.</summary>
        public const float Case11TrueAirspeedMps = (float)(400.010306117 * 1.4142135623730951 * 0.3048);

        /// <summary>Surface limits of the NESC check-case mixer (F16_control.dml): elevator +/-25, aileron +/-21.5, rudder +/-30 deg.</summary>
        public static MavControlSurfaceLimits NescSurfaceLimits()
        {
            return new MavControlSurfaceLimits
            {
                elevatorMinDeg = -25f,
                elevatorMaxDeg = 25f,
                aileronMinDeg = -21.5f,
                aileronMaxDeg = 21.5f,
                rudderMinDeg = -30f,
                rudderMaxDeg = 30f,
                leadingEdgeFlapMinDeg = 0f,
                leadingEdgeFlapMaxDeg = 0f
            };
        }

        public static MavTrimPlant CreatePlant()
        {
            MavTrimPlant plant = new MavTrimPlant();
            plant.plantId = PlantId;
            plant.referenceGeometry = MavF16NescMassReference.CreateReferenceGeometry();
            plant.massKg = (float)MavF16NescMassReference.MassKg;
            plant.controlSurfaceLimits = NescSurfaceLimits();
            plant.alphaMinDeg = (float)MavF16NescTables.Alpha1Deg[0];
            plant.alphaMaxDeg = (float)MavF16NescTables.Alpha1Deg[MavF16NescTables.Alpha1Deg.Length - 1];

            plant.aeroFunction = delegate (float alphaRad, float betaRad, MavControlInput surfaces)
            {
                MavF16NescCoefficients mrc, cg;
                MavF16NescEdgeHolds holds;
                // Airspeed does not enter at zero body rates (it only normalises the rate terms).
                MavF16NescAero.Evaluate(
                    500.0, alphaRad * (180.0 / System.Math.PI), betaRad * (180.0 / System.Math.PI),
                    0.0, 0.0, 0.0,
                    surfaces.elevatorDeg, surfaces.aileronDeg, surfaces.rudderDeg,
                    MavF16NescMassReference.CgFractionOfMac,
                    out mrc, out cg, out holds);
                return MavF16NescAeroModel.ToFloat(cg);
            };

            plant.steadyPropulsionFunction = delegate (MavFlightState state, MavAtmosphereSample atmosphere, float throttle01)
            {
                return MavF16NescThrustModel.ComputeLoads(state.worldPositionM.y, state.mach, throttle01, null);
            };

            plant.propulsionDataAuthoritative = true;
            return plant;
        }

        /// <summary>Powered straight-and-level trim.</summary>
        public static MavTrimResult SolveStraightAndLevel(float altitudeM, float trueAirspeedMps)
        {
            return MavSteadyFlightTrimSolver.Solve(CreatePlant(), MavTrimCondition.StraightAndLevel(altitudeM, trueAirspeedMps));
        }

        /// <summary>The spawn trim: straight and level at the NESC case 11 condition (about Mach 0.51).</summary>
        public static MavTrimResult SolveSpawnTrim()
        {
            return SolveStraightAndLevel(Case11AltitudeM, Case11TrueAirspeedMps);
        }

        /// <summary>
        /// Whether a trim result may start the live aircraft: converged, throttle determined from authoritative
        /// thrust and inside 0..1.
        /// </summary>
        public static bool IsUsableForSpawn(MavTrimResult trim, out string reason)
        {
            if (trim.status != MavTrimStatus.Converged || !trim.converged)
            {
                reason = "trim did not converge cleanly (" + trim.status + ")";
                return false;
            }

            if (!trim.throttleDetermined || !trim.propulsionDataAuthoritative)
            {
                reason = "trim throttle was not determined from authoritative thrust";
                return false;
            }

            if (!(trim.throttle01 >= 0f && trim.throttle01 <= 1f) || float.IsNaN(trim.alphaDeg) || float.IsNaN(trim.elevatorDeg))
            {
                reason = "trim values are out of range or not finite";
                return false;
            }

            reason = "OK";
            return true;
        }
    }
}
