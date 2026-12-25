using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.MainMenu;

internal static class BridgeOutfits
{
	private const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

	private static readonly Dictionary<string, string> History = new Dictionary<string, string>(StringComparer.Ordinal);

	private static bool _read;

	private static bool _failed;

	private static object _wardrobe;

	private static MethodInfo _equipped;

	private static int _seatFrame = -1;

	private static readonly string[] Seats = new string[6] { "self", "escort.1", "escort.2", "escort.3", "escort.4", "self.scav" };

	private static readonly string[] Equipped = new string[Seats.Length];

	private static string PathToFile => Path.Combine(BepInEx.Paths.ConfigPath, "com.gfl2.mainmenuoverhaul.outfits.json");

	internal static string ArtFolder { get; private set; }

	private static object Read(object obj, string key)
	{
		if (obj == null)
		{
			return null;
		}
		Type type = obj.GetType();
		object obj2 = type.GetField(key, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(obj);
		if (obj2 == null)
		{
			PropertyInfo property = type.GetProperty(key, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if ((object)property == null)
			{
				return null;
			}
			obj2 = property.GetValue(obj);
		}
		return obj2;
	}

	private static bool Friendly(string slot)
	{
		switch (slot)
		{
		default:
			if (slot.Length == 8 && slot.StartsWith("escort.", StringComparison.Ordinal) && slot[7] >= '1')
			{
				return slot[7] <= '4';
			}
			goto case null;
		case null:
			return false;
		case "self":
		case "self.scav":
			return true;
		}
	}

	private static bool Person(string key)
	{
		if (!string.IsNullOrEmpty(key) && key.StartsWith("gfl2.", StringComparison.Ordinal) && !key.StartsWith("gfl2.commandermale.", StringComparison.OrdinalIgnoreCase))
		{
			return !key.StartsWith("gfl2.enemy.", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	private static void Warn(string text, Exception ex)
	{
		if (!_failed)
		{
			_failed = true;
			Plugin.Log?.LogWarning("[Bridge] " + text + " " + ex.GetBaseException().Message);
		}
	}

	private static void Load()
	{
		if (_read)
		{
			return;
		}
		_read = true;
		try
		{
			if (!File.Exists(PathToFile))
			{
				return;
			}
			Dictionary<string, string> dictionary = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(PathToFile, Encoding.UTF8));
			if (dictionary == null)
			{
				return;
			}
			foreach (KeyValuePair<string, string> item in dictionary)
			{
				if (Person(item.Key) && item.Value != null && item.Value.Length <= 144 && item.Value.StartsWith(item.Key + ".", StringComparison.Ordinal))
				{
					History[item.Key] = item.Value;
				}
			}
		}
		catch (Exception ex)
		{
			Warn("Could not read the local outfit history.", ex);
		}
	}

	private static void Write()
	{
		string pathToFile = PathToFile;
		string text = pathToFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			Directory.CreateDirectory(BepInEx.Paths.ConfigPath);
			File.WriteAllText(text, JsonConvert.SerializeObject(History, Formatting.Indented), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			if (File.Exists(pathToFile))
			{
				File.Replace(text, pathToFile, null);
			}
			else
			{
				File.Move(text, pathToFile);
			}
		}
		catch (Exception ex)
		{
			Warn("Unable to persist confirmed outfits.", ex);
		}
		finally
		{
			try
			{
				if (File.Exists(text))
				{
					File.Delete(text);
				}
			}
			catch (IOException)
			{
			}
		}
	}

	private static string IdOf(object choice)
	{
		return Read(choice, "Id") as string;
	}

	private static string Owner(object choice)
	{
		return Read(Read(choice, "Character"), "id") as string;
	}

	private static object Find(object catalog, string key, string raw)
	{
		if (catalog == null || string.IsNullOrEmpty(raw) || !raw.StartsWith(key + ".", StringComparison.Ordinal))
		{
			return null;
		}
		MethodInfo method = catalog.GetType().GetMethod("FindNonSelfPlayable", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(string) }, null);
		object obj = ((method != null) ? method.Invoke(catalog, new object[1] { raw }) : (Read(catalog, "choices") as IDictionary)?[raw]);
		if (!(Owner(obj) == key))
		{
			return null;
		}
		return obj;
	}

	private static void ReadSeats()
	{
		if (_seatFrame == Time.frameCount)
		{
			return;
		}
		Array.Clear(Equipped, 0, Equipped.Length);
		_seatFrame = Time.frameCount;
		Equipped[0] = Read(_wardrobe, "ChoiceId") as string;
		object obj = Read(_wardrobe, "Assignments");
		MethodInfo methodInfo = obj?.GetType().GetMethod("GetCustomPool", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(string) }, null);
		if (methodInfo == null)
		{
			return;
		}
		for (int i = 1; i < Seats.Length; i++)
		{
			if (methodInfo.Invoke(obj, new object[1] { Seats[i] }) is string[] array && array.Length != 0)
			{
				Equipped[i] = array[0];
			}
		}
	}

	internal static object Saved(object catalog, string key)
	{
		if (!Person(key))
		{
			return null;
		}
		Load();
		try
		{
			if (History.TryGetValue(key, out var value))
			{
				object obj = Find(catalog, key, value);
				if (obj != null)
				{
					return obj;
				}
			}
			ReadSeats();
			string[] equipped = Equipped;
			foreach (string raw in equipped)
			{
				object obj2 = Find(catalog, key, raw);
				if (obj2 != null)
				{
					return obj2;
				}
			}
		}
		catch (Exception ex)
		{
			Warn("Cannot resolve an existing wardrobe assignment.", ex);
		}
		return null;
	}

	private static bool FriendlyPicker(object page)
	{
		ConfigEntry<bool> cfgEnableOverhaul = Plugin.CfgEnableOverhaul;
		if (cfgEnableOverhaul != null && cfgEnableOverhaul.Value && Friendly(Read(page, "activeSlotKey") as string))
		{
			return string.Equals(Read(page, "screenState")?.ToString(), "L2_CharPicker", StringComparison.Ordinal);
		}
		return false;
	}

	private static void RestoreSelection<T>(object __instance, object __0, ref T __result) where T : class
	{
		try
		{
			if (__result != null && FriendlyPicker(__instance) && Saved(Read(_wardrobe, "catalog"), Read(__0, "id") as string) is T val)
			{
				__result = val;
			}
		}
		catch (Exception ex)
		{
			Warn("Picker keeps its native default.", ex);
		}
	}

	private static void RestoreCard<T>(object __instance, object __0, ref T __1) where T : class
	{
		try
		{
			if (FriendlyPicker(__instance) && Read(Saved(Read(_wardrobe, "catalog"), Read(__0, "id") as string), "Skin") is T val)
			{
				__1 = val;
			}
		}
		catch (Exception ex)
		{
			Warn("Card keeps its current artwork.", ex);
		}
	}

	private static void BeforeCommit(object __instance, string __0, out object __state)
	{
		__state = null;
		ConfigEntry<bool> cfgEnableOverhaul = Plugin.CfgEnableOverhaul;
		if (cfgEnableOverhaul == null || !cfgEnableOverhaul.Value || !Friendly(__0))
		{
			return;
		}
		try
		{
			__state = _equipped.Invoke(__instance, new object[1] { __0 });
		}
		catch (Exception ex)
		{
			Warn("Previous wardrobe selection unavailable.", ex);
		}
	}

	private static void AfterCommit(object __instance, string __0, object __1, object __state)
	{
		ConfigEntry<bool> cfgEnableOverhaul = Plugin.CfgEnableOverhaul;
		if (cfgEnableOverhaul == null || !cfgEnableOverhaul.Value || !Friendly(__0) || __1 == null)
		{
			return;
		}
		try
		{
			_seatFrame = -1;
			object obj = _equipped.Invoke(__instance, new object[1] { __0 });
			bool dirty;
			if (obj != null && !(IdOf(obj) != IdOf(__1)))
			{
				Load();
				dirty = false;
				Remember(__state, replace: false);
				Remember(obj, replace: true);
				if (dirty)
				{
					Write();
				}
			}
			void Remember(object choice, bool replace)
			{
				string text = Owner(choice);
				string text2 = IdOf(choice);
				if (Person(text) && !string.IsNullOrEmpty(text2) && text2.StartsWith(text + ".", StringComparison.Ordinal) && (!History.TryGetValue(text, out var value) || (replace && !(value == text2))))
				{
					History[text] = text2;
					dirty = true;
				}
			}
		}
		catch (Exception ex)
		{
			Warn("Outfit commit could not be read back.", ex);
		}
	}

	internal static void Install(Harmony h)
	{
		if (Chainloader.PluginInfos.TryGetValue("local.gfl2.destroyerappearance", out var value) && (bool)value.Instance)
		{
			_wardrobe = value.Instance;
			ArtFolder = Path.Combine(Path.GetDirectoryName(value.Location), "WardrobeUI");
			Type type = _wardrobe.GetType().Assembly.GetType("Gfl2.Destroyer.WardrobePage");
			MethodInfo methodInfo = type?.GetMethod("ApplyChoiceToSlot", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			_equipped = type?.GetMethod("ResolveCurrentEquippedChoiceForSlot", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			MethodInfo methodInfo2 = type?.GetMethod("FirstVariantChoice", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			MethodInfo methodInfo3 = type?.GetMethod("HeadTexture", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (methodInfo == null || methodInfo.GetParameters().Length != 4 || _equipped == null || methodInfo2 == null || methodInfo2.GetParameters().Length != 2 || !methodInfo2.ReturnType.IsClass)
			{
				throw new MissingMethodException("Wardrobe assignment contract changed");
			}
			h.Patch(methodInfo, new HarmonyMethod(typeof(BridgeOutfits), "BeforeCommit"), new HarmonyMethod(typeof(BridgeOutfits), "AfterCommit"));
			h.Patch(methodInfo2, null, new HarmonyMethod(typeof(BridgeOutfits).GetMethod("RestoreSelection", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).MakeGenericMethod(methodInfo2.ReturnType)));
			if (methodInfo3 != null && methodInfo3.GetParameters().Length == 2 && methodInfo3.GetParameters()[1].ParameterType.IsClass)
			{
				h.Patch(methodInfo3, new HarmonyMethod(typeof(BridgeOutfits).GetMethod("RestoreCard", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).MakeGenericMethod(methodInfo3.GetParameters()[1].ParameterType)));
			}
			Plugin.Log?.LogInfo("[Bridge] Friendly wardrobe commit and per-doll selection connected.");
		}
	}
}
