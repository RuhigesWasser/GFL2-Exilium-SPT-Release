using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Gfl2.Destroyer.Rendering
{
    /// <summary>
    /// Serialized, per-path coalescing background writer that moves atomic temp-write + File.Replace
    /// off Unity's main thread. On Windows/NTFS, File.Replace routinely stalls 7-15 ms synchronously.
    /// </summary>
    internal static class AsyncFileReplace
    {
        private struct PendingWrite
        {
            public byte[] Bytes;
            public Action<Exception> OnError;
            public string Label;
        }

        private static readonly object gate = new object();
        private static readonly Dictionary<string, PendingWrite> pending = new Dictionary<string, PendingWrite>(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> queue = new Queue<string>(4);
        private static readonly HashSet<string> inQueue = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool workerRunning;
        private static string activePath;

        internal static void Enqueue(string path, byte[] bytes, Action<Exception> onError = null, string label = null)
        {
            if (string.IsNullOrEmpty(path) || bytes == null) return;
            string full = Path.GetFullPath(path);
            lock (gate)
            {
                pending[full] = new PendingWrite { Bytes = bytes, OnError = onError, Label = label };
                if (inQueue.Add(full))
                    queue.Enqueue(full);
                if (!workerRunning)
                {
                    workerRunning = true;
                    ThreadPool.QueueUserWorkItem(WorkerLoop);
                }
            }
        }

        internal static void FlushPathSync(string path, byte[] latestBytes = null, Action<Exception> onError = null, string label = null, int waitMs = 1500)
        {
            if (string.IsNullOrEmpty(path)) return;
            string full = Path.GetFullPath(path);
            PendingWrite work = default;
            bool hasWork = false;
            lock (gate)
            {
                int startTick = Environment.TickCount;
                while (string.Equals(activePath, full, StringComparison.OrdinalIgnoreCase))
                {
                    int remaining = waitMs - unchecked(Environment.TickCount - startTick);
                    if (remaining <= 0) break;
                    Monitor.Wait(gate, remaining);
                }
                if (pending.TryGetValue(full, out var queued))
                {
                    pending.Remove(full);
                    work = queued;
                    hasWork = true;
                }
                if (latestBytes != null)
                {
                    work = new PendingWrite { Bytes = latestBytes, OnError = onError ?? work.OnError, Label = label ?? work.Label };
                    hasWork = true;
                }
                if (hasWork && string.Equals(activePath, full, StringComparison.OrdinalIgnoreCase))
                {
                    // Worker did not exit in time; re-queue latest rather than racing on .tmp.
                    pending[full] = work;
                    if (inQueue.Add(full)) queue.Enqueue(full);
                    return;
                }
                if (hasWork)
                    activePath = full;
            }
            if (!hasWork) return;
            try
            {
                WriteAtomic(full, work.Bytes, recordMainThreadProfiler: true, label: work.Label);
            }
            catch (Exception ex)
            {
                try { work.OnError?.Invoke(ex); } catch { }
            }
            finally
            {
                lock (gate)
                {
                    if (string.Equals(activePath, full, StringComparison.OrdinalIgnoreCase))
                        activePath = null;
                    Monitor.PulseAll(gate);
                }
            }
        }

        internal static bool FlushAllSync(int waitMs = 4000)
        {
            List<KeyValuePair<string, PendingWrite>> leftovers = null;
            bool drained;
            lock (gate)
            {
                int startTick = Environment.TickCount;
                while (workerRunning || activePath != null)
                {
                    int remaining = waitMs - unchecked(Environment.TickCount - startTick);
                    if (remaining <= 0) break;
                    Monitor.Wait(gate, remaining);
                }
                if (pending.Count > 0)
                {
                    leftovers = new List<KeyValuePair<string, PendingWrite>>(pending.Count);
                    foreach (var kv in pending)
                    {
                        if (!string.Equals(activePath, kv.Key, StringComparison.OrdinalIgnoreCase))
                            leftovers.Add(kv);
                    }
                    for (int i = 0; i < leftovers.Count; i++)
                        pending.Remove(leftovers[i].Key);
                }
                drained = !workerRunning && activePath == null && pending.Count == 0;
            }
            if (leftovers != null)
            {
                for (int i = 0; i < leftovers.Count; i++)
                {
                    try { WriteAtomic(leftovers[i].Key, leftovers[i].Value.Bytes, recordMainThreadProfiler: true, label: leftovers[i].Value.Label); }
                    catch (Exception ex) { try { leftovers[i].Value.OnError?.Invoke(ex); } catch { } }
                }
            }
            if (!drained)
                Plugin.Log?.LogWarning("AsyncFileReplace did not finish draining within " + waitMs + " ms on shutdown.");
            return drained;
        }

        private static void WorkerLoop(object _)
        {
            while (true)
            {
                string full = null;
                PendingWrite work = default;
                lock (gate)
                {
                    while (queue.Count > 0)
                    {
                        string candidate = queue.Dequeue();
                        inQueue.Remove(candidate);
                        if (string.Equals(activePath, candidate, StringComparison.OrdinalIgnoreCase))
                        {
                            // Sync flush holds this path right now; re-queue if newer bytes are still pending.
                            if (pending.ContainsKey(candidate) && inQueue.Add(candidate))
                                queue.Enqueue(candidate);
                            Monitor.Wait(gate, 50);
                            continue;
                        }
                        if (pending.TryGetValue(candidate, out work))
                        {
                            pending.Remove(candidate);
                            full = candidate;
                            activePath = full;
                            break;
                        }
                    }
                    if (full == null)
                    {
                        workerRunning = false;
                        Monitor.PulseAll(gate);
                        return;
                    }
                }

                try
                {
                    WriteAtomic(full, work.Bytes, recordMainThreadProfiler: false, label: work.Label);
                }
                catch (Exception ex)
                {
                    try { work.OnError?.Invoke(ex); } catch { }
                }
                finally
                {
                    lock (gate)
                    {
                        if (string.Equals(activePath, full, StringComparison.OrdinalIgnoreCase))
                            activePath = null;
                        Monitor.PulseAll(gate);
                    }
                }
            }
        }

        private static void WriteAtomic(string full, byte[] bytes, bool recordMainThreadProfiler, string label)
        {
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string temp = full + ".tmp";
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(full))
                File.Replace(temp, full, null);
            else
                File.Move(temp, full);
        }
    }
}
