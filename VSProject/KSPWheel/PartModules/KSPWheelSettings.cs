using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace KSPWheel
{
    /// <summary>
    /// Global settings for the mod, read from GameData/KSPWheel/settings.cfg.<para/>
    /// The file is re-read from disk on every editor and flight scene load (see KSPWheelLauncher), so edits do not require a game restart.<para/>
    /// Any value that is missing or cannot be parsed uses the default given in load().<para/>
    /// If the file does not exist, it is created from the copy of settings.cfg that is embedded in the DLL when it is built.
    /// The defaults given in load() should be kept the same as the values in that file.
    /// </summary>
    public static class KSPWheelSettings
    {
        private const string FILE_PATH = "GameData/KSPWheel/settings.cfg";
        private const string NODE_NAME = "KSPWHEELSETTINGS";
        private const string RESOURCE_NAME = "KSPWheel.settings.cfg";

        //basic options
        public static bool manualGearing;
        public static bool wheelDustEffects;
        public static float wheelDustPower;
        public static KSPWheelWearType wearType;
        public static bool debugMode;
        public static bool enableFrictionControl;
        public static float globalFrictionAdjustment;
        public static float powerConversion;

        //damage options
        public static float stressDamageMultiplier;
        public static float speedDamageMultiplier;
        public static float slipDamageMultiplier;
        public static float motorDamageMultiplier;
        public static float motorHeatMultiplier;

        //scaling options
        public static float partMassScalingPower;
        public static float partCostScalingPower;
        public static float wheelMassScalingPower;
        public static float wheelMaxSpeedScalingPower;
        public static float wheelMaxLoadScalingPower;
        public static float rollingResistanceScalingPower;
        public static float motorTorqueScalingPower;
        public static float motorPowerScalingPower;
        public static float motorMaxRPMScalingPower;

        //guarantees that settings are populated before first use, regardless of scene
        static KSPWheelSettings()
        {
            load();
        }

        public static void load()
        {
            string path = KSPUtil.ApplicationRootPath + FILE_PATH;
            if (!File.Exists(path)) { writeDefaultFile(path); }
            ConfigNode file = ConfigNode.Load(path);
            ConfigNode node = file == null ? null : file.GetNode(NODE_NAME);
            if (node == null)
            {
                MonoBehaviour.print("KSPWheel: No " + NODE_NAME + " node found in " + FILE_PATH + ", using default settings.");
                node = new ConfigNode(NODE_NAME);
            }

            manualGearing = getBool(node, "manualGearing", true);
            wheelDustEffects = getBool(node, "wheelDustEffects", true);
            wheelDustPower = getFloat(node, "wheelDustPower", 0.5f);
            wearType = getWearType(node, "wearType", KSPWheelWearType.SIMPLE);
            debugMode = getBool(node, "debugMode", false);
            enableFrictionControl = getBool(node, "enableFrictionControl", true);
            globalFrictionAdjustment = getFloat(node, "globalFrictionAdjustment", 1f);
            powerConversion = getFloat(node, "powerConversion", 70f);

            stressDamageMultiplier = getFloat(node, "stressDamageMultiplier", 0.8f);
            speedDamageMultiplier = getFloat(node, "speedDamageMultiplier", 0f);
            slipDamageMultiplier = getFloat(node, "slipDamageMultiplier", 1f);
            motorDamageMultiplier = getFloat(node, "motorDamageMultiplier", 0f);
            motorHeatMultiplier = getFloat(node, "motorHeatMultiplier", 1f);

            partMassScalingPower = getFloat(node, "partMassScalingPower", 3f);
            partCostScalingPower = getFloat(node, "partCostScalingPower", 1f);
            wheelMassScalingPower = getFloat(node, "wheelMassScalingPower", 2.8f);
            wheelMaxSpeedScalingPower = getFloat(node, "wheelMaxSpeedScalingPower", 0.8f);
            wheelMaxLoadScalingPower = getFloat(node, "wheelMaxLoadScalingPower", 3f);
            rollingResistanceScalingPower = getFloat(node, "rollingResistanceScalingPower", 1f);
            motorTorqueScalingPower = getFloat(node, "motorTorqueScalingPower", 3.2f);
            motorPowerScalingPower = getFloat(node, "motorPowerScalingPower", 3.2f);
            motorMaxRPMScalingPower = getFloat(node, "motorMaxRPMScalingPower", 0f);
        }

        /// <summary>
        /// Create settings.cfg with the default values.  Only called if the file does not exist; never overwrites.
        /// </summary>
        private static void writeDefaultFile(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (Stream source = typeof(KSPWheelSettings).Assembly.GetManifestResourceStream(RESOURCE_NAME))
                using (FileStream target = new FileStream(path, FileMode.CreateNew))
                {
                    source.CopyTo(target);
                }
                MonoBehaviour.print("KSPWheel: Created default settings file " + FILE_PATH);
            }
            catch (Exception e)//e.g. read-only install folder; not critical, as default settings will be used
            {
                MonoBehaviour.print("KSPWheel: Could not create " + FILE_PATH + ": " + e.Message);
            }
        }

        private static bool getBool(ConfigNode node, string name, bool defaultValue)
        {
            string value = node.GetValue(name);
            if (value == null) { return defaultValue; }
            bool result;
            if (bool.TryParse(value, out result)) { return result; }
            logInvalid(name, value, defaultValue);
            return defaultValue;
        }

        private static float getFloat(ConfigNode node, string name, float defaultValue)
        {
            string value = node.GetValue(name);
            if (value == null) { return defaultValue; }
            float result;
            if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result)) { return result; }
            logInvalid(name, value, defaultValue);
            return defaultValue;
        }

        private static KSPWheelWearType getWearType(ConfigNode node, string name, KSPWheelWearType defaultValue)
        {
            string value = node.GetValue(name);
            if (value == null) { return defaultValue; }
            KSPWheelWearType result;
            //IsDefined check is needed as TryParse accepts any integer
            if (Enum.TryParse(value, true, out result) && Enum.IsDefined(typeof(KSPWheelWearType), result)) { return result; }
            logInvalid(name, value, defaultValue);
            return defaultValue;
        }

        private static void logInvalid(string name, string value, object defaultValue)
        {
            MonoBehaviour.print("KSPWheel: Invalid value '" + value + "' for " + name + " in " + FILE_PATH + ", using default: " + defaultValue);
        }
    }

    /// <summary>
    /// Loads the settings once during game startup, so that settings.cfg is created right away on a new install.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class KSPWheelSettingsLoader : MonoBehaviour
    {
        public void Awake()
        {
            KSPWheelSettings.load();
        }
    }

    public enum KSPWheelWearType
    {
        NONE,
        SIMPLE,
        ADVANCED
    }
}
