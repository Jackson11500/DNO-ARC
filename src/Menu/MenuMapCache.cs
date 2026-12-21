using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace DnoCoop.GameAdapter
{
    // Merged into GameAdapter.dll. Unity-facing calls remain on the original thread.
    internal static class MenuMapCache
    {
        private sealed class Entry
        {
            internal Guid Id;
            internal string Hash;
            internal Exception Error;
            internal long Validation;
        }
        private static ConditionalWeakTable<object, Entry> entries = new ConditionalWeakTable<object, Entry>();
        private static readonly Dictionary<string, string> badFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static MethodInfo computeMethod, readMethod;
        private static bool populated, validating;
        private static int selectedMap;
        private static long validation, hits, computations, negativeHits, invalidations, captureCount;
        private static long captureStart, captureComputations, captureHits;
        private static double lastCaptureMs, lastComputeMs;

        internal static void Clear()
        {
            if (!populated && badFiles.Count == 0) return;
            entries = new ConditionalWeakTable<object, Entry>();
            badFiles.Clear(); populated = false; invalidations++;
        }
        internal static bool ObserveReady(bool ready)
        {
            if (!ready) Clear();
            return ready;
        }
        internal static bool CaptureBegin(bool loaded)
        {
            if (!loaded) Clear();
            captureStart = Stopwatch.GetTimestamp();
            captureComputations = computations; captureHits = hits;
            return loaded;
        }
        internal static void CaptureEnd()
        {
            lastCaptureMs = (Stopwatch.GetTimestamp() - captureStart) * 1000.0 / Stopwatch.Frequency;
            captureCount++;
            try
            {
                string root = Environment.GetEnvironmentVariable("DNO_COOP_DIAGNOSTICS_ROOT");
                if (String.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
                string text = String.Format(CultureInfo.InvariantCulture,
                    "{{\"patch\":\"menu-cache-v1.1\",\"utc\":\"{0:o}\",\"captures\":{1},\"lastCaptureMs\":{2:F3},\"lastCaptureComputations\":{3},\"lastCaptureHits\":{4},\"totalComputations\":{5},\"totalHits\":{6},\"negativeHits\":{7},\"invalidations\":{8},\"lastComputeMs\":{9:F3}",
                    DateTime.UtcNow, captureCount, lastCaptureMs, computations - captureComputations,
                    hits - captureHits, computations, hits, negativeHits, invalidations, lastComputeMs) + "}";
                File.WriteAllText(Path.Combine(root, "menu-cache-performance.json"), text);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        internal static void BeginValidation(int map)
        {
            selectedMap = map; validation++; validating = true;
        }
        internal static void EndValidation() { validating = false; }

        internal static string Get(object map, Guid id, object pair, Type catalog)
        {
            Entry entry;
            if (entries.TryGetValue(map, out entry) && entry.Id == id)
            {
                bool force = validating && entry.Hash != null && entry.Validation != validation &&
                    (unchecked((int)Convert.ToUInt32(entry.Hash.Substring(0, 8), 16)) | Int32.MinValue) == selectedMap;
                if (!force)
                {
                    hits++;
                    if (entry.Error != null) { negativeHits++; throw entry.Error; }
                    return entry.Hash;
                }
            }
            entries.Remove(map);
            entry = new Entry(); entry.Id = id; entry.Validation = validating ? validation : -1;
            computations++;
            long start = Stopwatch.GetTimestamp();
            try
            {
                if (computeMethod == null) computeMethod = catalog.GetMethod("ComputeFingerprintUncached", BindingFlags.Static | BindingFlags.NonPublic);
                if (computeMethod == null) throw new MissingMethodException("ComputeFingerprintUncached");
                entry.Hash = (string)computeMethod.Invoke(null, new object[] { pair });
            }
            catch (TargetInvocationException ex)
            {
                entry.Error = ex.InnerException ?? ex;
            }
            finally { lastComputeMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency; }
            entries.Add(map, entry); populated = true;
            if (entry.Error != null) throw entry.Error;
            return entry.Hash;
        }

        private static string Stamp(string path)
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length.ToString(CultureInfo.InvariantCulture) + ":" + info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) : "missing";
        }
        internal static object ReadLocal(object common, string file, Guid id, Type catalog)
        {
            string stamp = Stamp(file), failed;
            // Include the expected identity: a different directory/ID must never reuse failure.
            string key = file + "|" + id.ToString();
            if (badFiles.TryGetValue(key, out failed) && failed == stamp) { negativeHits++; return null; }
            if (readMethod == null) readMethod = catalog.GetMethod("ReadNativeLocalMapUncached", BindingFlags.Static | BindingFlags.NonPublic);
            if (readMethod == null) throw new MissingMethodException("ReadNativeLocalMapUncached");
            object result;
            try { result = readMethod.Invoke(null, new object[] { common, file, id }); }
            catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; }
            if (result == null && stamp == Stamp(file)) badFiles[key] = stamp;
            else badFiles.Remove(key);
            return result;
        }
    }
}
