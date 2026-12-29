using System;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class EchelonResponseMetrics
    {
        static partial void ObserveRifleInstall(Harmony harmony) => RifleObservation.Install(harmony);
        static partial void ObserveRifleParent(EchelonMemberState member, Shot shot) => RifleObservation.OnParent(member,shot);
        static partial void ObserveRifleImpact(EchelonMemberState member, Player victim, ShotId id, DamageInfo info) =>
            RifleObservation.OnImpact(member,victim,id,info);
        static partial void ObserveRiflePump(bool end) => RifleObservation.Pump(end);
    }

    internal static partial class EchelonContactStats
    {
        static partial void ObserveRifleRequest(EchelonMemberState member, string stage) => RifleObservation.OnRequest(member,stage);
    }

    // Main-thread RF diagnostics only. GFL2_RF_OBSERVE=0 or GFL2_RESPONSE_TRACE=0 disables them.
    // No writes to any AI, weapon, target or existing counter.
    internal static class RifleObservation
    {
        private static RifleLedger[] seats;
        private static EchelonMemberState[] owners;
        private static int[] levels;
        private static string[] names;
        private static TriggerTimes[] triggers;
        // Sample the original clock *before* calling Shoot(). Its value after
        // EndShoot or the native callback is not the pre-request deadline.
        private struct TriggerTimes
        {
            private int pending, frame, windows, early, equal, ready, unknown, acceptedEarly, missing;
            private float lastDeadline;
            internal void Read(EchelonMemberState m,string kind)
            {
                if(kind=="request")
                {
                    if(pending!=0) ++missing;
                    frame=Time.frameCount;
                    pending=4;
                    var trigger=m.BotOwner?.ShootData;
                    if(trigger==null) return;
                    float now=Time.time, deadline=trigger.nextFingerDownCan;
                    if(float.IsNaN(deadline) || float.IsInfinity(deadline)) return;
                    pending=deadline>now ? 1 : deadline==now ? 2 : 3;
                    if(pending==1 && deadline!=lastDeadline) { ++windows; lastDeadline=deadline; }
                    return;
                }
                int state=frame==Time.frameCount ? pending : 0;
                pending=0;
                if(state==0) ++missing;
                if(kind=="accepted"){ if(state==1) ++acceptedEarly; return; }
                if(state==1) ++early;
                else if(state==2) ++equal;
                else if(state==3) ++ready;
                else ++unknown;
            }
            internal string Summary() => " rejectBefore/at/after/unknown="+early+"/"+equal+"/"+ready+"/"+unknown+
                " futureDeadlines="+windows+" acceptedBefore="+acceptedEarly+" unpaired="+(missing+(pending==0?0:1));
        }
        private static bool installed;
        private static int owner, samples, hookErrors;
        private static float nextSample;
        private static bool Live => installed && Environment.CurrentManagedThreadId == owner;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var rfEnv = Environment.GetEnvironmentVariable("GFL2_RF_OBSERVE");
                var traceEnv = Environment.GetEnvironmentVariable("GFL2_RESPONSE_TRACE");
                if (installed || rfEnv == "0" || !(rfEnv == "1" || traceEnv == "1" || traceEnv == "summary")) return;
                var method=AccessTools.DeclaredMethod(typeof(Player.FirearmController),"InitiateShot",
                    new Type[]{typeof(IWeapon),typeof(Ammo),typeof(Vector3),typeof(Vector3),typeof(Vector3),typeof(int),typeof(float)});
                if(method==null) throw new MissingMethodException();
                harmony.Patch(method,postfix:new HarmonyMethod(typeof(RifleObservation),nameof(AfterInitiate)));
                seats=new RifleLedger[4];
                owners=new EchelonMemberState[4];
                levels=new int[4];
                names=new string[4];
                triggers=new TriggerTimes[4];
                owner=Environment.CurrentManagedThreadId;
                installed=true;
            }
            catch { try { Rendering.Plugin.Log?.LogWarning("[Escort rifle] InitiateShot unavailable. RF counters disabled."); } catch {} }
        }

        private static RifleLedger Seat(EchelonMemberState m)
        {
            if(m==null || m.Seat<1 || m.Seat>seats.Length) return null;
            int i=m.Seat-1;
            if(ReferenceEquals(m,owners[i])) return seats[i];
            if(DemoEscortRoster.Lookup(m.CharacterSlug).WeaponClass!="RF") return null;
            // A replacement must never inherit the prior member's samples.
            if(seats[i]!=null)
            {
                seats[i].Advance(Time.time,true);
                Write(i,true);
            }
            // Allow only fixed roster codes. Never log player names, IDs or arbitrary text.
            names[i]=m.CharacterSlug switch {
                "cheyanne" or "dusevnyj" or "liushih" or "macqiato" or "mosinnagant" or
                "nemesis" or "nemesisgnosis" or "nikketa" or "loreley" or "springfield" => m.CharacterSlug,
                _ => "unknownRF"
            };
            int tier=EchelonRuntime.RoleTier?.Invoke(m) ?? 0;
            levels[i]=tier==3 || tier==5 ? tier : 0;
            owners[i]=m;
            triggers[i]=default;
            return seats[i]=new RifleLedger();
        }
        private static void Write(int i,bool end)
        {
            Rendering.Plugin.Log?.LogInfo(seats[i].Summary(i+1,end)+" doll="+names[i]+
                " tier="+levels[i]+" hookErrors="+hookErrors+triggers[i].Summary());
        }

        private static bool Rifle(Weapon gun)
        {
            if (gun==null) return false;
            var kind=gun.WeapClass;
            return kind=="marksmanRifle" || kind=="sniperRifle";
        }
        private static bool RegularSingle(Ammo a)
        {
            // EFT also sets HasGrenaderComponent for heavy rifle impacts, including
            // the tier 5 sniper's .338 AP donor. It is not an ammunition type.
            if(a==null || !(a.InitialSpeed>0f) || a.ProjectileCount!=1 ||
               !string.Equals(a.ammoType,"bullet",StringComparison.OrdinalIgnoreCase)) return false;
            var template=a.AmmoTemplate;
            return template!=null && !template.IsLightAndSoundShot &&
                   template.ExplosionStrength==0f && template.FragmentsCount==0;
        }
        private static EchelonMemberState Find(Player who)
        {
            if (who==null) return null;
            var all=EchelonRuntime.ActiveMembers;
            for(int i=0;i<all.Count;++i)
                if(all[i]!=null && Gfl2Ref.Same(all[i].Player,who)) return all[i];
            return null;
        }

        // This postfix can run after one or more projectile callbacks. Do not
        // associate a late controller signal to the most recent shot by time alone.
        private static void AfterInitiate(Player.FirearmController __instance, IWeapon __0, Ammo __1, bool __runOriginal)
        {
            if(!__runOriginal || !Live) return;
            try
            {
                var m=Find(__instance?._player);
                var r=Seat(m);
                if(r==null || __0==null || __0.IsUnderbarrelWeapon) return;
                var g=Gfl2Cast.As<Weapon>(__0.Item);
                if(!Rifle(g) || !RegularSingle(__1)) return;
                r.Initiate(m,g.Id,__1.Id,Time.time,Time.frameCount);
            }
            catch { ++hookErrors; }
        }

        internal static void OnRequest(EchelonMemberState m,string kind)
        {
            if(!Live || (kind!="request" && kind!="accepted" && kind!="rejected")) return;
            try
            {
                var r=Seat(m);
                if(r==null) return;
                r.Note(m,Time.time,kind);
                triggers[m.Seat-1].Read(m,kind);
            }
            catch { ++hookErrors; }
        }

        internal static void OnParent(EchelonMemberState m, Shot shot)
        {
            if(!Live) return;
            try
            {
                var r=Seat(m);
                if(r==null || shot==null || shot.Parent!=null) return;
                ++r.Raw;
                var item=shot.Weapon;
                if(Gfl2Cast.Is<ThrowWeap>(item)) { ++r.Thrown; return; }
                var g=Gfl2Cast.As<Weapon>(item);
                if(g==null){ ++r.Unknown; return; }
                if(!Rifle(g)){ ++r.Other; return; }
                var a=Gfl2Cast.As<Ammo>(shot.Ammo);
                if(a!=null && a.ProjectileCount>1){ ++r.Multi; return; }
                var velocity=shot.StartVelocity;
                if(!RegularSingle(a) || !(velocity.sqrMagnitude>.001f)){ ++r.Unknown; return; }

                var now=Time.time;
                var bot=m.BotOwner;
                var target=bot?.Memory?.GoalEnemy;
                var goal=target?.Person;
                var dist=target?.Distance ?? 0f;
                var band=!(dist>0) ? 0 : dist<=10 ? 1 : dist<=26 ? 2 : dist<=45 ? 3 : 4;
                bool tracked=goal!=null && Gfl2Ref.Same(goal,m.TrackingEnemy?.Person);
                bool alarm=goal!=null && Gfl2Ref.Same(goal,EchelonResponseMetrics.CurrentAttacker(now));
                var vel=m.Player.Velocity;
                int err=-1;
                var aim=bot?.AimingManager?.CurrentAiming;
                if(goal!=null && aim!=null && tracked && target.IsVisible)
                {
                    var ray=aim.RealTargetPoint-shot.StartPosition;
                    if(ray.sqrMagnitude>.001f)
                        err=(int)(Vector3.Angle(ray,velocity)*10f+.5f);
                }
                r.Launch(m,g.Id,a.Id,shot.FireIndex,shot.FragmentIndex,now,Time.frameCount,goal,band,
                    vel.x*vel.x+vel.z*vel.z>.25f,target?.IsVisible==true,tracked,alarm,g.BoltAction,err);
            }
            catch { ++hookErrors; }
        }

        internal static void OnImpact(EchelonMemberState m, Player victim, ShotId id, DamageInfo info)
        {
            if(!Live || m==null) return;
            try { Seat(m)?.Impact(m,id?._ammoId,info.FireIndex,id?._fragmentIndex ?? -1,victim,info.DamageType==EDamageType.Blunt,Time.time); }
            catch { ++hookErrors; }
        }

        internal static void Pump(bool end)
        {
            if(!Live) return;
            try
            {
                float now=Time.time;
                bool emit=end || ((nextSample==0 || now>=nextSample) && samples<90);
                bool any=false;
                for(int i=0;i<seats.Length;++i)
                {
                    var r=seats[i];
                    if(r==null) continue;
                    r.Advance(now,end);
                    if(!emit) continue;
                    any=true;
                    Write(i,end);
                }
                if(emit && any){ nextSample=now+60f; ++samples; }
            }
            catch { ++hookErrors; }
            finally
            {
                if(end)
                {
                    Array.Clear(seats,0,seats.Length); Array.Clear(owners,0,owners.Length);
                    Array.Clear(names,0,names.Length); Array.Clear(levels,0,levels.Length);
                    Array.Clear(triggers,0,triggers.Length);
                    nextSample=0; samples=hookErrors=0;
                }
            }
        }
    }
}
