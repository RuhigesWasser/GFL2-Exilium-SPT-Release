using System;
using System.Diagnostics;
using Gfl2.Destroyer.Rendering;
using UnityEngine;

namespace Gfl2.Destroyer;

internal static class RaidPerfProfiler
{
	private sealed class FrameIntervals
	{
		private struct Range
		{
			internal long Start;

			internal long End;
		}

		private Range[] ranges = new Range[32];

		private int count;

		internal long Total { get; private set; }

		internal void Reset()
		{
			count = 0;
			Total = 0L;
		}

		internal void Add(long start, long end)
		{
			if (end > start)
			{
				while (count > 0 && ranges[count - 1].End >= start)
				{
					Range range = ranges[--count];
					Total -= range.End - range.Start;
					start = Math.Min(start, range.Start);
					end = Math.Max(end, range.End);
				}
				if (count == ranges.Length)
				{
					Array.Resize(ref ranges, count * 2);
				}
				ranges[count++] = new Range
				{
					Start = start,
					End = end
				};
				Total += end - start;
			}
		}
	}

	internal static bool Enabled;

	private static readonly double TicksToMs = 1000.0 / (double)Stopwatch.Frequency;

	private static int currentFrame = -1;

	private static double frameEchelonMs;

	private static double frameHiddenWearMs;

	private static double frameRigMs;

	private static double framePhysicsMs;

	private static double frameHitboxMs;

	private static double frameNativeMs;

	private static int frameVisibleEntries;

	private static int frameDrawItems;

	private static int framePrepassDraws;

	private static int frameReceiverDraws;

	private static int frameScissorRects;

	private static int frameNavPaths;

	private static int frameWearChecks;

	private static int frameColliderWrites;

	private static float frameScissorCoveragePct;

	private static double emaEchelonMs;

	private static double emaHiddenWearMs;

	private static double emaRigMs;

	private static double emaPhysicsMs;

	private static double emaHitboxMs;

	private static double emaNativeMs;

	private static double peakEchelonMs;

	private static double peakHiddenWearMs;

	private static double peakRigMs;

	private static double peakPhysicsMs;

	private static double peakHitboxMs;

	private static double peakNativeMs;

	private static double emaFrameSeconds = 1.0 / 60.0;

	private static double emaMeasuredMs;

	private static double worstFrameMs;

	private static FrameIntervals measured;

	private static float lastSummaryTime;

	private static long lastGcBytes;

	private static float lastGcSampleTime;

	private static float heapDeltaKbPerSec;

	private static int lastGc0;

	private static int lastGc1;

	private static int lastGc2;

	private static bool gcCountsInit;

	private static int lastVisibleEntries;

	private static int lastDrawItems;

	private static int lastPrepassDraws;

	private static int lastReceiverDraws;

	private static int lastScissorRects;

	private static int lastNavPaths;

	private static int lastWearChecks;

	private static int lastColliderWrites;

	private static float lastScissorCoveragePct;

	private const int FrameRingCap = 1024;

	private static readonly float[] frameMsRing = new float[1024];

	private static readonly float[] frameMsScratch = new float[1024];

	private static int frameMsWriteIdx;

	private static int frameMsCount;

	private static int winFrames;

	private static int winOver33;

	private static int winOver50;

	private static int winOver100;

	private static int winSpikeLogs;

	private static int winNearbyCalls;

	private static int winPassToggleCount;

	private static long winPassToggleTicks;

	private static int winRlEval;

	private static int winRlClose;

	private static int winRlCacheHit;

	private static int winRlRays;

	private static int winRlHitFull;

	private static long winRlTicks;

	private static int winSkyRays;

	private static int winSunSchedRays;

	private static int winSunMaskActive;

	private static int winSunConsumed;

	private static long winSunWaitTicks;

	private static int winIsBodyDead;

	private static int winCorpseLookups;

	private static int winAliveAndCorpse;

	private static int winHiddenVisits;

	private static int winHiddenWrites;

	private static int winSpawnGuardScans;

	private static int winSoundBankCalls;

	private static int winAudioObs;

	private static int winAudioLoc;

	private static int winAudioFallback;

	private static int winAudioFallbackValid;

