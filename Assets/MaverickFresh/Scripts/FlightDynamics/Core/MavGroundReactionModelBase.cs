using UnityEngine;

namespace MaverickFresh.FlightDynamics
{
    /// <summary>
    /// A ground-reaction model (landing gear). Optional: <see cref="MavSixDoFBody"/> evaluates it, when one is assigned,
    /// after aerodynamics and propulsion, and adds the result to the same load set, so the gear leaves through the one
    /// existing load application like every other source. A model only RETURNS loads; it never touches the Rigidbody.
    /// </summary>
    public abstract class MavGroundReactionModelBase : MonoBehaviour
    {
        public abstract string GroundReactionModelName { get; }

        /// <summary>The ground loads for this step, from the body's published state and the current physics pose.</summary>
        public abstract MavGroundReactionLoads Evaluate(MavFlightState state, float deltaTime);
    }
}
