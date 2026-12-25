using System;
using System.Collections.Generic;

namespace Gfl2.Destroyer
{
    internal struct EscortSeatRequest
    {
        internal readonly string Id;
        internal readonly int ServiceSeat;
        internal EscortSeatRequest(string id,int seat){Id=id;ServiceSeat=seat;}
    }

    internal sealed class EscortSlotMap
    {
        private readonly Dictionary<string,int> previous=new Dictionary<string,int>(StringComparer.Ordinal);
        private readonly Dictionary<string,int> current=new Dictionary<string,int>(StringComparer.Ordinal);
        private readonly string[] reserved=new string[WardrobeAssignments.EscortSeats+1];
        internal void Clear(){previous.Clear();current.Clear();}
        internal int Get(string id){return current.TryGetValue(id,out var slot)?slot:0;}

        internal void Update(List<EscortSeatRequest> members){
            current.Clear();Array.Clear(reserved,0,reserved.Length);
            // Reserve the companion service's authoritative callsigns *before*
            // allocating native followers, even when those followers spawned first.
            foreach(var m in members){
                int s=m.ServiceSeat;
                if(s>0&&s<reserved.Length&&(reserved[s]==null||string.CompareOrdinal(m.Id,reserved[s])<0))reserved[s]=m.Id;
            }
            for(int s=1;s<reserved.Length;s++)if(reserved[s]!=null)current[reserved[s]]=s;
            foreach(var m in members){
                if(m.ServiceSeat>0||!previous.TryGetValue(m.Id,out int s)||reserved[s]!=null)continue;
                reserved[s]=m.Id;current[m.Id]=s;
            }
            foreach(var m in members){
                if(m.ServiceSeat>0||current.ContainsKey(m.Id))continue;
                int s=Array.IndexOf(reserved,null,1);
                if(s<0)continue;
                reserved[s]=m.Id;current[m.Id]=s;
            }
            previous.Clear();
            foreach(var entry in current)previous.Add(entry.Key,entry.Value);
        }
    }
}