	private static int winAudioFootwear;

	private static int winAudioDecodes;

	private static long winAudioDecodeTicks;

	private static int winPersistWrites;

	private static long winPersistWriteTicks;

	private static long winPersistReplaceTicks;

	internal static Func<string> CatalogLedgerProvider;

	private static GUIStyle boxStyle;

	private static GUIStyle textStyle;

	private static Texture2D bgTex;

	private static string cachedOverlayText = "";

	private static float nextOverlayRebuildAt;

	private static double CloseSample(long start)
	{
		long timestamp = Stopwatch.GetTimestamp();
		measured.Add(start, timestamp);
		return (double)(timestamp - start) * TicksToMs;
	}

	internal static long Begin()
	{
		if (!Enabled)
		{
			return 0L;
		}
		return Stopwatch.GetTimestamp();
	}

	private static void EnsureFrame()
	{
		int frameCount = Time.frameCount;
		if (frameCount == currentFrame)
		{
			return;
		}
		if (measured == null)
		{
			measured = new FrameIntervals();
		}
		if (currentFrame >= 0 && frameCount == currentFrame + 1)
		{
			emaEchelonMs += (frameEchelonMs - emaEchelonMs) * 0.08;
			emaHiddenWearMs += (frameHiddenWearMs - emaHiddenWearMs) * 0.08;
			emaRigMs += (frameRigMs - emaRigMs) * 0.08;
			emaPhysicsMs += (framePhysicsMs - emaPhysicsMs) * 0.08;
			emaHitboxMs += (frameHitboxMs - emaHitboxMs) * 0.08;
			emaNativeMs += (frameNativeMs - emaNativeMs) * 0.08;
			if (frameEchelonMs > peakEchelonMs)
			{
				peakEchelonMs = frameEchelonMs;
			}
			if (frameHiddenWearMs > peakHiddenWearMs)
			{
				peakHiddenWearMs = frameHiddenWearMs;
			}
			if (frameRigMs > peakRigMs)
			{
				peakRigMs = frameRigMs;
			}
			if (framePhysicsMs > peakPhysicsMs)
			{
				peakPhysicsMs = framePhysicsMs;
			}
			if (frameHitboxMs > peakHitboxMs)
			{
				peakHitboxMs = frameHitboxMs;
			}
			if (frameNativeMs > peakNativeMs)
			{
				peakNativeMs = frameNativeMs;
			}
			emaMeasuredMs += ((double)measured.Total * TicksToMs - emaMeasuredMs) * 0.08;
			float unscaledDeltaTime = Time.unscaledDeltaTime;
			if (unscaledDeltaTime > 0f && !float.IsInfinity(unscaledDeltaTime))
			{
				double num = (double)unscaledDeltaTime * 1000.0;
				emaFrameSeconds += ((double)unscaledDeltaTime - emaFrameSeconds) * 0.06;
				worstFrameMs = Math.Max(worstFrameMs, num);
				frameMsRing[frameMsWriteIdx] = (float)num;
				frameMsWriteIdx = (frameMsWriteIdx + 1) & 0x3FF;
				if (frameMsCount < 1024)
				{
					frameMsCount++;
				}
				winFrames++;
				if (num > 33.333)
				{
					winOver33++;
				}
				if (num > 50.0)
				{
					winOver50++;
					if (num > 100.0)
					{
						winOver100++;
					}
					RecordSpike("Frame", num, null);
				}
			}
			lastVisibleEntries = frameVisibleEntries;
			lastDrawItems = frameDrawItems;
			lastPrepassDraws = framePrepassDraws;
			lastReceiverDraws = frameReceiverDraws;
			lastScissorRects = frameScissorRects;
			lastScissorCoveragePct = frameScissorCoveragePct;
			lastNavPaths = frameNavPaths;
			lastWearChecks = frameWearChecks;
			lastColliderWrites = frameColliderWrites;
		}
		else
		{
			lastGcSampleTime = (lastSummaryTime = 0f);
			heapDeltaKbPerSec = 0f;
			emaFrameSeconds = 1.0 / 60.0;
			emaMeasuredMs = (worstFrameMs = 0.0);
			emaEchelonMs = (emaHiddenWearMs = (emaRigMs = (emaPhysicsMs = (emaHitboxMs = (emaNativeMs = 0.0)))));
			peakEchelonMs = (peakHiddenWearMs = (peakRigMs = (peakPhysicsMs = (peakHitboxMs = (peakNativeMs = 0.0)))));
			ResetWindowCounters();
			gcCountsInit = false;
		}
		measured.Reset();
		currentFrame = frameCount;
		frameEchelonMs = (frameHiddenWearMs = (frameRigMs = (framePhysicsMs = (frameHitboxMs = (frameNativeMs = 0.0)))));
		frameVisibleEntries = (frameDrawItems = (framePrepassDraws = (frameReceiverDraws = 0)));
		frameScissorRects = (frameNavPaths = (frameWearChecks = (frameColliderWrites = 0)));
		frameScissorCoveragePct = 100f;
	}

