using System;

namespace KSPBridge.Telemetry
{
    /// <summary>
    /// Payload for the <c>{prefix}/flight</c> topic - the basic cockpit gauges the telemetry audit
    /// found missing: mission clocks (MET/UT), ground position (lat/lon + above-ground altitude), and
    /// vertical/horizontal speed. [Serializable] with public fields so JsonUtility serialises it.
    /// Units: seconds, degrees, metres, m/s.
    /// </summary>
    [Serializable]
    public class FlightTelemetry
    {
        public string id;            // vessel guid
        public uint persistentId;

        public double met;           // mission elapsed time (s) - vessel.missionTime
        public double ut;            // universal time (s) - Planetarium.GetUniversalTime()

        public double latitude;      // deg
        public double longitude;     // deg
        public double altitudeAsl;   // m above sea level
        public double altitudeAgl;   // m above terrain (radar altitude)

        public double verticalSpeed;   // m/s
        public double horizontalSpeed; // m/s (surface-relative horizontal)
        public double surfaceSpeed;    // m/s (surface-relative)
    }
}
