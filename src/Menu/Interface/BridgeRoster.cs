using System;
using System.Collections;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        private const string DefaultDoll="gfl2.groza.cn29186.base.default";
        private static bool IsBridgeDoll(object character)
        {
            if(character==null)return false;
            var t=character.GetType();
            var id=t.GetField("id",AllFlags)?.GetValue(character) as string;
            return !string.IsNullOrWhiteSpace(id) &&
                   !id.StartsWith("gfl2.commandermale.",StringComparison.OrdinalIgnoreCase) &&
                   !id.StartsWith("gfl2.enemy.",StringComparison.OrdinalIgnoreCase) &&
                   !(t.GetField("selfOnly",AllFlags)?.GetValue(character) is bool selfOnly && selfOnly);
        }

        private static string DollChoice(object catalog,string raw,out object character)
        {
            character=null;
            if(catalog==null || string.IsNullOrEmpty(raw) || raw[0]=='$')return null;
            var t=catalog.GetType();
            var find=t.GetMethod("FindNonSelfPlayable",AllFlags,null,new[]{typeof(string)},null);
            var choice=find!=null?find.Invoke(catalog,new object[]{raw}):
                (t.GetField("choices",AllFlags)?.GetValue(catalog) as IDictionary)?[raw];
            if(choice==null)return null;
            var ch=choice.GetType().GetField("Character",AllFlags)?.GetValue(choice);
            if(!IsBridgeDoll(ch))return null;
            character=ch;
            return choice.GetType().GetProperty("Id",AllFlags)?.GetValue(choice) as string??raw;
        }

        // The commander can wear a doll. Never admit the male model, including
        // legacy tactical identifiers, and never write back the user's PMC choice.
        private static string ResolveAdjutant(object catalog,string raw)
        {
            var found=DollChoice(catalog,raw,out _)??DollChoice(catalog,DefaultDoll,out _);
            if(found!=null)return found;
            var options=catalog?.GetType().GetField("choices",AllFlags)?.GetValue(catalog) as IDictionary;
            if(options==null)return null;
            foreach(DictionaryEntry row in options){
                var next=DollChoice(catalog,row.Key as string,out _);
                if(next!=null)return next;
            }
            return null;
        }

        private static string DollId(object catalog,string choice)
        {
            if(DollChoice(catalog,choice,out var character)==null)return null;
            return character.GetType().GetField("id",AllFlags)?.GetValue(character) as string;
        }

        // The four inputs belong only to the escort seats. The commander
        // selection never reserves a seat. Compare people, not costume keys.
        private static string[] SeatPlan(object catalog,string[] assigned,string portrait)
        {
            var result=new string[4];
            string id=DollId(catalog,portrait);
            bool removed=false;
            for(int i=0;i<4;i++){
                string current=assigned[i];
                if(current==null)continue;
                if(id!=null && string.Equals(id,DollId(catalog,current),StringComparison.OrdinalIgnoreCase)){
                    removed=true;
                    continue;
                }
                result[i]=current;
            }
            // Keep holes and exact numbering unless the portrait replaces
            // a member. In that case preserve remaining order and vacate #4.
            if(removed){
                int w=0;
                for(int i=0;i<4;i++)if(result[i]!=null)result[w++]=result[i];
                while(w<4)result[w++]=null;
            }
            return result;
        }
    }
}
