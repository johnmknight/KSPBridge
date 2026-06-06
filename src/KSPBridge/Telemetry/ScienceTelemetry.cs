using System;
using System.Collections.Generic;

namespace KSPBridge.Telemetry
{
    /// <summary>
    /// Payload for <c>{prefix}/science</c> — the vessel's science inventory for a command
    /// panel: every experiment (with a bridge-computed state so the UI stays dumb) and every
    /// container (with its stored data items, so the UI can show a "drive directory").
    /// </summary>
    [Serializable]
    public class ScienceTelemetry
    {
        public string id;
        public bool hasRnD;        // false in pure Sandbox (ResearchAndDevelopment.Instance == null)
        public string situation;   // SrfLanded / FlyingLow / InSpaceHigh / ...
        public string biome;       // display biome name
        public string body;
        public List<ScienceExperimentEntry> experiments;
        public List<ScienceContainerEntry> containers;
        public int looseDataCount; // data held in experiments, not yet collected into a container
    }

    [Serializable]
    public class ScienceExperimentEntry
    {
        public string partId;        // part.flightID — how a command addresses this experiment
        public string partTitle;
        public string experimentID;
        public string title;
        public string state;         // "ready" | "hasData" | "used" | "unavailable"
        public bool availableHere;   // experiment.IsAvailableWhile(situation, body)
        public bool deployed;
        public bool inoperable;
        public bool rerunnable;
        public bool resettable;
        public int dataCount;
        public float value;          // remaining science here for this subject; -1 if no R&D
    }

    [Serializable]
    public class ScienceContainerEntry
    {
        public string partId;
        public string partTitle;
        public int stored;           // number of data items held
        public int capacity;
        public List<ScienceDataItem> data;   // the "files" on this drive
    }

    [Serializable]
    public class ScienceDataItem
    {
        public string title;         // e.g. "Crew Report from the launch pad"
        public float amount;         // data amount (Mits)
    }
}
