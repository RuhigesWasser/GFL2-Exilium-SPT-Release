using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using Comfort.Common;
using EFT;
using EFT.NextObservedPlayer;

namespace Gfl2.Destroyer
{
    // Tracks raid actors cleanly for modular assignment resolution:
    // - Escorts map strictly to escort.1..escort.4 (explicit per-slot 69-doll or vanilla; zero parent inheritance).
    // - Enemies map strictly to their exact role.<WildSpawnType> (3 states: Default / Custom / Original).
    internal sealed class WardrobeActors
    {
        private sealed class Actor
        {
            internal string Target;
            internal string Nickname;
            internal string ProfileId;
            internal bool IsFriendly;
            internal bool IsEscort;
            internal bool AllyFromBotGroup;
            internal int ServiceSeat;
            internal WildSpawnType? Role;
        }

        private readonly WardrobeAssignments rules;
        private readonly AppearanceSync sync;
        private readonly Action<string> warn;
        private readonly Dictionary<string, Actor> byId = new Dictionary<string, Actor>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> equipment = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly EscortSlotMap seats = new EscortSlotMap();
        private readonly List<EscortSeatRequest> activeEscorts = new List<EscortSeatRequest>();
        private readonly MiyakoRelations miyako;
        private GameWorld world;
        private string localProfile, localEquipment;
        private bool errorReported;

        internal WardrobeActors(WardrobeAssignments rules, AppearanceSync sync, Action<string> warn)
        {
            this.rules = rules;
            this.sync = sync;
            this.warn = warn;
            miyako = new MiyakoRelations(warn);
        }

        internal void Refresh(GameWorld current)
        {
            if (!Gfl2Ref.Same(world, current))
            {
                byId.Clear();
                equipment.Clear();
                seats.Clear();
                activeEscorts.Clear();
                miyako.Reset();
                world = current;
                errorReported = false;
                localProfile = null;
                localEquipment = null;
            }
            var main = current == null ? null : current.MainPlayer;
            if (main != null)
            {
                localProfile = main.ProfileId;
                var gear = main.PlayerBody?.Equipment;
                if (gear != null) localEquipment = gear.Id.ToString();
            }
            if (!rules.Active || current == null || current.MainPlayer == null) return;
            miyako.Refresh();
            var players = current.RegisteredPlayers;
            if (players == null) return;
            activeEscorts.Clear();
            for (int i = 0; i < players.Count; i++) Observe(players[i], current.MainPlayer);
            ApplyEscortSeats();
        }

        private void ApplyEscortSeats()
        {
            seats.Update(activeEscorts);
            foreach (var item in activeEscorts)
            {
                int slot = seats.Get(item.Id);
                if (byId.TryGetValue(item.Id, out var rec))
                    rec.Target = slot > 0 && slot <= WardrobeAssignments.EscortSeats ? "escort." + slot : null;
            }
        }

        internal void ObserveImmediate(IPlayer player, GameWorld current)
        {
            if (player == null || current == null) return;
            if (!Gfl2Ref.Same(world, current))
            {
                byId.Clear();
                equipment.Clear();
                seats.Clear();
                activeEscorts.Clear();
                miyako.Reset();
                world = current;
                errorReported = false;
                localProfile = null;
                localEquipment = null;
            }
            var main = current.MainPlayer;
            if (main != null)
            {
                localProfile = main.ProfileId;
                var gear = main.PlayerBody?.Equipment;
                if (gear != null) localEquipment = gear.Id.ToString();
            }
            if (!rules.Active || main == null || Gfl2Ref.Same(player, main)) return;
            miyako.Refresh();
            // This callback observes one actor, not a new roster. Keep other
            // members' reservations until the next full RegisteredPlayers scan.
            if (Observe(player, main, true)) ApplyEscortSeats();
        }

