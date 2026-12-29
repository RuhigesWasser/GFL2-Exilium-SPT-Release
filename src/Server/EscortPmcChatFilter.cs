using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Services.Bot;

namespace Gfl2.CharacterAppearance.Server
{
    [Injectable(TypePriority = 200500)]
    [HarmonyPatch(typeof(PmcChatResponseService))]
    public sealed class EscortPmcChatFilter : IOnLoad
    {
        private const string PatchId = "gfl2.exilium.escort.pmc-chat";
        private readonly ISptLogger<EscortPmcChatFilter> log;
        private static bool installed;

        // Lobby retries and raid preparation can overlap. Keep only IDs, never profiles
        // or equipment. Each server-generated ID is unique to one preparation.
        private const int RecentIdLimit = 4 * 4;
        private static readonly ConcurrentDictionary<MongoId, MongoId[]> Recent = new();

        public EscortPmcChatFilter(ISptLogger<EscortPmcChatFilter> log) => this.log = log;

        public Task OnLoadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The shared demo assembly still targets the 5.0.0 reference floor.
            if (installed || typeof(PmcChatResponseService).Assembly.GetName().Version
                is not { Major: 5, Minor: 0, Build: >= 1 })
                return Task.CompletedTask;

            var harmony = new Harmony(PatchId);
            try
            {
                harmony.PatchAll(typeof(EscortPmcChatFilter));
                installed = true;
                log?.Info("[GFL2-Echelon] Escort PMC chat filter enabled.");
            }
            catch (Exception e)
            {
                harmony.UnpatchSelf();
                log?.Warning($"[GFL2-Echelon] Escort PMC chat filter unavailable: {e.Message}");
            }
            return Task.CompletedTask;
        }

        internal static void Remember(MongoId session, List<EchelonGeneratedMember> members)
        {
            if (!installed || members.Count == 0) return;
            var ids = members.Select(member => new MongoId(member.profileId)).ToArray();
            Recent.AddOrUpdate(session, ids, (_, previous) => ids.Concat(previous).Take(RecentIdLimit).ToArray());
        }

        [HarmonyPrefix, HarmonyPatch(nameof(PmcChatResponseService.SendKillerResponse))]
        private static bool AllowKiller(MongoId __0, Aggressor __2) =>
            __2?.ProfileId is not MongoId id || !Recent.TryGetValue(__0, out var ids) || !ids.Contains(id);

        [HarmonyPrefix, HarmonyPatch(nameof(PmcChatResponseService.SendVictimResponse))]
        private static void FilterVictims(MongoId __0, ref IEnumerable<Victim> __1)
        {
            // SPT has already cleared the bot cache here. Filter only the argument
            // for this call, leaving the raid statistics and all other victims intact.
            if (__1 != null && Recent.TryGetValue(__0, out var ids))
                __1 = __1.Where(v => v?.ProfileId is not MongoId id || !ids.Contains(id));
        }
    }
}
