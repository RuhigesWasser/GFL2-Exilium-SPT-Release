using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using Gfl2.Destroyer.Rendering;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.Destroyer;

internal static class EchelonSettings
{
	private static readonly object Gate = new object();

	private static string configPath;

	private static EchelonConfigFile data;

	private static readonly Dictionary<string, (string Gun, string ClassKey)> SignatureDisplayMap = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
	{
		["clukay"] = ("HK 416A5 满改突击", "ar"),
		["groza"] = ("OTs-14 / AS VAL 特战", "ar"),
		["ots14"] = ("OTs-14 / AS VAL 特战", "ar"),
		["tololo"] = ("AK-12 战术步枪", "ar"),
		["qiongjiu"] = ("Mk47 重火突击", "ar"),
		["daiyan"] = ("SIG MCX 突击步枪", "ar"),
		["jiangyu"] = ("SIG MCX 突击步枪", "ar"),
		["centaureissi"] = ("HK G36 制式步枪", "ar"),
		["mishty"] = ("HK G36 突击步枪", "ar"),
		["mechty"] = ("HK G36 突击步枪", "ar"),
		["sharkry"] = ("DT MDR 5.56 步枪", "ar"),
		["andoris"] = ("HK G36K 防卫步枪", "ar"),
		["biyoca"] = ("HK G36 机动步枪", "ar"),
		["belka"] = ("HK G36 机动步枪", "ar"),
		["soppo"] = ("M4A1 SOPMOD II", "ar"),
		["robella"] = ("HK MP5 / M4A1", "smg"),
		["alva"] = ("AK-12 战术突击", "ar"),
		["yoohee"] = ("M4A1 精确突击", "ar"),
		["sakura"] = ("M4A1 制式步枪", "ar"),
		["loreley"] = ("HK 416A5 战术步枪", "ar"),
		["asteria"] = ("SIG MCX 战术步枪", "ar"),
		["faelynn"] = ("DT MDR 战术步枪", "ar"),
		["mityl"] = ("AK-12 制式步枪", "ar"),
		["eagletta"] = ("HK 416A5 突击步枪", "ar"),
		["cecilia"] = ("HK G36 战术步枪", "ar"),
		["agent"] = ("HK 416A5 特勤步枪", "ar"),
		["leva"] = ("UMP-45 战术冲锋枪", "smg"),
		["lenna"] = ("UMP / MP5 冲锋枪", "smg"),
		["lene"] = ("UMP / MP7A1 冲锋枪", "smg"),
		["suomi"] = ("PPSh-41 弹鼓冲锋枪", "smg"),
		["papasha"] = ("PPSh-41 弹鼓冲锋枪", "smg"),
		["vector"] = ("KRISS Vector .45", "smg"),
		["cheeta"] = ("HK MP5 / MP7A1", "smg"),
		["peri"] = ("HK MP5 压制冲锋枪", "smg"),
		["zhaohui"] = ("SIG MPX 战术冲锋枪", "smg"),
		["harpsy"] = ("HK MP7A1 高速冲锋", "smg"),
		["ullrid"] = ("HK MP7A1 突袭配装", "bld"),
		["charolic"] = ("AK-105 突袭步枪", "bld"),
		["krolik"] = ("AK-105 突袭步枪", "bld"),
		["colphne"] = ("HK MP7A1 支援自卫", "hg"),
		["colphnedoppelgaenger"] = ("MP7A1 特勤配装", "smg"),
		["ksenia"] = ("PP-19-01 勇士冲锋", "hg"),
		["nagant"] = ("PP-19-01 警务配装", "hg"),
		["faye"] = ("HK MP7A1 近战配装", "hg"),
		["welrod"] = ("AS VAL 消音特勤", "hg"),
		["florence"] = ("FN P90 高容冲锋枪", "hg"),
		["basti"] = ("FN P90 战术冲锋枪", "smg"),
		["phaetusa"] = ("MP7A1 机动配装", "bld"),
		["macqiato"] = ("SR-25 精确射手步枪", "rf"),
		["makiatto"] = ("SR-25 精确射手步枪", "rf"),
		["springfield"] = ("M1A 精确射手步枪", "rf"),
		["mosinnagant"] = ("莫辛纳甘 狙击步枪", "rf"),
		["mosin"] = ("莫辛纳甘 狙击步枪", "rf"),
		["nemesis"] = ("SR-25 重型狙击配装", "rf"),
		["nemesisgnosis"] = ("SR-25 重型狙击配装", "rf"),
		["dusevnyj"] = ("SVDS 狙击步枪", "rf"),
		["nikketa"] = ("VSS 微声狙击步枪", "rf"),
		["cheyanne"] = ("M700 栓动狙击步枪", "rf"),
		["liushih"] = ("SVDS 精确步枪", "rf"),
		["sextans"] = ("MP7A1 机动配装", "bld"),
		["igla"] = ("MP7A1 机动配装", "bld"),
		["voymastina"] = ("RPD 重装压制机枪", "mg"),
		["peritya"] = ("RPD 重型班用机枪", "mg"),
		["littara"] = ("RPK-16 轻机枪", "mg"),
		["lewis"] = ("RPD 弹鼓重机枪", "mg"),
		["balthilde"] = ("RPK-16 压制机枪", "mg"),
		["destroyer"] = ("RPD 重火力配装", "mg"),
		["sabrina"] = ("Saiga-12K 防卫霰弹", "sg"),
		["lotta"] = ("Saiga-12K 破门霰弹", "sg"),
		["vepley"] = ("Saiga-12K 突击霰弹", "sg"),
		["qiuhua"] = ("Saiga-12K 近战霰弹", "sg"),
		["lind"] = ("Saiga-12K 连发霰弹", "sg"),
		["helen"] = ("M590A1 重装霰弹枪", "sg"),
		["koleda"] = ("Saiga-12K 重锤霰弹", "sg")
	};

