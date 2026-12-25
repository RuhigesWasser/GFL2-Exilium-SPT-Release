using System;
using System.Reflection;
using BepInEx.Bootstrap;
using EFT;

namespace Gfl2.Destroyer;

internal sealed class MiyakoRelations
{
	private const string Guid = "top.himesamanoyume.miyakocarryservice";

	private readonly Action<string> warn;

	private readonly MethodInfo get;

	private readonly Type type;

	private Func<MongoID, bool> isMember;

	private Func<MongoID, bool> isLead;

	private Func<MongoID, MongoID, bool> ours;

	private Func<MongoID, bool, int> index;

	private bool failed;

	internal MiyakoRelations(Action<string> warn)
	{
		this.warn = warn;
		if (!Chainloader.PluginInfos.TryGetValue("top.himesamanoyume.miyakocarryservice", out var value) || value.Instance == null)
		{
			return;
		}
		try
		{
			Assembly assembly = value.Instance.GetType().Assembly;
			this.type = assembly.GetType("MiyakoCarryService.Client.Mgrs.McsMgr", throwOnError: true);
			Type type = assembly.GetType("MiyakoCarryService.Client.Api.McsMgrApi", throwOnError: true);
			get = type.GetMethod("GetMgr", BindingFlags.Static | BindingFlags.Public).MakeGenericMethod(this.type);
		}
		catch (Exception e)
		{
			Unavailable(e);
		}
	}

	internal void Reset()
	{
		isMember = null;
		isLead = null;
		ours = null;
		index = null;
	}

	internal void Refresh()
	{
		if (get == null || failed || isMember != null)
		{
			return;
		}
		try
		{
			object obj = get.Invoke(null, null);
			if (obj != null)
			{
				isLead = (Func<MongoID, bool>)Delegate.CreateDelegate(typeof(Func<MongoID, bool>), obj, type.GetMethod("IsMcsLeadPlayer"));
				ours = (Func<MongoID, MongoID, bool>)Delegate.CreateDelegate(typeof(Func<MongoID, MongoID, bool>), obj, type.GetMethod("IsMyMcsBotPlayer"));
				index = (Func<MongoID, bool, int>)Delegate.CreateDelegate(typeof(Func<MongoID, bool, int>), obj, type.GetMethod("GetMcsBotPlayerIndex"));
				isMember = (Func<MongoID, bool>)Delegate.CreateDelegate(typeof(Func<MongoID, bool>), obj, type.GetMethod("IsMcsBotPlayer"));
			}
		}
		catch (TargetInvocationException)
		{
		}
		catch (Exception e)
		{
			Unavailable(e);
		}
	}

	private void Unavailable(Exception e)
	{
		failed = true;
		Reset();
		warn("Miyako appearance API: " + e.GetBaseException().Message);
	}

	internal MiyakoMember Relation(string main, string bot, out int seat)
	{
		seat = 0;
		if (isMember == null || bot.Length != 24 || main == null || main.Length != 24)
		{
			return MiyakoMember.Unknown;
		}
		for (int i = 0; i < 24; i++)
		{
			if (!Uri.IsHexDigit(main[i]) || !Uri.IsHexDigit(bot[i]))
			{
				return MiyakoMember.Unknown;
			}
		}
		MongoID mongoID = bot;
		if (!isMember(mongoID))
		{
			return MiyakoMember.Unknown;
		}
		MongoID mongoID2 = main;
		if (!isLead(mongoID2) || !ours(mongoID2, mongoID))
		{
			return MiyakoMember.Other;
		}
		int num = index(mongoID, arg2: false);
		if (num >= 5)
		{
			seat = num - 4;
		}
		return MiyakoMember.Ours;
	}
}
