using System;
using System.Text;
using EFT;

namespace Gfl2.Destroyer
{
    // Experiment only. One ledger per seat and per raid. Temporary object/instance
    // identities are used for matching in memory and are never sent to the logger.
    internal sealed class RifleLedger
    {
        const float Lifetime = 3f;
        const float ReuseGuard = Lifetime;
        const int Capacity = 32;
        private struct Pending
        {
            internal object Shooter, Goal;
            internal string Item, Cartridge;
            internal float Started;
            internal int FirstFrame, Number, Fragment;
            internal bool Initiated, Parent, Ambiguous, Matched, Secondary, Blunt, WithReq;
            internal bool InMotion, InSight, Tracking, InAlarm, Bolt;
            internal int RangeBand, ErrorTenth;
        }
        // Only one timestamp is buffered. A different Time.time cannot confirm
        // a pre-launch callback, even if the time difference is very small.
        private struct EarlyImpact
        {
            internal object Shooter, Victim;
            internal string Cartridge;
            internal int Number, Fragment;
            internal bool Blunt;
        }
        // No goal, victim or weapon reference survives settlement. Each pending
        // slot needs at most one prior key: a new occupant cannot expire until
        // the previous occupant's guard of one Lifetime has elapsed.
        private struct RetiredKey
        {
            internal object Shooter;
            internal string Cartridge;
            internal int Number, Fragment;
            internal float Started;
        }
        private readonly Pending[] pending = new Pending[Capacity];
        private readonly EarlyImpact[] early = new EarlyImpact[Capacity];
        private readonly RetiredKey[] retired = new RetiredKey[Capacity];
        private float earlyTime;
        private int retiredCount;
        internal int Replayed, Queued;
        private int cursor;
        internal int Controller, Raw, Thrown, Other, Multi, Unknown, Repeated, Ambiguous, Overrun, ExpiredIncomplete;
        internal int OnlyBody, OnlyController, Unlinked, NoGoal, Linked, LinkedAim, HitGoal, HitOther;
        internal int BluntGoal, WithRecentRequest, Moving, MovingHit, StationaryHit, BoltActions;
        internal int Sight, OnTrack, Alarm, AngleSamples, ErrorSum, Active, Errors;
        internal readonly int[] PerBand = new int[5], HitsByBand = new int[5];
        private object lastRequester;
        private float lastRequestTime;
        internal int Requests, Accepted, Rejected;
        internal void Note(object shooter, float now, string kind)
        {
            if (kind == "request") { ++Requests; lastRequester = shooter; lastRequestTime = now; }
            if (kind == "accepted") ++Accepted;
            if (kind == "rejected") ++Rejected;
        }

        // A cartridge identity by itself is insufficient. Require the same firearm,
        // shooter and frame (or immediately adjacent frame), and reject collisions.
        private int Index(object shooter, string item, string ammo, float now, int frame)
        {
            // Retire every expired key before looking up either half of a pair.
            // A matching slot may precede an older slot with the same impact key.
            Advance(now,false);
            if (shooter == null || string.IsNullOrEmpty(item) || string.IsNullOrEmpty(ammo)) { ++Unknown; return -1; }
            int free = -1;
            for (int k = 0; k < Capacity; ++k)
            {
                int n = (cursor + k) % Capacity;
                ref Pending p = ref pending[n];
                if (p.Shooter == null) { if (free < 0) free = n; continue; }
                if (!Gfl2Ref.Same(shooter,p.Shooter) || p.Item != item || p.Cartridge != ammo) continue;
                if (Math.Abs(frame - p.FirstFrame) > 1 || now - p.Started > .1001f) p.Ambiguous = true;
                return n;
            }
            if (free < 0) { ++Overrun; return -1; }
            pending[free] = new Pending { Shooter = shooter, Started = now, FirstFrame = frame, Item = item,
                Cartridge = ammo, ErrorTenth = -1 };
            cursor = (free+1)%Capacity;
            ++Active;
            return free;
        }

        internal void Initiate(object shooter, string item, string ammo, float now, int frame)
        {
            ++Controller;
            int at=Index(shooter,item,ammo,now,frame);
            if (at<0) return;
            ref Pending p = ref pending[at];
            if (p.Initiated) { ++Repeated; p.Ambiguous=true; }
            p.Initiated = true;
        }

