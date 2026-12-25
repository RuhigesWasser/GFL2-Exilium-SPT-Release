using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Gfl2.Destroyer.Rendering;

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
		if (string.IsNullOrEmpty(path) || bytes == null)
		{
			return;
		}
		string fullPath = Path.GetFullPath(path);
		lock (gate)
		{
			pending[fullPath] = new PendingWrite
			{
				Bytes = bytes,
				OnError = onError,
				Label = label
			};
			if (inQueue.Add(fullPath))
			{
				queue.Enqueue(fullPath);
			}
			if (!workerRunning)
			{
				workerRunning = true;
				ThreadPool.QueueUserWorkItem(WorkerLoop);
			}
		}
	}

	internal static void FlushPathSync(string path, byte[] latestBytes = null, Action<Exception> onError = null, string label = null, int waitMs = 1500)
	{
		if (string.IsNullOrEmpty(path))
		{
			return;
		}
		string fullPath = Path.GetFullPath(path);
		PendingWrite value = default(PendingWrite);
		bool flag = false;
		lock (gate)
		{
			int tickCount = Environment.TickCount;
			while (string.Equals(activePath, fullPath, StringComparison.OrdinalIgnoreCase))
			{
				int num = waitMs - (Environment.TickCount - tickCount);
				if (num <= 0)
				{
					break;
				}
				Monitor.Wait(gate, num);
			}
			if (pending.TryGetValue(fullPath, out var value2))
			{
				pending.Remove(fullPath);
				value = value2;
				flag = true;
			}
			if (latestBytes != null)
			{
				value = new PendingWrite
				{
					Bytes = latestBytes,
					OnError = (onError ?? value.OnError),
					Label = (label ?? value.Label)
				};
				flag = true;
			}
			if (flag && string.Equals(activePath, fullPath, StringComparison.OrdinalIgnoreCase))
			{
				pending[fullPath] = value;
				if (inQueue.Add(fullPath))
				{
					queue.Enqueue(fullPath);
				}
				return;
			}
			if (flag)
			{
				activePath = fullPath;
			}
		}
		if (!flag)
		{
			return;
		}
		try
		{
			WriteAtomic(fullPath, value.Bytes, recordMainThreadProfiler: true, value.Label);
		}
		catch (Exception obj)
		{
			try
			{
				value.OnError?.Invoke(obj);
			}
			catch
			{
			}
		}
		finally
		{
			lock (gate)
			{
				if (string.Equals(activePath, fullPath, StringComparison.OrdinalIgnoreCase))
				{
					activePath = null;
				}
				Monitor.PulseAll(gate);
			}
		}
	}

	internal static bool FlushAllSync(int waitMs = 4000)
	{
		List<KeyValuePair<string, PendingWrite>> list = null;
		bool flag;
		lock (gate)
		{
			int tickCount = Environment.TickCount;
			while (workerRunning || activePath != null)
			{
				int num = waitMs - (Environment.TickCount - tickCount);
				if (num <= 0)
				{
					break;
				}
				Monitor.Wait(gate, num);
			}
			if (pending.Count > 0)
			{
				list = new List<KeyValuePair<string, PendingWrite>>(pending.Count);
				foreach (KeyValuePair<string, PendingWrite> item in pending)
				{
					if (!string.Equals(activePath, item.Key, StringComparison.OrdinalIgnoreCase))
					{
						list.Add(item);
					}
				}
				for (int i = 0; i < list.Count; i++)
				{
					pending.Remove(list[i].Key);
				}
			}
			flag = !workerRunning && activePath == null && pending.Count == 0;
		}
		if (list != null)
		{
			for (int j = 0; j < list.Count; j++)
			{
				try
				{
					WriteAtomic(list[j].Key, list[j].Value.Bytes, recordMainThreadProfiler: true, list[j].Value.Label);
				}
				catch (Exception obj)
				{
					try
					{
						list[j].Value.OnError?.Invoke(obj);
					}
					catch
					{
					}
				}
			}
		}
		if (!flag)
		{
			Plugin.Log?.LogWarning("AsyncFileReplace did not finish draining within " + waitMs + " ms on shutdown.");
		}
		return flag;
	}

	private static void WorkerLoop(object _)
	{
		while (true)
		{
			string text = null;
			PendingWrite value = default(PendingWrite);
			lock (gate)
			{
				while (queue.Count > 0)
				{
					string text2 = queue.Dequeue();
					inQueue.Remove(text2);
					if (string.Equals(activePath, text2, StringComparison.OrdinalIgnoreCase))
					{
						if (pending.ContainsKey(text2) && inQueue.Add(text2))
						{
							queue.Enqueue(text2);
						}
						Monitor.Wait(gate, 50);
					}
					else if (pending.TryGetValue(text2, out value))
					{
						pending.Remove(text2);
						text = (activePath = text2);
						break;
					}
				}
				if (text == null)
				{
					workerRunning = false;
					Monitor.PulseAll(gate);
					break;
				}
			}
			try
			{
				WriteAtomic(text, value.Bytes, recordMainThreadProfiler: false, value.Label);
			}
			catch (Exception obj)
			{
				try
				{
					value.OnError?.Invoke(obj);
				}
				catch
				{
				}
			}
			finally
			{
				lock (gate)
				{
					if (string.Equals(activePath, text, StringComparison.OrdinalIgnoreCase))
					{
						activePath = null;
					}
					Monitor.PulseAll(gate);
				}
			}
		}
	}

	private static void WriteAtomic(string full, byte[] bytes, bool recordMainThreadProfiler, string label)
	{
		long num = ((recordMainThreadProfiler && !string.IsNullOrEmpty(label)) ? RaidPerfProfiler.Begin() : 0);
		string directoryName = Path.GetDirectoryName(full);
		if (!string.IsNullOrEmpty(directoryName))
		{
			Directory.CreateDirectory(directoryName);
		}
		string text = full + ".tmp";
		File.WriteAllBytes(text, bytes);
		long num2 = ((num != 0L) ? RaidPerfProfiler.Begin() : 0);
		if (File.Exists(full))
		{
			File.Replace(text, full, null);
		}
		else
		{
			File.Move(text, full);
		}
		if (num != 0L)
		{
			RaidPerfProfiler.RecordPersist(label, num2 - num, RaidPerfProfiler.Begin() - num2);
		}
	}
}