	internal static EchelonConfigFile Current
	{
		get
		{
			EnsureLoaded();
			return data;
		}
	}

	internal static (string GunLabel, string ClassIconKey) DescribeDollSignature(string dollIdOrCharId)
	{
		if (string.IsNullOrEmpty(dollIdOrCharId))
		{
			return (GunLabel: "制式突击配装", ClassIconKey: "icon_wpn_ar");
		}
		string[] array = dollIdOrCharId.Split('.');
		string key = ((array.Length >= 2 && string.Equals(array[0], "gfl2", StringComparison.OrdinalIgnoreCase)) ? array[1] : array[0]);
		if (SignatureDisplayMap.TryGetValue(key, out (string, string) value))
		{
			return (GunLabel: value.Item1, ClassIconKey: "icon_wpn_" + value.Item2);
		}
		return (GunLabel: "烙印专属满改武器", ClassIconKey: "icon_wpn_ar");
	}

	internal static void EnsureLoaded()
	{
		bool flag = false;
		lock (Gate)
		{
			if (data != null)
			{
				return;
			}
			try
			{
				configPath = Path.Combine(BepInEx.Paths.ConfigPath, "local.gfl2.echelon.json");
				if (File.Exists(configPath))
				{
					var json = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(configPath));
                    var tier = json.GetValue("DemoTier", StringComparison.OrdinalIgnoreCase);
                    if (tier != null && (tier.Type != Newtonsoft.Json.Linq.JTokenType.Integer || tier.ToString() != "5"))
                        tier.Replace(new Newtonsoft.Json.Linq.JValue(3));
                    EchelonConfigFile echelonConfigFile = json.ToObject<EchelonConfigFile>();
					if (echelonConfigFile != null)
					{
						if (echelonConfigFile.Version < 3)
						{
							echelonConfigFile.Version = 3;
							echelonConfigFile.MasterEnabled = true;
							if (echelonConfigFile.Slots != null)
							{
								for (int i = 0; i < echelonConfigFile.Slots.Length; i++)
								{
									if (echelonConfigFile.Slots[i] != null)
									{
										echelonConfigFile.Slots[i].DeployEnabled = true;
									}
								}
							}
							flag = true;
						}
						data = echelonConfigFile;
					}
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[GFL2-Echelon] Failed reading echelon config, using defaults: " + ex.Message);
			}
			if (data == null)
			{
				data = new EchelonConfigFile();
			}
			if (data.Slots == null || data.Slots.Length != 4 || Array.IndexOf(data.Slots, null) >= 0)
			{
				EchelonSlotConfig[] array = new EchelonSlotConfig[4];
				for (int j = 0; j < array.Length; j++)
				{
					array[j] = ((data.Slots != null && j < data.Slots.Length && data.Slots[j] != null) ? data.Slots[j] : new EchelonSlotConfig { DeployEnabled = false });
				}
				data.Slots = array;
			}
		}
		if (flag)
		{
			Save();
		}
	}

	internal static EchelonSlotConfig GetSlot(int seatOneBased)
	{
		EnsureLoaded();
		int num = Mathf.Clamp(seatOneBased - 1, 0, 3);
		return data.Slots[num];
	}

	internal static void Save()
	{
		lock (Gate)
		{
			if (data == null)
			{
				return;
			}
			try
			{
				if (string.IsNullOrEmpty(configPath))
				{
					configPath = Path.Combine(BepInEx.Paths.ConfigPath, "local.gfl2.echelon.json");
				}
				string text = configPath + ".tmp";
				File.WriteAllText(text, JsonConvert.SerializeObject(data, Formatting.Indented));
				if (File.Exists(configPath))
				{
					File.Delete(configPath);
				}
				File.Move(text, configPath);
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[GFL2-Echelon] Failed saving echelon config: " + ex.Message);
			}
		}
	}
}