        internal void Launch(object shooter, string item, string ammo, int number, int fragment,
            float now, int frame, object goal, int band, bool moving, bool visible, bool tracked,
            bool alarm, bool bolt, int angleTenth)
        {
            int at=Index(shooter,item,ammo,now,frame);
            if (at<0) return;
            ref Pending p = ref pending[at];
            if (p.Parent)
            {
                ++Repeated;
                if (p.Number != number || p.Fragment != fragment || !Gfl2Ref.Same(p.Goal,goal)) p.Ambiguous=true;
                return;
            }
            p.Parent = true;
            p.Goal = goal;
            p.Number = number;
            p.Fragment = fragment;
            if (RecentlyRetired(shooter,ammo,number,fragment,now)) p.Ambiguous=true;
            // Impact carries no weapon instance. A second live firearm with the same
            // impact key invalidates both samples even when the first collision was
            // already seen or one slot will expire before the next impact.
            for (int i=0;i<Capacity;++i)
            {
                ref Pending other=ref pending[i];
                if (i==at || !other.Parent || other.Number!=number || other.Fragment!=fragment ||
                    other.Cartridge!=ammo || !Gfl2Ref.Same(other.Shooter,shooter) ||
                    now<other.Started || now-other.Started>Lifetime) continue;
                p.Ambiguous=other.Ambiguous=true;
            }
            p.InMotion = moving;
            p.RangeBand = band>=0 && band<5 ? band : 0;
            p.InSight = visible;
            p.Tracking = tracked;
            p.InAlarm = alarm;
            p.Bolt = bolt;
            p.ErrorTenth = angleTenth;
            // Only temporal proximity. Asynchronous native fire cannot be attributed by time.
            p.WithReq = Gfl2Ref.Same(shooter,lastRequester) && now>=lastRequestTime && now-lastRequestTime<=.2501f;
            // Index already discarded earlier timestamps. A later collision
            // still invalidates this whole slot before it can enter the totals.
            for (int i=Queued-1;i>=0;--i)
            {
                ref EarlyImpact e=ref early[i];
                if (e.Number!=number || e.Fragment!=fragment || e.Cartridge!=ammo ||
                    !Gfl2Ref.Same(e.Shooter,shooter)) continue;
                if (p.Ambiguous) ++Unlinked;
                else { ApplyImpact(ref p,e.Victim,e.Blunt); ++Replayed; }
                e=early[--Queued];
                early[Queued]=default;
            }
        }

        private bool RecentlyRetired(object shooter, string ammo, int number, int fragment, float now)
        {
            if (retiredCount==0) return false;
            for (int i=0;i<Capacity;++i)
            {
                ref RetiredKey r=ref retired[i];
                if (r.Shooter==null || r.Number!=number || r.Fragment!=fragment ||
                    r.Cartridge!=ammo || !Gfl2Ref.Same(r.Shooter,shooter)) continue;
                float age=now-r.Started;
                if (age>Lifetime && age<=Lifetime+ReuseGuard) return true;
            }
            return false;
        }

        private void FlushEarly(float now,bool end)
        {
            if (Queued==0 || (!end && now==earlyTime)) return;
            Unlinked+=Queued;
            Array.Clear(early,0,Queued);
            Queued=0;
        }

        internal void Impact(object shooter, string ammo, int number, int fragment, object victim, bool blunt, float now)
        {
            FlushEarly(now,false);
            if (shooter == null || victim == null || string.IsNullOrEmpty(ammo)) { ++Unlinked; return; }
            int at=-1;
            bool collision=false;
            for (int i=0;i<Capacity;++i)
            {
                ref Pending x=ref pending[i];
                if (!x.Parent || !Gfl2Ref.Same(shooter,x.Shooter) || x.Cartridge!=ammo || x.Number!=number ||
                    x.Fragment!=fragment || now<x.Started || now-x.Started>Lifetime) continue;
                if (at>=0) { pending[at].Ambiguous=x.Ambiguous=true; collision=true; }
                at=i;
            }
            if (collision || (at>=0 && pending[at].Ambiguous)) { ++Unlinked; return; }
            if (at>=0) { ApplyImpact(ref pending[at],victim,blunt); return; }
            if (RecentlyRetired(shooter,ammo,number,fragment,now)) { ++Unlinked; return; }
            if (Queued==Capacity) { ++Overrun; ++Unlinked; return; }
            earlyTime=now;
            early[Queued++]=new EarlyImpact { Shooter=shooter, Cartridge=ammo, Number=number,
                Fragment=fragment, Victim=victim, Blunt=blunt };
        }

        private static void ApplyImpact(ref Pending p,object victim,bool blunt)
        {
            if (p.Goal != null && Gfl2Ref.Same(p.Goal,victim))
            {
                p.Blunt = p.Matched ? p.Blunt && blunt : blunt;
                p.Matched = true;
            }
            else p.Secondary = true;
        }

