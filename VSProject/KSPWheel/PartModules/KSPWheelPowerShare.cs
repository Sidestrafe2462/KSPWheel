using System.Collections.Generic;

namespace KSPWheel
{
    /// <summary>
    /// Splits limited ElectricCharge between all of the motors on a vessel, so that each one receives the same percentage of its demand.<para/>
    /// Without this, each motor takes as much as it can in turn, and the last motors to update get whatever is left.<para/>
    /// Motors update one at a time, so the demand of motors that have not updated yet is taken from the previous physics tick.
    /// </summary>
    public static class KSPWheelPowerShare
    {
        private class VesselDemand
        {
            public float time = -1f;
            //demand from the previous tick, for motors that have not yet been updated during this tick
            public Dictionary<KSPWheelMotor, double> waiting = new Dictionary<KSPWheelMotor, double>();
            //demand from this tick, for motors that have already been updated
            public Dictionary<KSPWheelMotor, double> served = new Dictionary<KSPWheelMotor, double>();
        }

        private static Dictionary<Vessel, VesselDemand> vessels = new Dictionary<Vessel, VesselDemand>();

        /// <summary>
        /// Clear all tracked vessels.  Should be called on scene change.
        /// </summary>
        public static void reset()
        {
            vessels.Clear();
        }

        /// <summary>
        /// Returns the portion (0-1) of its demand that the motor should draw this tick.  Should be called once per motor per physics tick, prior to drawing power.
        /// </summary>
        /// <param name="demand">EC wanted by this motor for this tick</param>
        /// <param name="available">EC currently available to this motor</param>
        /// <param name="time">current physics time</param>
        /// <param name="deltaTime">length of the physics tick</param>
        public static double getShare(Vessel vessel, KSPWheelMotor motor, double demand, double available, float time, float deltaTime)
        {
            VesselDemand data;
            if (!vessels.TryGetValue(vessel, out data))
            {
                data = new VesselDemand();
                vessels.Add(vessel, data);
            }
            if (data.time != time)//first motor to update during this tick
            {
                Dictionary<KSPWheelMotor, double> previous = data.served;
                data.served = data.waiting;
                data.served.Clear();
                data.waiting = previous;
                if (time - data.time > deltaTime * 1.5f) { data.waiting.Clear(); }//motors were idle, old demand is no longer valid
                data.time = time;
            }
            data.waiting.Remove(motor);
            data.served[motor] = demand;

            double total = demand;
            foreach (double other in data.waiting.Values) { total += other; }
            return total <= available ? 1d : available <= 0 ? 0d : available / total;
        }
    }
}