        internal bool TryResolveWithFallback(PlayerBody body, string profile, string gearId, EPlayerSide side, out string selection)
        {
            if (TryResolve(profile, gearId, out selection)) return true;
            if (!rules.Active) return false;
            var current = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (current != null && current.MainPlayer != null && body != null)
            {
                IPlayer actor = body.GetComponentInParent<Player>();
                if (actor == null) actor = body.GetComponentInParent<ObservedPlayerView>();
                if (actor != null && !Gfl2Ref.Same(actor, current.MainPlayer))
                {
                    ObserveImmediate(actor, current);
                    if (TryResolve(profile ?? actor.ProfileId, gearId, out selection)) return true;
                }
            }
            // During early async PlayerBody.Init before BotOwner/RegisteredPlayers completes,
            // fall back immediately to known enemy role/side so zero frames of vanilla gear flash!
            if (!string.IsNullOrEmpty(profile) && !IsLocal(profile, gearId))
            {
                if (EchelonRuntime.TryGetEscortSeat(profile, gearId, out int earlySeat) && earlySeat > 0 && earlySeat <= WardrobeAssignments.EscortSeats)
                    return rules.TryResolveActor("escort." + earlySeat, profile, out selection);
                if (sync?.FindEscort(profile, gearId) != null) return false;
                WildSpawnType? role = AppearanceLifecycle.KnownRole(profile);
                if (role.HasValue || side == EPlayerSide.Savage || side == EPlayerSide.Usec || side == EPlayerSide.Bear)
                {
                    string target = ClassifyEnemyTarget(side, role, null, null);
                    if (!string.IsNullOrEmpty(target))
                        return rules.TryResolveActor(target, profile, out selection);
                }
            }
            return false;
        }

        private bool ForgetReservation(string id)
        {
            bool removed = false;
            for (int i = activeEscorts.Count - 1; i >= 0; i--)
            {
                if (activeEscorts[i].Id != id) continue;
                activeEscorts.RemoveAt(i);
                removed = true;
            }
            return removed;
        }

        private bool Observe(IPlayer player, Player main, bool incremental = false)
        {
            if (player == null || Gfl2Ref.Same(player, main)) return false;
            string id = null;
            try
            {
                id = player.ProfileId;
                if (string.IsNullOrEmpty(id) || id == main.ProfileId) return false;
                if (byId.ContainsKey(id) && player.HealthController != null && !player.HealthController.IsAlive) return false;
                int seat;
                var member = miyako.Relation(main.ProfileId, id, out seat);
                var gear = player.PlayerBody?.Equipment;
                string gearId = gear?.Id.ToString();
                bool isBuiltInEchelon = EchelonRuntime.TryGetEscortSeat(id, gearId, out int echelonSeat);
                if (seat <= 0 && isBuiltInEchelon && echelonSeat > 0) seat = echelonSeat;
                var registeredEscort = sync?.FindEscort(id, gearId);
                if (seat <= 0 && registeredEscort != null && registeredEscort.seat > 0) seat = registeredEscort.seat;

                var ai = player.AIData?.BotOwner;
                bool isAiActor = player.IsAI || ai != null;
                if (member == MiyakoMember.Unknown && !isBuiltInEchelon && registeredEscort == null && !isAiActor)
                {
                    byId.Remove(id);
                    return incremental && ForgetReservation(id);
                }

                string nick = player.Profile?.Nickname;
                string remoteVoice = null;
                if (Gfl2Cast.Is<ObservedPlayerView>(player, out var remote))
                {
                    if (nick == null) nick = remote.NickName;
                    remoteVoice = remote.Voice;
                }
                if (nick == null && registeredEscort != null) nick = registeredEscort.nickname;

                bool coOpSquadEscort = ai == null && isAiActor && !string.IsNullOrEmpty(main.GroupId) && player.GroupId == main.GroupId;
                // A local bot can have a group before it receives its BotOwner.
                // Only remote AI needs the ownerless co-op fallback.
                coOpSquadEscort = coOpSquadEscort && remote != null && member == MiyakoMember.Unknown;
                WildSpawnType? role = player.Profile?.Info?.Settings?.Role;
                var birthRole = AppearanceLifecycle.KnownRole(id);
                if (birthRole.HasValue && birthRole.Value != WildSpawnType.assault && (!role.HasValue || role.Value == WildSpawnType.assault))
                    role = birthRole;
                else if (role.HasValue && role.Value != WildSpawnType.assault && !string.IsNullOrEmpty(id))
                    AppearanceLifecycle.RememberRoleId(id, role.Value);

                string target = null;
                bool isFriendly = false;
                bool isEscort = false;
                bool allyFromBotGroup = false;

                if (isBuiltInEchelon || member == MiyakoMember.Ours || registeredEscort != null || coOpSquadEscort || (member == MiyakoMember.Unknown && IsEscort(ai, main)))
                {
                    isEscort = true;
                    isFriendly = true;
                    if (seat > 0 && seat <= WardrobeAssignments.EscortSeats)
                        target = "escort." + seat;
                }
                else if (member == MiyakoMember.Other
                    || (ai == null && !string.IsNullOrEmpty(main.GroupId) && player.GroupId == main.GroupId)
                    )
                {
                    isFriendly = true;
                    target = null; // Unassigned allies keep their own appearance.
                }
                else
                {
                    var g = ai?.BotsGroup;
                    bool explicitEnemy = g != null && g.Enemies.ContainsKey(main);
                    if (g != null && !explicitEnemy && (g.IsAlly(main) || Gfl2Ref.Same(main.BotsGroup, g)))
                    {
                        isFriendly = true;
                        allyFromBotGroup = !Gfl2Ref.Same(main.BotsGroup, g);
                        target = null;
                    }
                    else
                    {
                        target = ClassifyEnemyTarget(player.Side, role, remoteVoice, nick);
                    }
                }

                if (!byId.TryGetValue(id, out var record))
                {
                    record = new Actor();
                    byId.Add(id, record);
                }
                record.Target = target;
                record.Nickname = nick;
                record.ProfileId = id;
                record.IsFriendly = isFriendly;
                record.IsEscort = isEscort;
                record.AllyFromBotGroup = allyFromBotGroup;
                record.Role = role;
                if (gearId != null) equipment[gearId] = id;
                // A transient failure reading an IL2CPP player must not release its seat.
                record.ServiceSeat = seat;
                bool removed = incremental && ForgetReservation(id);
                if (isEscort) activeEscorts.Add(new EscortSeatRequest(id, seat));
                if (removed) return true;
                return isEscort;
            }
            catch (Exception ex)
            {
                // A full refresh rebuilds the list. Keep only previously assigned
                // members that are still in RegisteredPlayers and failed a read.
                if (!incremental && !string.IsNullOrEmpty(id) && seats.Get(id) > 0 &&
                    byId.TryGetValue(id, out var previous) && previous.IsEscort)
                    activeEscorts.Add(new EscortSeatRequest(id, previous.ServiceSeat));
                if (!errorReported)
                {
                    warn("Actor appearance observation: " + ex.GetBaseException().Message);
                    errorReported = true;
                }
                return false;
            }
        }

