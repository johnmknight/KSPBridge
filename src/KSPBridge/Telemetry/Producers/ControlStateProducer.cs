namespace KSPBridge.Telemetry.Producers
{
    /// <summary>
    /// Publishes <c>{prefix}/control</c> at 2 Hz, retained — the real pilot
    /// control state (SAS on/mode, RCS, throttle, stage, gear/lights/brakes)
    /// so a command UI can reflect truth instead of optimistic guesses.
    ///
    /// 2 Hz is plenty: SAS/RCS/action-group toggles are discrete and rare, and
    /// throttle for a context readout doesn't need flight-rate fidelity (a UI
    /// that wants instant feedback on its OWN throttle command can echo that
    /// locally and let this topic correct it). Retained so late subscribers see
    /// the current switch positions immediately.
    /// </summary>
    public class ControlStateProducer : ITelemetryProducer, IRetainable
    {
        public string TopicSuffix => "control";

        // 2 Hz. Discrete switch state + a coarse throttle readout.
        public int RateDivisor => 5;

        // Retained: a console that just connected should see the current
        // switch positions without waiting for the next tick.
        public bool Retain => true;

        public object Build(Vessel vessel)
        {
            if (vessel == null) return null;

            ActionGroupList groups = vessel.ActionGroups;
            VesselAutopilot autopilot = vessel.Autopilot;

            // ctrlState can be momentarily null during scene/vessel switches;
            // treat that as zero throttle rather than throwing.
            float throttle = vessel.ctrlState != null ? vessel.ctrlState.mainThrottle : 0f;

            return new ControlStateTelemetry
            {
                id = vessel.id.ToString(),
                persistentId = vessel.persistentId,

                // Prefer the autopilot's own Enabled flag for SAS; fall back to
                // the action-group bit if the autopilot isn't present yet.
                sasEnabled = autopilot != null ? autopilot.Enabled
                            : (groups != null && groups[KSPActionGroup.SAS]),
                sasMode = autopilot != null ? autopilot.Mode.ToString() : "",

                rcsEnabled = groups != null && groups[KSPActionGroup.RCS],
                gearDown = groups != null && groups[KSPActionGroup.Gear],
                lightsOn = groups != null && groups[KSPActionGroup.Light],
                brakesOn = groups != null && groups[KSPActionGroup.Brakes],

                throttle = throttle,
                currentStage = vessel.currentStage,
            };
        }
    }
}
