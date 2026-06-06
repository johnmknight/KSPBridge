using System.Collections.Generic;

namespace KSPBridge.Telemetry.Producers
{
    /// <summary>
    /// Publishes <c>{prefix}/science</c> at 1 Hz, retained — the vessel's science inventory.
    /// All stock API (covers DMagic too, since its modules subclass ModuleScienceExperiment /
    /// implement IScienceDataContainer). The bridge computes each experiment's STATE so the
    /// command UI just colours by it: ready / hasData / used / unavailable.
    /// </summary>
    public class ScienceProducer : ITelemetryProducer, IRetainable
    {
        public string TopicSuffix => "science";
        public int RateDivisor => 10;   // 1 Hz — science state changes slowly + on discrete events
        public bool Retain => true;     // a late subscriber sees the current inventory immediately

        public object Build(Vessel vessel)
        {
            if (vessel == null) return null;

            bool hasRnD = ResearchAndDevelopment.Instance != null;
            ExperimentSituations sit = ScienceUtil.GetExperimentSituation(vessel);
            CelestialBody body = vessel.mainBody;
            string biomeId = body != null ? ScienceUtil.GetExperimentBiome(body, vessel.latitude, vessel.longitude) : "";
            string biomeName = body != null ? ScienceUtil.GetBiomedisplayName(body, biomeId) : "";

            var exps = new List<ScienceExperimentEntry>();
            int loose = 0;
            var experimentModules = vessel.FindPartModulesImplementing<ModuleScienceExperiment>();
            for (int i = 0; i < experimentModules.Count; i++)
            {
                ModuleScienceExperiment mse = experimentModules[i];
                if (mse == null) continue;

                ScienceExperiment exp = ResearchAndDevelopment.GetExperiment(mse.experimentID);
                bool avail = exp != null && exp.IsAvailableWhile(sit, body);
                int dataCount = mse.GetScienceCount();
                loose += dataCount;
                bool inoperable = mse.Inoperable;

                // STATE: data aboard wins; then spent (inoperable); then context gate; else ready.
                string state = dataCount > 0 ? "hasData" : (inoperable ? "used" : (!avail ? "unavailable" : "ready"));

                float value = -1f;
                if (hasRnD && exp != null && avail)
                {
                    string b = exp.BiomeIsRelevantWhile(sit) ? biomeId : "";
                    ScienceSubject subj = ResearchAndDevelopment.GetExperimentSubject(exp, sit, body, b, ScienceUtil.GetBiomedisplayName(body, b));
                    value = ResearchAndDevelopment.GetScienceValue(exp.baseValue * exp.dataScale, subj);
                }

                exps.Add(new ScienceExperimentEntry
                {
                    partId = mse.part.flightID.ToString(),
                    partTitle = PartTitle(mse.part),
                    experimentID = mse.experimentID,
                    title = exp != null ? exp.experimentTitle : mse.experimentID,
                    state = state,
                    availableHere = avail,
                    deployed = mse.Deployed,
                    inoperable = inoperable,
                    rerunnable = mse.rerunnable,
                    resettable = mse.resettable,
                    dataCount = dataCount,
                    value = value,
                });
            }

            var cons = new List<ScienceContainerEntry>();
            var containerModules = vessel.FindPartModulesImplementing<ModuleScienceContainer>();
            for (int i = 0; i < containerModules.Count; i++)
            {
                ModuleScienceContainer c = containerModules[i];
                if (c == null) continue;

                var items = new List<ScienceDataItem>();
                ScienceData[] data = c.GetData();
                if (data != null)
                    for (int d = 0; d < data.Length; d++)
                        items.Add(new ScienceDataItem { title = data[d].title, amount = data[d].dataAmount });

                cons.Add(new ScienceContainerEntry
                {
                    partId = c.part.flightID.ToString(),
                    partTitle = PartTitle(c.part),
                    stored = c.GetStoredDataCount(),
                    capacity = (int)c.capacity,
                    data = items,
                });
            }

            return new ScienceTelemetry
            {
                id = vessel.id.ToString(),
                hasRnD = hasRnD,
                situation = sit.ToString(),
                biome = biomeName,
                body = body != null ? body.bodyName : "",
                experiments = exps,
                containers = cons,
                looseDataCount = loose,
            };
        }

        private static string PartTitle(Part p)
        {
            if (p == null) return "";
            return (p.partInfo != null && !string.IsNullOrEmpty(p.partInfo.title)) ? p.partInfo.title : p.name;
        }
    }
}
