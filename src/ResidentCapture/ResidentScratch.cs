using DnoCoop.Core;

namespace DnoCoop.GameAdapter
{
    // The caller owns one slot per CaptureSlice enumerator. A record leaving
    // Take is never available again unless SameMetadata suppresses publication.
    internal static class ResidentScratch
    {
        internal static SpawnRecord Take(ref SpawnRecord spare)
        {
            SpawnRecord candidate = spare;
            spare = null;
            if (candidate == null) return new SpawnRecord();

            // All other fields are assigned by the original resident initializer.
            candidate.CrewCount = 0;
            candidate.Mission = default(MissionActorState);
            candidate.Indicator = default(IndicatorState);
            return candidate;
        }

        internal static bool Compare(SpawnRecord candidate, SpawnRecord known, ref SpawnRecord spare)
        {
            bool unchanged = candidate.SameMetadata(known);
            if (unchanged && !object.ReferenceEquals(candidate, known)) spare = candidate;
            return unchanged;
        }
    }
}
