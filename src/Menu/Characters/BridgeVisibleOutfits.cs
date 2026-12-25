using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // A variant shares its material owner but owns its mesh. The stock
        // retention pass sees EFT player bodies. Bridge actors are separate
        // renderers and need to participate for exactly their own lifetime.
        private static FieldInfo _variantOwner;
        internal static void InstallVisibleOutfits(Harmony harmony)
        {
            foreach(var asm in AppDomain.CurrentDomain.GetAssemblies()){
                var catalog=asm.GetType("Gfl2.Destroyer.WardrobeCatalog",false);
                var pack=asm.GetType("Gfl2.Destroyer.AppearancePack",false);
                if(catalog==null||pack==null)continue;
                var owner=pack.GetField("MaterialOwner",AllFlags);
                var collection=typeof(HashSet<>).MakeGenericType(pack);
                var target=catalog.GetMethod("Retain",AllFlags,null,new[]{collection,typeof(bool),typeof(HashSet<string>)},null)
                    ??catalog.GetMethod("Retain",AllFlags,null,new[]{collection,typeof(bool)},null);
                if(owner==null||owner.FieldType!=pack||target==null||target.IsStatic)return;
                var method=typeof(BridgeSceneStage).GetMethod(nameof(IncludeActiveVariants),BindingFlags.Static|BindingFlags.NonPublic);
                harmony.Patch(target,prefix:new HarmonyMethod(method.MakeGenericMethod(pack)){priority=Priority.Last});
                _variantOwner=owner;
                Plugin.Log?.LogInfo("[Bridge] Local outfit meshes participate in wardrobe retention");
                return;
            }
        }

        // A private set for this invocation. The caller's body list is never
        // modified, and ReleaseForRaid()/DestroyActor() release bridge packs cleanly.
        // Retain BOTH base outfits (WardrobePack) and variants (Variant) whenever the
        // bridge actor GameObject is alive so WardrobeCatalog.Retain never evicts a
        // live adjutant/escort even while StageRoot is temporarily hidden or NativeLayer
        // is inactive.
        private static void IncludeActiveVariants<T>(object __instance,ref HashSet<T> __0) where T:class
        {
            var stage=Plugin.LocalStage;
            if(!stage||!stage.StageRoot||__0==null)return;
            HashSet<T> copy=null;
            for(int i=-1;i<stage._escortActors.Length;i++){
                var actor=i<0?stage._adjutantActor:stage._escortActors[i];
                if(actor==null||!ReferenceEquals(__instance,actor.Catalog)||!actor.Root)continue;
                if(actor.WardrobePack is T basePack && !__0.Contains(basePack)){
                    if(copy==null)copy=new HashSet<T>(__0,__0.Comparer);
                    copy.Add(basePack);
                }
                if(actor.Variant is T variantPack && !__0.Contains(variantPack)){
                    if(copy==null)copy=new HashSet<T>(__0,__0.Comparer);
                    copy.Add(variantPack);
                }
            }
            if(copy!=null)__0=copy;
        }
    }
}