	internal static void EndEchelon(long start)
	{
		if (Enabled && start != 0L)
		{
			EnsureFrame();
			frameEchelonMs += CloseSample(start);
		}
	}

	internal static void EndHiddenWear(long start)
	{
		if (Enabled && start != 0L)
		{
			EnsureFrame();
			frameHiddenWearMs += CloseSample(start);
		}
	}

	internal static void EndOriginalRig(long start)
	{
		if (Enabled && start != 0L)
		{
			EnsureFrame();
			frameRigMs += CloseSample(start);
		}
	}

	internal static void EndKawaiiPhysics(long start)
	{
		if (Enabled && start != 0L)
		{
			EnsureFrame();
			framePhysicsMs += CloseSample(start);
		}
	}

	internal static void EndHitboxSync(long start)
	{
		if (Enabled && start != 0L)
		{
			EnsureFrame();
			frameHitboxMs += CloseSample(start);
		}
	}

	internal static void EndNativeBefore(long start)
	{
		if (Enabled && start != 0L)
		{
			EnsureFrame();
			frameNativeMs += CloseSample(start);
		}
	}

	internal static void AddNavPath()
	{
		if (Enabled)
		{
			EnsureFrame();
			frameNavPaths++;
		}
	}

	internal static void AddWearCheck()
	{
		if (Enabled)
		{
			EnsureFrame();
			frameWearChecks++;
		}
	}

	internal static void AddColliderWrite()
	{
		if (Enabled)
		{
			EnsureFrame();
			frameColliderWrites++;
		}
	}

	internal static void RecordNativeFrameStats(int visEntries, int drawItems, int prepassDraws, int receiverDraws, int scissorRects, float scissorCovPct)
	{
		if (Enabled)
		{
			EnsureFrame();
			frameVisibleEntries += visEntries;
			frameDrawItems += drawItems;
			framePrepassDraws += prepassDraws;
			frameReceiverDraws += receiverDraws;
			frameScissorRects = scissorRects;
			frameScissorCoveragePct = scissorCovPct;
		}
	}

	internal static void AddNearbyCall()
	{
		if (Enabled)
		{
			winNearbyCalls++;
		}
	}

	internal static void AddPassToggle(int count, long startTicks)
	{
		if (Enabled)
		{
			winPassToggleCount += count;
			if (startTicks != 0L)
			{
				winPassToggleTicks += Stopwatch.GetTimestamp() - startTicks;
			}
		}
	}

	internal static void AddReceiverLightEval(bool isClose, bool cacheHit)
	{
		if (Enabled)
		{
			winRlEval++;
			if (isClose)
			{
				winRlClose++;
			}
			if (cacheHit)
			{
				winRlCacheHit++;
			}
		}
	}

	internal static void AddReceiverLightRay(bool hitBufFull)
	{
		if (Enabled)
		{
			winRlRays++;
			if (hitBufFull)
			{
				winRlHitFull++;
			}
		}
	}

	internal static void EndReceiverLightEval(long startTicks)
	{
		if (Enabled && startTicks != 0L)
		{
			winRlTicks += Stopwatch.GetTimestamp() - startTicks;
		}
	}

	internal static void AddSkyRays(int count)
	{
		if (Enabled)
		{
			winSkyRays += count;
		}
	}