        private static bool IsEscort(BotOwner bot, Player main)
        {
            return bot != null && (bot.BotFollower?.BossToFollow?.IsMe(main) == true ||
                bot.PlayerFollowData?.IsFollower(main) == true || main.AIData?.AIBossPlayer?.Followers?.Contains(bot) == true
                );
        }

        internal bool KnownAI(string profile) { return profile != null && byId.ContainsKey(profile); }

        internal bool IsFriendly(string profile, string gearId, Player player)
        {
            if (!Singleton<GameWorld>.Instantiated || !Gfl2Ref.Same(world, Singleton<GameWorld>.Instance)) return false;
            Actor actor = null;
            if (!string.IsNullOrEmpty(profile)) byId.TryGetValue(profile, out actor);
            if (actor == null && string.IsNullOrEmpty(profile) && !string.IsNullOrEmpty(gearId) && equipment.TryGetValue(gearId, out var alias))
                byId.TryGetValue(alias, out actor);
            // A native alliance can end between two appearance refreshes. Never
            // let that snapshot consume the first hostility or damage event.
            // Explicit escort, co-op and Miyako identities never take this path.
            if (actor?.AllyFromBotGroup == true && !ReferenceEquals(player, null))
            {
                try
                {
                    if (player == null || !player.IsAI || player.ProfileId != actor.ProfileId) return true;
                    var main = world.MainPlayer;
                    var bot = player.AIData?.BotOwner;
                    var group = bot?.BotsGroup;
                    if (main != null && group != null && !Gfl2Ref.Same(main.BotsGroup, group) &&
                        !Gfl2Ref.Same(EchelonRuntime.AlliedBotsGroup, group) &&
                        (string.IsNullOrEmpty(main.GroupId) || player.GroupId != main.GroupId) &&
                        group.IsEnemy(main) && !IsEscort(bot, main))
                        return false;
                }
                catch { } // Keep protection if the native group is being torn down.
            }
            return actor != null && actor.IsFriendly;
        }

