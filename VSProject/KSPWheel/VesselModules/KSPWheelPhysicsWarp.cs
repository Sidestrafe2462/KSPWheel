using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KSPWheel
{
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    [DefaultExecutionOrder(20000)]
    public class KSPWheelPhysicsWarp : MonoBehaviour
    {
        private const float GroundStep = 0.02f;
        private const float ContactGrace = 0.25f;
        private const string PatchId = "awcsorensen.kspwheel.physics-warp";
        private static Vessel groundedVessel;
        private static float lastContact;
        private static float stockStepPerScale;
        private Harmony harmony;
        private MethodInfo rateUpdate;

        internal static void GroundContact(Vessel vessel)
        {
            if (vessel != FlightGlobals.ActiveVessel) { return; }
            groundedVessel = vessel;
            lastContact = Time.fixedTime;
        }

        private void OnEnable()
        {
            // KSP writes fixedDeltaTime inside FixedUpdate during warp ramps.
            // Correct it immediately so wheel scripts and Unity use the same step.
            try
            {
                rateUpdate = AccessTools.Method(typeof(TimeWarp), "updateRate", new[] { typeof(float), typeof(bool) });
                harmony = new Harmony(PatchId);
                var postfix = new HarmonyMethod(typeof(KSPWheelPhysicsWarp), nameof(UpdateStep));
                postfix.priority = Priority.Last;
                harmony.Patch(rateUpdate, postfix: postfix);
            }
            catch (Exception error)
            {
                Debug.LogError("[KSPWheel] Cannot synchronize physics warp: " + error);
                enabled = false;
            }
        }

        private void LateUpdate()
        {
            // Contact can change while the warp rate is steady.
            UpdateStep();
        }

        private static void UpdateStep()
        {
            if (Time.timeScale <= 0f)
            {
                if (stockStepPerScale > 0f) { Time.fixedDeltaTime = GroundStep; }
                return;
            }

            // Bridge brief contact loss without keeping the limit for the rest of a flight.
            if (groundedVessel == null || groundedVessel != FlightGlobals.ActiveVessel ||
                groundedVessel.packed || !groundedVessel.loaded || Time.fixedTime - lastContact > ContactGrace ||
                TimeWarp.fetch == null || TimeWarp.WarpMode != TimeWarp.Modes.LOW || Time.timeScale <= 1f)
            {
                RestoreStep();
                return;
            }

            if (Time.fixedDeltaTime > GroundStep)
            {
                stockStepPerScale = Time.fixedDeltaTime / Time.timeScale;
                Time.fixedDeltaTime = GroundStep;
            }
        }

        private static void RestoreStep()
        {
            if (stockStepPerScale > 0f && Time.fixedDeltaTime == GroundStep)
            {
                bool physicsWarp = TimeWarp.fetch != null && TimeWarp.WarpMode == TimeWarp.Modes.LOW;
                Time.fixedDeltaTime = physicsWarp && Time.timeScale > 1f ? stockStepPerScale * Time.timeScale : GroundStep;
            }
            stockStepPerScale = 0f;
        }

        private void OnDisable()
        {
            if (harmony != null && rateUpdate != null) { harmony.Unpatch(rateUpdate, HarmonyPatchType.Postfix, PatchId); }
            groundedVessel = null;
            RestoreStep();
        }
    }
}