	internal static void AddSunScheduled(int rays, bool maskActive)
	{
		if (Enabled)
		{
			winSunSchedRays += rays;
			if (maskActive)
			{
				winSunMaskActive++;
			}
		}
	}

	internal static void EndSunWait(long startTicks)
	{
		if (Enabled && startTicks != 0L)
		{
			winSunWaitTicks += Stopwatch.GetTimestamp() - startTicks;
		}
	}

	internal static void AddSunConsumed()
	{
		if (Enabled)
		{
			winSunConsumed++;
		}
	}

	internal static void AddIsBodyDeadCall()
	{
		if (Enabled)
		{
			winIsBodyDead++;
		}
	}

	internal static void AddCorpseLookup(bool aliveAndCorpse)
	{
		if (Enabled)
		{
			winCorpseLookups++;
			if (aliveAndCorpse)
			{
				winAliveAndCorpse++;
			}
		}
	}

	internal static void AddHiddenWearScan(int visits, int writes)
	{
		if (Enabled)
		{
			winHiddenVisits += visits;
			winHiddenWrites += writes;
		}
	}

	internal static void AddSpawnGuardScan()
	{
		if (Enabled)
		{
			winSpawnGuardScans++;
		}
	}

	internal static void AddSoundBankCall()
	{
		if (Enabled)
		{
			winSoundBankCalls++;
		}
	}

	internal static void AddAudioObservedHit()
	{
		if (Enabled)
		{
			winAudioObs++;
		}
	}

	internal static void AddAudioLocalHit()
	{
		if (Enabled)
		{
			winAudioLoc++;
		}
	}

	internal static void AddAudioFallback(bool validStep)
	{
		if (Enabled)
		{
			winAudioFallback++;
			if (validStep)
			{
				winAudioFallbackValid++;
			}
		}
	}

	internal static void AddAudioFootwearApplied()
	{
		if (Enabled)
		{
			winAudioFootwear++;
		}
	}

	internal static void RecordAudioDecode(long startTicks, string key)
	{
		if (Enabled && startTicks != 0L)
		{
			long num = Stopwatch.GetTimestamp() - startTicks;
			winAudioDecodes++;
			winAudioDecodeTicks += num;
			double num2 = (double)num * TicksToMs;
			if (num2 >= 2.0)
			{
				RecordSpike("AudioDecode", num2, key);
			}
		}
	}

	internal static void RecordPersist(string source, long writeTicks, long replaceTicks)
	{
		if (Enabled)
		{
			if (writeTicks < 0)
			{
				writeTicks = 0L;
			}
			if (replaceTicks < 0)
			{
				replaceTicks = 0L;
			}
			winPersistWrites++;
			winPersistWriteTicks += writeTicks;
			winPersistReplaceTicks += replaceTicks;
			double num = (double)(writeTicks + replaceTicks) * TicksToMs;
			if (num >= 2.0)
			{
				RecordSpike("Persist." + source, num, null);
			}
		}
	}

	internal static void RecordSpike(string source, double ms, string detail)
	{
		if (Enabled && winSpikeLogs < 10)
		{
			winSpikeLogs++;
			if (string.IsNullOrEmpty(detail))
			{
				Plugin.Log?.LogInfo($"[GFL2-Perf][SPIKE] src={source} ms={ms:F2}");
			}
			else
			{
				Plugin.Log?.LogInfo($"[GFL2-Perf][SPIKE] src={source} ms={ms:F2} detail={detail}");
			}
		}
	}

	private static void ResetWindowCounters()
	{
		frameMsWriteIdx = (frameMsCount = 0);
		winFrames = (winOver33 = (winOver50 = (winOver100 = (winSpikeLogs = 0))));
		winNearbyCalls = (winPassToggleCount = 0);
		winPassToggleTicks = 0L;
		winRlEval = (winRlClose = (winRlCacheHit = (winRlRays = (winRlHitFull = 0))));
		winRlTicks = 0L;
		winSkyRays = (winSunSchedRays = (winSunMaskActive = (winSunConsumed = 0)));
		winSunWaitTicks = 0L;
		winIsBodyDead = (winCorpseLookups = (winAliveAndCorpse = (winHiddenVisits = (winHiddenWrites = (winSpawnGuardScans = 0)))));
		winSoundBankCalls = (winAudioObs = (winAudioLoc = (winAudioFallback = (winAudioFallbackValid = (winAudioFootwear = (winAudioDecodes = 0))))));
		winAudioDecodeTicks = 0L;
		winPersistWrites = 0;
		winPersistWriteTicks = (winPersistReplaceTicks = 0L);
	}

