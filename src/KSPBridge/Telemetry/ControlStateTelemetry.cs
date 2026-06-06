using System;

namespace KSPBridge.Telemetry
{
    /// <summary>
    /// Payload shape for the <c>{prefix}/control</c> topic — the pilot-facing
    /// control state a command UI needs to reflect honestly: is SAS on (and in
    /// what mode), is RCS on, where's the throttle, which stage is up, and the
    /// state of the common action groups (gear / lights / brakes).
    ///
    /// This exists because a touch command panel was previously guessing these
    /// optimistically (showing what it had *commanded*, which drifts from
    /// reality whenever something else — MechJeb, a kerbal, an action group —
    /// changes them). Publishing the real state lets the panel show truth.
    ///
    /// Retained (via <c>IRetainable</c>) so a late subscriber sees the current
    /// switch positions immediately rather than waiting for the next tick.
    ///
    /// Note: <see cref="sasMode"/> is the STOCK SAS hold (StabilityAssist /
    /// Prograde / Maneuver / …) from <c>Vessel.Autopilot.Mode</c>. It is NOT
    /// the MechJeb SmartASS mode — those are independent systems. A UI tracking
    /// SmartASS should continue to track what it commanded MechJeb.
    /// </summary>
    [Serializable]
    public class ControlStateTelemetry
    {
        public string id;
        public uint persistentId;

        /// <summary><c>Vessel.Autopilot.Enabled</c> — stock SAS on/off.</summary>
        public bool sasEnabled;

        /// <summary>
        /// Stock SAS hold mode name from <c>VesselAutopilot.AutopilotMode</c>
        /// (e.g. "StabilityAssist", "Prograde", "Target", "Maneuver"). Only
        /// meaningful while <see cref="sasEnabled"/> is true.
        /// </summary>
        public string sasMode;

        /// <summary>RCS action group state.</summary>
        public bool rcsEnabled;

        /// <summary>Gear action group state (true = deployed/down).</summary>
        public bool gearDown;

        /// <summary>Lights action group state.</summary>
        public bool lightsOn;

        /// <summary>Brakes action group state (true = held on).</summary>
        public bool brakesOn;

        /// <summary>
        /// Current main throttle, 0..1, from <c>Vessel.ctrlState.mainThrottle</c>.
        /// Reflects whatever is actually driving it (pilot, MechJeb, etc.).
        /// </summary>
        public float throttle;

        /// <summary><c>Vessel.currentStage</c> — the stage that fires next.</summary>
        public int currentStage;
    }
}
