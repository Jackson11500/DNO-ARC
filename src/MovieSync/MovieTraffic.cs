using DnoCoop.Core;

namespace DnoCoop.GameAdapter
{
    // One value per NetworkWorld. The movie clock, scene ledger, lifecycle
    // queues, authority and the original capture schedule never use this budget.
    public struct MovieTraffic
    {
        uint epoch;
        ulong movie, nextActor;
        int actors;
        float clock;
        double since, last;
        double[] due;
        ulong selected;
        public bool Reduced;

        public bool Begin(uint generation, ulong instance, double now, ActorCaptureSlice slice,
            ulong nextId, int count, int births, int crew, float elapsed)
        {
            bool reset = instance == 0 || generation != epoch || instance != movie ||
                nextId != nextActor || actors != count || births != 0 || crew != 0 || elapsed != clock ||
                now < last || now - last > 1.0;
            epoch = generation;
            movie = instance;
            nextActor = nextId;
            actors = count;
            clock = elapsed;
            last = now;
            if (reset) since = now;
            if (reset || now - since < 1.25)
            {
                Reduced = false;
                return true;
            }
            // Stagger work across the same 64 native buckets. Only pick IDs
            // actually due in this slice, keeping SampleTime monotonic.
            if (!Reduced)
            {
                if (due == null) due = new double[64];
                for (int i = 0; i < due.Length; ++i) due[i] = now + (i % 5) * 0.1;
                Reduced = true;
            }
            selected = 0;
            for (int i = 0; i < due.Length; ++i)
            {
                if (now < due[i] || !slice.Contains((ulong)i)) continue;
                selected |= 1UL << i;
                due[i] = now + 0.45;
            }
            return selected != 0;
        }

        public static bool Includes(ref ActorCaptureSlice slice, ulong id, ref MovieTraffic traffic)
        {
            return traffic.Reduced ? (traffic.selected & (1UL << (int)(id & 63))) != 0 : slice.Contains(id);
        }

        public static bool Send(InterestScheduler scheduler, StateRecord state, double now, ref MovieTraffic traffic)
        {
            if (!traffic.Reduced) return scheduler.ShouldSend(state, now);
            // Changed records retain the original distance/selection checks.
            // Spread unchanged refreshes independently of the low six slice bits.
            return scheduler.ShouldSendForCapture(state, now, 5.0 + ((state.Id >> 6) & 31) * 0.125);
        }

        ulong shown;
        double rendered;

        public bool Interpolate(ulong instance, double now)
        {
            if (instance != 0 && instance == shown && now >= rendered && now - rendered < 0.20)
                return false;
            shown = instance;
            rendered = now;
            return true;
        }
    }
}