	private static float Percentile(int n, float p)
	{
		if (n <= 0)
		{
			return 0f;
		}
		int num = Mathf.Clamp((int)Math.Ceiling((float)n * p) - 1, 0, n - 1);
		return frameMsScratch[num];
	}

	internal static void Tick()
	{
		if (!Enabled)
		{
			return;
		}
		EnsureFrame();
		float unscaledTime = Time.unscaledTime;
		if (lastGcSampleTime <= 0f)
		{
			lastGcSampleTime = unscaledTime;
			lastGcBytes = GC.GetTotalMemory(forceFullCollection: false);
			lastSummaryTime = unscaledTime;
		}
		else if (unscaledTime - lastGcSampleTime >= 1f)
		{
			long totalMemory = GC.GetTotalMemory(forceFullCollection: false);
			heapDeltaKbPerSec = (float)((double)(totalMemory - lastGcBytes) / 1024.0 / (double)(unscaledTime - lastGcSampleTime));
			lastGcBytes = totalMemory;
			lastGcSampleTime = unscaledTime;
		}
		if (unscaledTime - lastSummaryTime >= 10f)
		{
			lastSummaryTime = unscaledTime;
			int num = GC.CollectionCount(0);
			int num2 = GC.CollectionCount(1);
			int num3 = GC.CollectionCount(2);
			int num4 = (gcCountsInit ? (num - lastGc0) : 0);
			int num5 = (gcCountsInit ? (num2 - lastGc1) : 0);
			int num6 = (gcCountsInit ? (num3 - lastGc2) : 0);
			lastGc0 = num;
			lastGc1 = num2;
			lastGc2 = num3;
			gcCountsInit = true;
			long num7 = GC.GetTotalMemory(forceFullCollection: false) / 1048576;
			float num8 = 0f;
			float num9 = 0f;
			float num10 = 0f;
			int num11 = frameMsCount;
			if (num11 > 0)
			{
				Array.Copy(frameMsRing, frameMsScratch, num11);
				Array.Sort(frameMsScratch, 0, num11);
				num8 = Percentile(num11, 0.5f);
				num9 = Percentile(num11, 0.95f);
				num10 = Percentile(num11, 0.99f);
			}
			Plugin.Log?.LogInfo($"[GFL2-Perf] UpdateHz={1.0 / emaFrameSeconds:F1} FrameMs(P50/95/99/Max)={num8:F1}/{num9:F1}/{num10:F1}/{worstFrameMs:F1} Spikes(>33/50/100)={winOver33}/{winOver50}/{winOver100} GC(0/1/2)={num4}/{num5}/{num6} Mono={num7}MiB HeapDelta={heapDeltaKbPerSec:F0}KiB/s TimedUnion={emaMeasuredMs:F2}ms (incl Ech={emaEchelonMs:F2}/{peakEchelonMs:F2} Wear={emaHiddenWearMs:F2}/{peakHiddenWearMs:F2} Rig={emaRigMs:F2}/{peakRigMs:F2} Phys={emaPhysicsMs:F2}/{peakPhysicsMs:F2} Hb={emaHitboxMs:F2}/{peakHitboxMs:F2} Native={emaNativeMs:F2}/{peakNativeMs:F2}) Vis={lastVisibleEntries} Draw={lastDrawItems} Pre={lastPrepassDraws} Rec={lastReceiverDraws} Scissor={lastScissorRects}({lastScissorCoveragePct:F0}%) Nav={lastNavPaths} ColW={lastColliderWrites}");
			Plugin.Log?.LogInfo($"[GFL2-Perf][Sub] N={winFrames}f Nearby={winNearbyCalls} PassTog={winPassToggleCount}({(double)winPassToggleTicks * TicksToMs:F2}ms) RL(ev={winRlEval} close={winRlClose} hit={winRlCacheHit} ray={winRlRays} full={winRlHitFull} {(double)winRlTicks * TicksToMs:F2}ms) SkyRay={winSkyRays} Sun(ray={winSunSchedRays} mask={winSunMaskActive} used={winSunConsumed} wait={(double)winSunWaitTicks * TicksToMs:F2}ms) Dead(c={winIsBodyDead} lk={winCorpseLookups} aliveCorpse={winAliveAndCorpse}) Wear(vis={winHiddenVisits} wr={winHiddenWrites} guard={winSpawnGuardScans}) Aud(sb={winSoundBankCalls} obs={winAudioObs} loc={winAudioLoc} fb={winAudioFallbackValid}/{winAudioFallback} fw={winAudioFootwear} dec={winAudioDecodes}/{(double)winAudioDecodeTicks * TicksToMs:F2}ms) Persist(n={winPersistWrites} wr={(double)winPersistWriteTicks * TicksToMs:F2}ms rep={(double)winPersistReplaceTicks * TicksToMs:F2}ms)");
			string text = NativeLibrary.FormatColorViewLedger();
			string text2 = ((CatalogLedgerProvider != null) ? CatalogLedgerProvider() : "n/a");
			string text3 = CharacterAudio.FormatAudioLedger();
			string text4 = AdaptiveMemoryGovernor.FormatLedger();
			Plugin.Log?.LogInfo($"[GFL2-Perf][Ledger] {text} | {text2} | {text3} | {text4}");
			worstFrameMs = 0.0;
			peakEchelonMs = (peakHiddenWearMs = (peakRigMs = (peakPhysicsMs = (peakHitboxMs = (peakNativeMs = 0.0)))));
			ResetWindowCounters();
		}
	}