        private void FinalizeSlot(ref Pending p, bool incomplete)
        {
            if (p.Shooter == null) return;
            --Active;
            if (p.Ambiguous) ++Ambiguous;
            else if (incomplete) ++ExpiredIncomplete;
            else if (!p.Parent) ++OnlyController;
            else if (!p.Initiated) ++OnlyBody;
            else
            {
                ++Linked;
                if (p.WithReq) ++WithRecentRequest;
                if (p.Bolt) ++BoltActions;
                if (p.Secondary) ++HitOther;
                if (p.Goal == null) ++NoGoal;
                else
                {
                    ++LinkedAim;
                    ++PerBand[p.RangeBand];
                    if (p.Matched)
                    {
                        ++HitGoal;
                        ++HitsByBand[p.RangeBand];
                        if (p.Blunt) ++BluntGoal;
                        if (p.InMotion) ++MovingHit; else ++StationaryHit;
                    }
                    if (p.InMotion) ++Moving;
                    if (p.InSight) ++Sight;
                    if (p.Tracking) ++OnTrack;
                    if (p.InAlarm) ++Alarm;
                    if (p.ErrorTenth>=0) { ++AngleSamples; ErrorSum+=p.ErrorTenth; }
                }
            }
            p=default;
        }

        internal void Advance(float now,bool end)
        {
            FlushEarly(now,end);
            if (lastRequester!=null && (end || now<lastRequestTime || now-lastRequestTime>.2501f)) lastRequester=null;
            if (Active==0 && retiredCount==0) return;
            for (int i=0;i<Capacity;++i)
            {
                ref RetiredKey r=ref retired[i];
                if (r.Shooter!=null && (end || now-r.Started<=Lifetime || now-r.Started>Lifetime+ReuseGuard))
                {
                    r=default;
                    --retiredCount;
                }
                ref Pending p=ref pending[i];
                if (p.Shooter == null) continue;
                bool expired=now-p.Started>Lifetime;
                if (!end && expired && p.Parent && now-p.Started<=Lifetime+ReuseGuard)
                {
                    if (r.Shooter==null) ++retiredCount;
                    r=new RetiredKey { Shooter=p.Shooter, Cartridge=p.Cartridge, Number=p.Number,
                        Fragment=p.Fragment, Started=p.Started };
                }
                if (expired || end || now<p.Started) FinalizeSlot(ref p,!expired);
            }
        }
        internal string Summary(int seat, bool final)
        {
            var b=new StringBuilder(480);
            b.Append("[Escort rifle] seat=").Append(seat).Append(" final=").Append(final ? 1 : 0)
             .Append(" req/ok/rej=").Append(Requests).Append('/').Append(Accepted).Append('/').Append(Rejected)
             .Append(" parent=").Append(Raw).Append(" throw/other/multi/unknown=").Append(Thrown)
             .Append('/').Append(Other).Append('/').Append(Multi).Append('/').Append(Unknown)
             .Append(" init=").Append(Controller).Append(" joined=").Append(Linked)
             .Append(" bolt=").Append(BoltActions).Append(" req250=").Append(WithRecentRequest)
             .Append(" initOnly/bodyOnly=").Append(OnlyController).Append('/').Append(OnlyBody)
             .Append(" repeated/conflict/unlinked=").Append(Repeated).Append('/').Append(Ambiguous).Append('/').Append(Unlinked)
             .Append(" overflow/incomplete/live/errors=").Append(Overrun).Append('/').Append(ExpiredIncomplete)
             .Append('/').Append(Active).Append('/').Append(Errors)
             .Append(" target/noTarget/vis/track/alarm=").Append(LinkedAim).Append('/').Append(NoGoal)
             .Append('/').Append(Sight).Append('/').Append(OnTrack).Append('/').Append(Alarm)
             .Append(" hitTarget/bluntOnly/hitOther=").Append(HitGoal).Append('/').Append(BluntGoal).Append('/').Append(HitOther)
             .Append(" moving=").Append(MovingHit).Append('/').Append(Moving)
             .Append(" still=").Append(StationaryHit).Append('/').Append(LinkedAim-Moving)
             .Append(" aimRay10Sum/n=").Append(ErrorSum).Append('/').Append(AngleSamples)
             .Append(" rangeUnknown/10/26/45/more=");
            for(int i=0;i<5;++i){ if(i>0)b.Append(','); b.Append(HitsByBand[i]).Append('/').Append(PerBand[i]); }
            b.Append(" replayed/queued=").Append(Replayed).Append('/').Append(Queued);
            return b.ToString();
        }
    }
}
