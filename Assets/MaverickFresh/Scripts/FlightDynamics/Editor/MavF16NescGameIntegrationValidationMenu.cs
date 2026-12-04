using UnityEditor;
using UnityEngine;
using MaverickFresh.FlightDynamics.Validation;

namespace MaverickFresh.FlightDynamics.EditorTools
{
    /// <summary>
    /// Menu entry for the NESC F-16 game-integration edit-mode suite (<see cref="MavF16NescGameIntegrationValidation"/>).
    /// Headless: the shared batch adapter, -fdmType MaverickFresh.FlightDynamics.Validation.MavF16NescGameIntegrationValidation -fdmMethod RunAll.
    /// </summary>
    public static class MavF16NescGameIntegrationValidationMenu
    {
        [MenuItem("Maverick/F-16 NESC/Run Game Integration Edit-Mode Validation")]
        public static void Run()
        {
            int passed, failed;
            string text = MavF16NescGameIntegrationValidation.RunAll(out passed, out failed);
            if (failed == 0)
                Debug.Log(text);
            else
                Debug.LogError(text);
        }
    }
}
