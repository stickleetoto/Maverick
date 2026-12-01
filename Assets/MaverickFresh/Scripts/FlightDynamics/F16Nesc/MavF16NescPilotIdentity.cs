namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>
    /// Identity of the NESC-configuration pilot-controlled F-16 and what it does and does not claim.
    /// </summary>
    public static class MavF16NescPilotIdentity
    {
        /// <summary>The one configuration id. Equal to the Core owner's constant (validated).</summary>
        public const string ConfigurationId = MavFlightPhysicsOwnership.F16NescPilotControlledConfigurationId;

        public const string DisplayName = "F-16 (NASA NESC S-119 model) - pilot-controlled V1";

        public const string UnderlyingPhysics =
            "NASA NESC F-16 S-119 aerodynamic and steady-thrust tables (F16_aero.dml / F16_prop.dml, hash-pinned), "
            + "NESC mass and inertia (637.1595 slug, CG 25 % MAC), standard atmosphere, standard gravity";

        public const string PilotControlLayer =
            "Maverick F-16 control law v0.1 (load-factor / roll-rate / sideslip augmentation) behind a Maverick Mach "
            + "governor; MAVERICK_TUNED_NON_AUTHORITATIVE";

        public const string Claimed =
            "the NESC check-case F-16 aerodynamics and thrust as NASA publishes them, evaluated exactly (validated against "
            + "NASA's check-shots and an independent DAVE-ML interpreter)";

        public const string NotClaimed =
            "NOT the F-16 FLCS, NOT a real-aircraft flight test match, NOT valid above Mach 0.6 (the public model has no "
            + "Mach effects), NO engine lag (the NESC model has none), NO actuator dynamics (none in the NESC model), "
            + "NO landing gear or ground model";

        /// <summary>The validity limit the Maverick Mach governor protects.</summary>
        public const float ModelMachLimit = 0.6f;
    }
}
