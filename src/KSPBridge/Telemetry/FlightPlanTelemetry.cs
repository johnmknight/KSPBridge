using System;
using System.Collections.Generic;

namespace KSPBridge.Telemetry
{
    /// <summary>
    /// Payload shape for the <c>{prefix}/flight_plan</c> topic.
    ///
    /// The full patched-conic chain the map view draws: the current
    /// orbit, every SOI patch after it, and every maneuver node with
    /// the post-burn patches it produces. Enough for a consumer to
    /// redraw the planned trajectory itself from Keplerian elements.
    ///
    /// Units follow the global convention: metres, seconds, radians.
    /// KSP stores inclination / LAN / argumentOfPeriapsis in degrees;
    /// the producer converts them. Non-finite values are emitted as 0.
    /// </summary>
    [Serializable]
    public class FlightPlanTelemetry
    {
        public string id;
        public uint persistentId;

        /// <summary>Universal time the plan was sampled at, seconds.</summary>
        public double ut;

        /// <summary>Patches in time order. patches[0] is the vessel's current orbit.</summary>
        public List<FlightPlanPatch> patches = new List<FlightPlanPatch>();

        /// <summary>Maneuver nodes in time order.</summary>
        public List<FlightPlanNode> nodes = new List<FlightPlanNode>();
    }

    /// <summary>One conic patch of the flight plan.</summary>
    [Serializable]
    public class FlightPlanPatch
    {
        /// <summary>Reference body name, e.g. "Kerbin", "Mun".</summary>
        public string body;
        /// <summary>UT at which this patch begins, seconds.</summary>
        public double startUT;
        /// <summary>UT at which this patch ends, seconds.</summary>
        public double endUT;
        /// <summary>Semi-major axis, metres. Negative for hyperbolic.</summary>
        public double sma;
        /// <summary>Eccentricity.</summary>
        public double ecc;
        /// <summary>Inclination, radians.</summary>
        public double inc;
        /// <summary>Longitude of ascending node, radians.</summary>
        public double lan;
        /// <summary>Argument of periapsis, radians.</summary>
        public double argPe;
        /// <summary>Epoch of <see cref="meanAnomalyAtEpoch"/>, UT seconds.</summary>
        public double epoch;
        /// <summary>Mean anomaly at <see cref="epoch"/>, radians.</summary>
        public double meanAnomalyAtEpoch;
        /// <summary>How the patch starts: INITIAL / ENCOUNTER / ESCAPE / MANEUVER.</summary>
        public string startTransition;
        /// <summary>How the patch ends: FINAL / ENCOUNTER / ESCAPE / MANEUVER / IMPACT.</summary>
        public string endTransition;
    }

    /// <summary>One maneuver node of the flight plan.</summary>
    [Serializable]
    public class FlightPlanNode
    {
        /// <summary>UT of the burn, seconds.</summary>
        public double ut;
        /// <summary>Prograde component of ΔV, m/s (<c>DeltaV.z</c>).</summary>
        public double dvPrograde;
        /// <summary>Normal component of ΔV, m/s (<c>DeltaV.y</c>).</summary>
        public double dvNormal;
        /// <summary>Radial-out component of ΔV, m/s (<c>DeltaV.x</c>).</summary>
        public double dvRadial;
        /// <summary>|ΔV|, m/s.</summary>
        public double dv;
        /// <summary>
        /// Index in <c>patches</c> of the post-burn orbit
        /// (<c>ManeuverNode.nextPatch</c>). -1 if the solver has not
        /// produced one (e.g. the node is past the conic patch limit).
        /// </summary>
        public int patchIndex;
    }
}
