using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace KSPWheel
{
    public class KSPWheelTracks : KSPWheelMotor
    {

        [KSPField(guiName = "Track Length Adjust", guiActive =false, guiActiveEditor = false)
         ,UI_FloatEdit(minValue = -100f, maxValue = 100f, incrementLarge = 5f, incrementSmall = 1f, incrementSlide = 0.1f)]
        public float trackLength = 10f;

        [KSPField]
        public int trackDir = 1;

        [KSPField]
        public int smrIndex = 0;

        [KSPField(guiName = "Invert Track Surface Direction", guiActive = false, guiActiveEditor = true, isPersistant = true),
         UI_Toggle(scene = UI_Scene.Editor, controlEnabled = true, requireFullControl = false, disabledText = "Standard", enabledText = "Inverted", affectSymCounterparts = UI_Scene.None, suppressEditorShipModified = true)]
        public bool invertTrackTexture = false;

        [KSPField(guiName = "Display Fwd Rotation", guiActive = false, guiActiveEditor = true, isPersistant = false),
         UI_Toggle(enabledText = "True", disabledText = "False", suppressEditorShipModified = true, affectSymCounterparts = UI_Scene.Editor)]
        public bool editorRotation = false;

        /// <summary>
        /// If true, limited EC is split between this track and the other sharing motors on the vessel.  If false, this track draws as much as it can when it updates.
        /// </summary>
        [KSPField(guiName = "Share EC", guiActive = true, guiActiveEditor = true, isPersistant = true),
         UI_Toggle(enabledText = "Enabled", disabledText = "Disabled", suppressEditorShipModified = true, affectSymCounterparts = UI_Scene.All)]
        public bool shareEC = true;

        protected override bool sharesPower { get { return shareEC; } }

        /// <summary>
        /// Strength of the negative torque applied to the inside track while steering, as a percentage of maxMotorTorque.  Independent of the torque curve.
        /// </summary>
        [KSPField(guiName = "Steering Brake", guiActive = true, guiActiveEditor = true, isPersistant = true, guiUnits = "%"),
         UI_FloatRange(minValue = 0f, maxValue = 200f, stepIncrement = 5f, suppressEditorShipModified = true, affectSymCounterparts = UI_Scene.All)]
        public float steerBrake = 100f;

        /// <summary>
        /// Track speed, in m/s, above which the steering brake is reduced (inversely proportional to speed).  Zero or lower disables the reduction.
        /// </summary>
        [KSPField(guiName = "Steer Brake Fade Speed", guiActive = true, guiActiveEditor = true, isPersistant = true, guiUnits = "m/s"),
         UI_FloatRange(minValue = 0f, maxValue = 40f, stepIncrement = 1f, suppressEditorShipModified = true, affectSymCounterparts = UI_Scene.All)]
        public float steerBrakeFadeSpeed = 10f;

        /// <summary>
        /// Portion (0-1) of the power absorbed by the steering brake that is passed to the outside tracks.  Zero disables the transfer.
        /// </summary>
        [KSPField]
        public float steerRegen = 0.8f;

        /// <summary>
        /// Percentage of the normal brakes to release while steering at low speed, so that the vessel can rotate with the brakes on.
        /// </summary>
        [KSPField(guiName = "Steer Releases Brakes", guiActive = true, guiActiveEditor = true, isPersistant = true, guiUnits = "%"),
         UI_FloatRange(minValue = 0f, maxValue = 100f, stepIncrement = 5f, suppressEditorShipModified = true, affectSymCounterparts = UI_Scene.All)]
        public float steerBrakeRelease = 100f;

        //the brakes are released fully below the first speed, and not at all above the second (vessel speed, m/s)
        private const float brakeReleaseFullSpeed = 2f;
        private const float brakeReleaseEndSpeed = 5f;

        /// <summary>
        /// Portion (0-1) of the normal brakes that should currently be released due to steering.  Used by KSPWheelBrakes.
        /// </summary>
        public float brakeRelease
        {
            get
            {
                if (steeringInput == 0) { return 0f; }
                float speedFactor = Mathf.InverseLerp(brakeReleaseEndSpeed, brakeReleaseFullSpeed, (float)vessel.srfSpeed);
                float steerFactor = Mathf.Clamp01(Mathf.Abs(steeringInput) * 2f);//full release from half steering input
                return Mathf.Clamp01(steerBrakeRelease * 0.01f) * steerFactor * speedFactor;
            }
        }

        private float factorSum;
        private float[] shares;
        private SkinnedMeshRenderer smr;
        private Vector2 offset = Vector2.zero;
        private Material mat;
        private float trackVelocity = 0f;//velocity of the track surface, in m/s

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            Fields[nameof(invertTrackTexture)].uiControlEditor.onFieldChanged = invertTrackTextureClicked;
            Fields[nameof(trackLength)].guiActiveEditor = KSPWheelSettings.debugMode;
        }

        internal override void onUIControlsUpdated(bool show)
        {
            base.onUIControlsUpdated(show);
            Fields[nameof(shareEC)].guiActive = Fields[nameof(shareEC)].guiActiveEditor = show;
            Fields[nameof(steerBrake)].guiActive = Fields[nameof(steerBrake)].guiActiveEditor = show && tankSteering;
            Fields[nameof(steerBrakeRelease)].guiActive = Fields[nameof(steerBrakeRelease)].guiActiveEditor = show && tankSteering;
            Fields[nameof(steerBrakeFadeSpeed)].guiActive = Fields[nameof(steerBrakeFadeSpeed)].guiActiveEditor = show && tankSteering;
        }

        internal override void postWheelCreated()
        {
            base.postWheelCreated();
            updateTrackTextureScale();
            if (HighLogic.LoadedSceneIsEditor) { return; }
            updateScaleValues();
        }

        internal override void preWheelFrameUpdate()
        {
            base.preWheelFrameUpdate();
            if (mat != null && controller.wheelState==KSPWheelState.DEPLOYED)
            {
                offset.x += (-trackVelocity * Time.deltaTime * trackDir) / (trackLength * part.rescaleFactor * controller.scale) * (invertTrackTexture ? -1 : 1);
                mat.SetTextureOffset("_MainTex", offset);
                mat.SetTextureOffset("_BumpMap", offset);
            }
        }

        public void Update()
        {
            if (HighLogic.LoadedSceneIsEditor)
            {
                if (editorRotation && mat != null && controller.wheelState == KSPWheelState.DEPLOYED)
                {
                    float trackVelocity = invertMotor? -1 : 1;
                    offset.x += (-trackVelocity * Time.deltaTime * trackDir) / (trackLength * part.rescaleFactor * controller.scale) * (invertTrackTexture ? -1 : 1);
                    mat.SetTextureOffset("_MainTex", offset);
                    mat.SetTextureOffset("_BumpMap", offset);
                }
            }
        }

        protected void updateScaleValues()
        {
            if (this.wheel == null) { return; }//wheel not initialized

            KSPWheelCollider wheel;
            int len = controller.wheelData.Length;
            factorSum = 0;
            float[] factors = new float[len];
            shares = new float[len];
            for (int i = 0; i < len; i++)
            {
                wheel = controller.wheelData[i].wheel;
                factors[i] = wheel.momentOfInertia / wheel.radius;
                factorSum += factors[i];
            }
            for (int i = 0; i < len; i++)
            {
                shares[i] = factors[i] / factorSum;
            }
        }

        /// <summary>
        /// Tracks are slowed by negative motor torque while steering, rather than by the brakes; see updateSteeringTorque().
        /// The wheels are light enough that a strong brake can stop them within a single physics tick, which locks and releases the track repeatedly.
        /// </summary>
        protected override float getSteeringBrakeTorque(float rI)
        {
            return 0f;
        }

        /// <summary>
        /// At very low speed steering outranks the throttle, so that the motor of the inside track can drive in reverse even at full throttle.
        /// </summary>
        protected override float getSteeringDrive(float fI, float rI)
        {
            if (fI * rI >= 0) { return fI + rI; }//no throttle, or throttle and steering are in the same direction
            float opposingSpeed = -wheel.linearVelocity * Mathf.Sign(rI);//speed of the track against the steering input; negative if already moving in the direction of the input
            return fI + rI * (2f - Mathf.Clamp01(opposingSpeed));
        }

        /// <summary>
        /// Returns the (positive) torque used to slow this track when it is moving against the steering input
        /// </summary>
        private float getSteeringRetardTorque()
        {
            float speed = Mathf.Abs(wheel.linearVelocity);
            float fade = Mathf.Clamp01(speed);//fades out over the last 1m/s, so that it cannot drive the track backwards; that is left to the motor
            if (steerBrakeFadeSpeed > 0 && speed > steerBrakeFadeSpeed) { fade *= steerBrakeFadeSpeed / speed; }
            float torque = steerBrake * 0.01f * scaledMaxTorque * Mathf.Abs(steeringInput) * fade;

            //limit to what the track can hold without sliding
            float load = 0f;
            int len = controller.wheelData.Length;
            for (int i = 0; i < len; i++) { load += controller.wheelData[i].wheel.springForce; }
            float grip = Mathf.Min(1f, controller.tailSlipVal * wheel.forwardFrictionCoefficient * wheel.surfaceFrictionCoefficient);
            return Mathf.Min(torque, load * grip * wheel.radius);
        }

        /// <summary>
        /// Returns the torque to add to this track due to steering.
        /// Inside tracks are slowed by negative torque, and the power absorbed is passed to the outside tracks.
        /// </summary>
        private float updateSteeringTorque(float time, float deltaTime)
        {
            if (steeringInput == 0) { return 0f; }
            float direction = Mathf.Sign(steeringInput);
            float speed = wheel.angularVelocity * direction;//radians per second, positive if moving in the direction of the steering input
            if (speed < 0)//inside track
            {
                float torque = getSteeringRetardTorque();
                if (steerRegen > 0) { KSPWheelSteeringTransfer.addPower(vessel, torque * -speed * steerRegen, time, deltaTime); }
                return torque * direction;
            }
            if (steerRegen <= 0 || Mathf.Abs(wheel.rpm * gearRatio) >= scaledMaxRPM) { return 0f; }//transfer disabled, or already at max rpm
            float power = KSPWheelSteeringTransfer.takePower(vessel, scaledMaxTorque, time, deltaTime);
            return Mathf.Min(power / Mathf.Max(speed, 1f), scaledMaxTorque) * direction;
        }

        /// <summary>
        /// This method sets each wheel torque to that which would be needed
        /// exert the same linear velocity change on each wheel in the group.
        /// The moment of inertia and radius of each wheel determines a wheels share
        /// of the torque.
        /// </summary>
        protected override void updateMotor()
        {
            base.updateMotor();
            torqueOutput = torqueOut = torqueOutput + updateSteeringTorque(Time.fixedTime, Time.fixedDeltaTime);
            if (shares == null) { updateScaleValues(); }
            float totalSystemTorque = 0f;
            float totalBrakeTorque = this.wheel.brakeTorque;
            float totalMotorTorque = torqueOutput;
            KSPWheelCollider wheel;
            int len = controller.wheelData.Length;
            for (int i = 0; i < len; i++)
            {
                wheel = controller.wheelData[i].wheel;
                totalSystemTorque += wheel.angularVelocity * wheel.momentOfInertia;
            }
            for (int i = 0; i < len; i++)
            {
                wheel = controller.wheelData[i].wheel;
                wheel.motorTorque = shares[i] * totalMotorTorque;
                wheel.brakeTorque = shares[i] * totalBrakeTorque;
                wheel.angularVelocity = shares[i] * totalSystemTorque / wheel.momentOfInertia;
            }
            trackVelocity = this.wheel.linearVelocity;
        }

        private void invertTrackTextureClicked(BaseField a, System.Object b)
        {
            updateTrackTextureScale();
        }

        private void updateTrackTextureScale()
        {
            SkinnedMeshRenderer[] smrs = part.GetComponentsInChildren<SkinnedMeshRenderer>();
            if (smrs != null && smrs.Length > 0)
            {
                smr = part.GetComponentsInChildren<SkinnedMeshRenderer>()[smrIndex];
                if (smr != null)
                {
                    mat = smr.material;
                    if (mat != null)
                    {
                        Vector2 scaling = mat.mainTextureScale;
                        scaling.x = trackDir * (invertTrackTexture ? -1 : 1);
                        mat.SetTextureScale("_MainTex", scaling);
                        //special feature of TU shaders to flip the X coordinate of the normal map, fixes lighting issues with negative UV scaling
                        mat.SetFloat("_NormalFlipX", scaling.x);
                    }
                }
            }
        }

    }
}