	internal static void DrawGui()
	{
		if (Enabled && Event.current != null && Event.current.type == EventType.Repaint)
		{
			if (bgTex == null)
			{
				bgTex = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false);
				bgTex.SetPixel(0, 0, new Color(0.05f, 0.07f, 0.1f, 0.78f));
				bgTex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			}
			if (boxStyle == null)
			{
				boxStyle = new GUIStyle(GUI.skin.box);
				boxStyle.normal.background = bgTex;
				boxStyle.padding = new RectOffset(8, 8, 6, 6);
			}
			if (textStyle == null)
			{
				textStyle = new GUIStyle(GUI.skin.label)
				{
					fontSize = 12,
					richText = false,
					alignment = TextAnchor.UpperLeft
				};
				textStyle.normal.textColor = new Color(0.92f, 0.96f, 1f, 1f);
			}
			float unscaledTime = Time.unscaledTime;
			if (unscaledTime >= nextOverlayRebuildAt)
			{
				nextOverlayRebuildAt = unscaledTime + 0.25f;
				cachedOverlayText = $"GFL2 | {1.0 / emaFrameSeconds:F1} Hz | Timed {emaMeasuredMs:F2} ms | Heap {heapDeltaKbPerSec:+0;-0;0} KiB/s\nEchelonMove: {emaEchelonMs:F2} ms (Nav:{lastNavPaths}) | HiddenWear: {emaHiddenWearMs:F2} ms (Chk:{lastWearChecks})\nOriginalRig: {emaRigMs:F2} ms | KawaiiPhys: {emaPhysicsMs:F2} ms | Hitbox: {emaHitboxMs:F2} ms (W:{lastColliderWrites})\nNativeBefore: {emaNativeMs:F2} ms | Vis:{lastVisibleEntries} Draw:{lastDrawItems} Pre:{lastPrepassDraws} Rec:{lastReceiverDraws}\nScissor {lastScissorRects} ({lastScissorCoveragePct:F0}%) | Max frame {worstFrameMs:F1} ms";
			}
			Rect position = new Rect((float)Screen.width - 430f - 12f, 12f, 430f, 96f);
			GUI.Box(position, GUIContent.none, boxStyle);
			GUI.Label(new Rect(position.x + 8f, position.y + 6f, position.width - 16f, position.height - 12f), cachedOverlayText, textStyle);
		}
	}
}
