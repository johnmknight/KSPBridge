using UnityEngine;

namespace KSPBridge.Telemetry.Producers
{
    /// <summary>
    /// Publishes <c>{prefix}/flight</c> at 5 Hz - the basic cockpit gauges that the telemetry audit
    /// flagged as missing from the other producers: mission clocks (MET + UT), ground position
    /// (latitude / longitude / above-ground altitude), and vertical/horizontal speed. ASL altitude and
    /// surface speed are included too so a panel can read the whole "where + how fast" set from one topic.
    /// 5 Hz (divisor 2) is plenty for clocks and ground track without flooding.
    /// </summary>
    public class FlightProducer : ITelemetryProducer
    {
        public string TopicSuffix => "flight";
        public int RateDivisor => 2; // 5 Hz

        public object Build(Vessel vessel)
        {
            if (vessel == null) return null;
            return new FlightTelemetry
            {
                id = vessel.id.ToString(),
                persistentId = vessel.persistentId,

                met = vessel.missionTime,
                ut = Planetarium.GetUniversalTime(),

                latitude = vessel.latitude,
                longitude = vessel.longitude,
                altitudeAsl = vessel.altitude,
                altitudeAgl = vessel.radarAltitude,   // above terrain

                verticalSpeed = vessel.verticalSpeed,
                horizontalSpeed = vessel.horizontalSrfSpeed,
                surfaceSpeed = vessel.srfSpeed,
            };
        }
    }
}
