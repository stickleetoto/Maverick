using UnityEditor;
using UnityEngine;
using MaverickFresh.FlightDynamics.Validation;

namespace MaverickFresh.FlightDynamics.EditorTools
{
    /// <summary>
    /// Menu entry for the NESC F-16 pilot aircraft's edit-mode suite (<see cref="MavF16NescPilotValidation"/>).
    /// NASA's DML files are read from MAVERICK_NESC_F16_AERO_DML (the path of F16_aero.dml; prop and inertia next to it).
    /// Headless: the shared batch adapter, -fdmType MaverickFresh.FlightDynamics.Validation.MavF16NescPilotValidation
    /// -fdmMethod RunAll -nescF16AeroDml &lt;path&gt;.
    /// </summary>
    public static class MavF16NescPilotValidationMenu
    {
        [MenuItem("Maverick/F-16 NESC/Run Edit-Mode Validation")]
        public static void Run()
        {
            int passed, failed;
            string text = MavF16NescPilotValidation.RunAll(out passed, out failed);
            if (failed == 0)
                Debug.Log(text);
            else
                Debug.LogError(text);
        }
    }
}