        internal bool IsEscort(string profile, string gearId)
        {
            if (!Singleton<GameWorld>.Instantiated || !Gfl2Ref.Same(world, Singleton<GameWorld>.Instance)) return false;
            Actor actor = null;
            if (!string.IsNullOrEmpty(profile)) byId.TryGetValue(profile, out actor);
            if (actor == null && string.IsNullOrEmpty(profile) && !string.IsNullOrEmpty(gearId) && equipment.TryGetValue(gearId, out var alias))
                byId.TryGetValue(alias, out actor);
            return actor != null && actor.IsEscort;
        }

        internal WildSpawnType? KnownActorRole(string profile, string gearId)
        {
            if (Singleton<GameWorld>.Instantiated && Gfl2Ref.Same(world, Singleton<GameWorld>.Instance))
            {
                Actor actor = null;
                if (!string.IsNullOrEmpty(profile)) byId.TryGetValue(profile, out actor);
                if (actor == null && string.IsNullOrEmpty(profile) && !string.IsNullOrEmpty(gearId) && equipment.TryGetValue(gearId, out var alias))
                    byId.TryGetValue(alias, out actor);
                if (actor != null && actor.Role.HasValue) return actor.Role;
            }
            return AppearanceLifecycle.KnownRole(profile);
        }

        internal bool IsLocal(string profile, string gear)
        {
            if (!Singleton<GameWorld>.Instantiated || !Gfl2Ref.Same(world, Singleton<GameWorld>.Instance)) return false;
            return !string.IsNullOrEmpty(profile) ? profile == localProfile : !string.IsNullOrEmpty(gear) && gear == localEquipment;
        }

        internal string ClassifyEnemyTarget(EPlayerSide side, WildSpawnType? role, string remoteVoice = null, string nickname = null)
        {
            if (!string.IsNullOrEmpty(remoteVoice))
            {
                string rv = remoteVoice.ToLowerInvariant();
                if (rv.Contains("69c68f1a8f75eda7610edac4") || rv.Contains("bosswedge"))
                    return rules.NamedRole("bossWedge") ?? "role.blackdivboss";
                if (rv.Contains("6899fcdea469e729c40cbbde") || rv.Contains("6899fff4c17f776ecb07fafd") || rv.Contains("blackdiv"))
                    return rules.NamedRole("blackdiv") ?? "role.assault";
            }
            if (!string.IsNullOrEmpty(nickname))
            {
                string nl = nickname.ToLowerInvariant();
                if (nl == "wedge")
                    return rules.NamedRole("bossWedge") ?? "role.blackdivboss";
                if (nl.Contains("black div") || nl.Contains("blackdiv"))
                    return rules.NamedRole("blackdiv") ?? "role.assault";
                if (nl.StartsWith("untar ") || nl.Contains("[untar]"))
                    return rules.NamedRole("followeruntar") ?? "role.untar";
                if (nl.StartsWith("ruaf ") || nl.Contains("[ruaf]"))
                    return rules.NamedRole("ruaf") ?? "role.pmcBEAR";
            }
            if (role.HasValue)
            {
                string exact = rules.NamedRole(role.Value.ToString()) ?? rules.NamedRole(((int)role.Value).ToString());
                if (exact != null) return exact;
                switch (role.Value)
                {
                    case WildSpawnType.pmcUSEC: return "role.pmcUSEC";
                    case WildSpawnType.pmcBEAR: return "role.pmcBEAR";
                    case WildSpawnType.assault:
                    case WildSpawnType.cursedAssault:
                    case WildSpawnType.assaultGroup:
                    case WildSpawnType.marksman: return "role.assault";
                }
            }
            if (side == EPlayerSide.Usec) return "role.pmcUSEC";
            if (side == EPlayerSide.Bear) return "role.pmcBEAR";
            return "role.assault";
        }

        internal bool TryResolve(string profile, string gearId, out string selection)
        {
            selection = null;
            if (!rules.Active || !Singleton<GameWorld>.Instantiated || !Gfl2Ref.Same(world, Singleton<GameWorld>.Instance)) return false;
            Actor actor = null;
            if (!string.IsNullOrEmpty(profile)) byId.TryGetValue(profile, out actor);
            if (actor == null && string.IsNullOrEmpty(profile) && !string.IsNullOrEmpty(gearId) && equipment.TryGetValue(gearId, out var alias))
                byId.TryGetValue(alias, out actor);
            if (actor == null) return false;
            if (string.IsNullOrEmpty(actor.Target)) return actor.IsFriendly; // Friendly with no slot stays vanilla
            return rules.TryResolveActor(actor.Target, actor.ProfileId ?? profile, out selection);
        }

