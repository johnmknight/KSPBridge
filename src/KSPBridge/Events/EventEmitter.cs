using System;
using KSPBridge.Mqtt;
using UnityEngine;

namespace KSPBridge.Events
{
    /// <summary>
    /// Emits discrete MISSION EVENTS to the sibling <c>ksp/event/*</c> tree (parallel to the polled
    /// <c>ksp/telemetry/*</c> topics) so PAO / ArtemisOps / MOCR consoles react to facts without polling.
    /// Event-driven off stock <c>GameEvents</c> - liftoff, staging, orbit-achieved, atmospheric entry,
    /// landing, SOI change - plus a RETAINED current mission-phase. Spec: docs/mechjeb-spec/10-sim-mission-control.md.
    ///
    /// Derived events with no direct GameEvent (MECO, MAX_Q, TOWER_CLEAR) are a follow-up: they need a small
    /// per-tick detector. The command-side events (countdown / abort / go-no-go) are emitted by KSPCommandBridge.
    /// </summary>
    public class EventEmitter
    {
        private readonly MqttBridge _bridge;
        private readonly string _root;   // e.g. "ksp/event"

        public EventEmitter(MqttBridge bridge, Settings settings)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            // Derive the event root from the telemetry prefix: "ksp/telemetry" -> "ksp/event".
            string p = settings.TopicPrefix ?? "ksp/telemetry";
            const string tele = "/telemetry";
            _root = p.EndsWith(tele) ? p.Substring(0, p.Length - tele.Length) + "/event" : p + "/event";
        }

        public void Start()
        {
            GameEvents.onStageActivate.Add(OnStage);
            GameEvents.onVesselSituationChange.Add(OnSituation);
            GameEvents.onVesselSOIChanged.Add(OnSOI);
        }

        public void Stop()
        {
            GameEvents.onStageActivate.Remove(OnStage);
            GameEvents.onVesselSituationChange.Remove(OnSituation);
            GameEvents.onVesselSOIChanged.Remove(OnSOI);
        }

        private void OnStage(int stage) =>
            Emit("flight", "staging", FlightGlobals.ActiveVessel, $"\"stage\":{stage}");

        private void OnSituation(GameEvents.HostedFromToAction<Vessel, Vessel.Situations> e)
        {
            Vessel v = e.host;
            Vessel.Situations from = e.from, to = e.to;

            // Semantic events mapped from the transition (mirrors KSA-PAO's event taxonomy).
            if (from == Vessel.Situations.PRELAUNCH && to != Vessel.Situations.PRELAUNCH)
                Emit("flight", "liftoff", v, "");
            else if (to == Vessel.Situations.ORBITING)
                Emit("sim/mission", "orbit-achieved", v, "");
            else if (to == Vessel.Situations.LANDED || to == Vessel.Situations.SPLASHED)
                Emit("sim/mission", "landing", v, $"\"splashed\":{(to == Vessel.Situations.SPLASHED ? "true" : "false")}");
            else if (to == Vessel.Situations.FLYING &&
                     (from == Vessel.Situations.SUB_ORBITAL || from == Vessel.Situations.ORBITING || from == Vessel.Situations.ESCAPING))
                Emit("flight", "entry", v, "");
            else
                Emit("flight", "situation", v, $"\"from\":\"{from}\",\"to\":\"{to}\"");

            // Retained current mission phase, so a late console immediately knows where we are.
            EmitRetained("sim/mission", "mission-phase", v, $"\"phase\":\"{Phase(to)}\"");
        }

        private void OnSOI(GameEvents.HostedFromToAction<Vessel, CelestialBody> e) =>
            Emit("sim/mission", "soi-change", e.host,
                 $"\"from\":\"{Esc(e.from?.bodyName)}\",\"to\":\"{Esc(e.to?.bodyName)}\"");

        private static string Phase(Vessel.Situations s)
        {
            switch (s)
            {
                case Vessel.Situations.PRELAUNCH: return "PRE_LAUNCH";
                case Vessel.Situations.FLYING: return "ATMOSPHERIC";
                case Vessel.Situations.SUB_ORBITAL: return "SUBORBITAL";
                case Vessel.Situations.ORBITING:
                case Vessel.Situations.ESCAPING: return "ORBIT";
                case Vessel.Situations.LANDED:
                case Vessel.Situations.SPLASHED: return "LANDED";
                case Vessel.Situations.DOCKED: return "DOCKED";
                default: return s.ToString();
            }
        }

        private void Emit(string subtree, string name, Vessel v, string extra) => Send(subtree, name, v, extra, false);
        private void EmitRetained(string subtree, string name, Vessel v, string extra) => Send(subtree, name, v, extra, true);

        private void Send(string subtree, string name, Vessel v, string extra, bool retain)
        {
            string vesselBits = v != null
                ? $"\"vesselId\":\"{Esc(v.id.ToString())}\",\"persistentId\":{v.persistentId},\"vesselName\":\"{Esc(v.vesselName)}\""
                : "";
            string data = vesselBits + (extra.Length > 0 ? (vesselBits.Length > 0 ? "," : "") + extra : "");
            string json = "{\"type\":\"mission_event\",\"event\":\"" + name + "\"," +
                          "\"timestamp\":\"" + DateTime.UtcNow.ToString("o") + "\"," +
                          "\"data\":{" + data + "},\"source\":\"kspbridge\"}";
            _bridge.PublishRaw($"{_root}/{subtree}/{name}", json, retain);
        }

        private static string Esc(string s) => string.IsNullOrEmpty(s) ? "" : s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
