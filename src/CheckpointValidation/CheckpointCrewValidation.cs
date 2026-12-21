using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace DnoCoop.GameAdapter
{
    // Runs only after BootstrapReferenceValidator's existing identity/reference checks.
    // A unit's saved crew buffer does not recreate GhostCitizen on ordinary citizens.
    // In particular, a partially executed disband can leave a live unit pointing at
    // already released citizens. Reject this state; do not reclaim or delete citizens.
    public static class CheckpointCrewValidation
    {
        public static void Validate(JObject payload)
        {
            var units = new HashSet<int>();
            foreach (JToken unit in (JArray)payload["units"])
                units.Add((int)unit["referenceId"]);

            var citizens = new Dictionary<int, JToken>();
            foreach (JToken citizen in (JArray)payload["citizens"])
                citizens.Add((int)citizen["referenceId"], citizen);

            JArray references = payload["ghostCitizenReferences"] as JArray;
            if (references == null) return;
            var owners = new Dictionary<int, int>();
            var counts = new Dictionary<int, int>();
            foreach (JToken reference in references)
            {
                int holder = (int)reference["HolderReferenceId"];
                if (!units.Contains(holder)) continue;
                // Building/trainer references have different native loading semantics.
                int citizenId = (int)reference["CitizenReferenceId"];
                if (owners.ContainsKey(citizenId))
                    throw Invalid(reference, holder, citizenId, "duplicate unit crew reference; first holder=" + owners[citizenId]);
                owners.Add(citizenId, holder);
                int count;
                counts.TryGetValue(holder, out count);
                if (count >= 7) throw Invalid(reference, holder, citizenId, "unit crew exceeds replication bound 7");
                counts[holder] = count + 1;

                JToken citizen;
                if (!citizens.TryGetValue(citizenId, out citizen)) continue;
                // References may also point to saved units, whose save record has no
                // isGhostCitizen field. Keep their native checks; do not invent a flag.
                if (!(bool)citizen["isGhostCitizen"])
                    throw Invalid(reference, holder, citizenId, "referenced citizen is no longer a crew member (isGhostCitizen=false)");
                int root = (int)citizen["rootUnitReferecneId"];
                // The native saver may omit the reverse owner. RestoreLoadedOwners
                // already reconstructs that null owner from a valid forward reference.
                if (root > 0 && root != holder)
                    throw Invalid(reference, holder, citizenId, "conflicting reverse owner=" + root);
            }
        }

        static InvalidDataException Invalid(JToken reference, int holder, int citizen, string reason)
        {
            return new InvalidDataException("存档乘员归属不一致，请改用异常发生前的存档。Bootstrap crew ownership invalid: " +
                reason + " (holder=" + holder + ", citizen=" + citizen + ", at " + reference.Path + ")");
        }
    }
}