        internal bool HasActiveMcsEscorts(string mainProfileId, HashSet<int> occupiedSeats)
        {
            if (string.IsNullOrEmpty(mainProfileId)) return false;
            miyako.Refresh();
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (gw?.RegisteredPlayers == null) return false;
            bool any = false;
            for (int i = 0; i < gw.RegisteredPlayers.Count; i++)
            {
                var p = gw.RegisteredPlayers[i];
                if (p == null || string.IsNullOrEmpty(p.ProfileId) || p.ProfileId == mainProfileId) continue;
                if (EchelonRuntime.IsEchelonProfile(p.ProfileId)) continue;
                if (miyako.Relation(mainProfileId, p.ProfileId, out int s) == MiyakoMember.Ours)
                {
                    any = true;
                    if (s > 0 && occupiedSeats != null) occupiedSeats.Add(s);
                }
            }
            return any;
        }
    }

    internal enum MiyakoMember { Unknown, Ours, Other }
    internal sealed class MiyakoRelations
    {
        private const string Guid = "top.himesamanoyume.miyakocarryservice";
        private readonly Action<string> warn;
        private readonly MethodInfo get;
        private readonly Type type;
        private Func<MongoID, bool> isMember, isLead;
        private Func<MongoID, MongoID, bool> ours;
        private Func<MongoID, bool, int> index;
        private bool failed;

        internal MiyakoRelations(Action<string> warn)
        {
            this.warn = warn;
            if (!Chainloader.PluginInfos.TryGetValue(Guid, out var info) || info.Instance == null) return;
            try
            {
                var assembly = info.Instance.GetType().Assembly;
                type = assembly.GetType("MiyakoCarryService.Client.Mgrs.McsMgr", true);
                var api = assembly.GetType("MiyakoCarryService.Client.Api.McsMgrApi", true);
                get = api.GetMethod("GetMgr", BindingFlags.Static | BindingFlags.Public).MakeGenericMethod(type);
            }
            catch (Exception e) { Unavailable(e); }
        }

        internal void Reset() { isMember = null; isLead = null; ours = null; index = null; }

        internal void Refresh()
        {
            if (get == null || failed || isMember != null) return;
            try
            {
                var manager = get.Invoke(null, null);
                if (manager == null) return;
                isLead = (Func<MongoID, bool>)Delegate.CreateDelegate(typeof(Func<MongoID, bool>), manager, type.GetMethod("IsMcsLeadPlayer"));
                ours = (Func<MongoID, MongoID, bool>)Delegate.CreateDelegate(typeof(Func<MongoID, MongoID, bool>), manager, type.GetMethod("IsMyMcsBotPlayer"));
                index = (Func<MongoID, bool, int>)Delegate.CreateDelegate(typeof(Func<MongoID, bool, int>), manager, type.GetMethod("GetMcsBotPlayerIndex"));
                isMember = (Func<MongoID, bool>)Delegate.CreateDelegate(typeof(Func<MongoID, bool>), manager, type.GetMethod("IsMcsBotPlayer"));
            }
            catch (TargetInvocationException) { }
            catch (Exception e) { Unavailable(e); }
        }

        private void Unavailable(Exception e) { failed = true; Reset(); warn("Miyako appearance API: " + e.GetBaseException().Message); }

        internal MiyakoMember Relation(string main, string bot, out int seat)
        {
            seat = 0;
            if (isMember == null || bot.Length != 24 || main == null || main.Length != 24) return MiyakoMember.Unknown;
            for (int i = 0; i < 24; i++) if (!Uri.IsHexDigit(main[i]) || !Uri.IsHexDigit(bot[i])) return MiyakoMember.Unknown;
            MongoID member = bot;
            if (!isMember(member)) return MiyakoMember.Unknown;
            MongoID leader = main;
            if (!isLead(leader) || !ours(leader, member)) return MiyakoMember.Other;
            int callsign = index(member, false);
            if (callsign >= 5) seat = callsign - 4;
            return MiyakoMember.Ours;
        }
    }
}
