using System;
using System.Collections.Generic;

namespace DnoCoop.GameAdapter
{
    // This scope owns only resources successfully created by one NetworkWorld
    // constructor. The Unity World itself is always owned by the game.
    public sealed class ConstructionRollback
    {
        private sealed class Entry
        {
            public string Name;
            public IDisposable Resource;
            public Action Reset;
        }

        private readonly List<Entry> entries = new List<Entry>();

        public void Track(string name, IDisposable resource)
        {
            if (resource != null) entries.Add(new Entry { Name = name, Resource = resource });
        }

        public void TrackReset(string name, Action reset)
        {
            if (reset != null) entries.Add(new Entry { Name = name, Reset = reset });
        }

        public void Rollback(Action<object> audit)
        {
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                Entry entry = entries[i];
                // Retire the entry before disposal: neither a failed cleanup nor
                // a repeated rollback may dispose an ECS query twice.
                entries.RemoveAt(i);
                try
                {
                    if (entry.Resource != null) entry.Resource.Dispose();
                    else entry.Reset();
                }
                catch (Exception error)
                {
                    // Preserve the original construction exception, while still
                    // attempting every other registered resource.
                    if (audit == null) continue;
                    try
                    {
                        var record = new Dictionary<string, object>();
                        record.Add("action", "networkWorldConstructionCleanupFailed");
                        record.Add("resource", entry.Name);
                        record.Add("error", error.ToString());
                        audit(record);
                    }
                    catch (Exception) { }
                }
            }
        }
    }
}
