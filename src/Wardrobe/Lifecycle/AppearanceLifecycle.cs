using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using EFT;
using EFT.InventoryLogic;
using EFT.NextObservedPlayer;
using EFT.UI;
using EFT.UI.Matchmaker;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static class AppearanceLifecycle
    {
        private sealed class VisualIdentity {public string ProfileId;}
        private static EftFieldBinding ViewLoaderField => EftReflectionBindings.ViewLoaderField;
        private static EftFieldBinding ViewCancelField => EftReflectionBindings.ViewCancelField;
        private static EftFieldBinding PreviewPlayerField => EftReflectionBindings.PreviewPlayerField;
        private static EftFieldBinding PreviewModelViewField => EftReflectionBindings.PreviewModelViewField;
        private static readonly Dictionary<IntPtr,VisualIdentity> visualOwners=new Dictionary<IntPtr,VisualIdentity>(128);
        private static readonly Dictionary<IntPtr,VisualIdentity> previewOwners=new Dictionary<IntPtr,VisualIdentity>(32);
        private static readonly Dictionary<string,WildSpawnType> knownRoles=new Dictionary<string,WildSpawnType>(StringComparer.Ordinal);
        internal static string VisualOwner(PlayerBody body){return body!=null&&body.Equipment!=null&&visualOwners.TryGetValue(body.Equipment.Pointer,out var owner)?owner.ProfileId:null;}
        internal static WildSpawnType? KnownRole(string profileId){return !string.IsNullOrEmpty(profileId)&&knownRoles.TryGetValue(profileId,out var r)?r:(WildSpawnType?)null;}
        internal static void RememberRoleId(string profileId,WildSpawnType role){
            if(string.IsNullOrEmpty(profileId))return;
            if(knownRoles.Count>1024&&!knownRoles.ContainsKey(profileId))knownRoles.Clear();
            if(role!=WildSpawnType.assault||!knownRoles.ContainsKey(profileId))
                knownRoles[profileId]=role;
        }
        internal static void RememberProfileRole(Profile profile){
            if(profile?.Info?.Settings!=null&&!string.IsNullOrEmpty(profile.Id))
                RememberRoleId(profile.Id,profile.Info.Settings.Role);
        }
        internal static void Reset(){visualOwners.Clear();previewOwners.Clear();knownRoles.Clear();DefaultPortraitFraming.Reset();CustomizationFallback.Reset();}
        private static void RememberEquipment(InventoryEquipment eq,string profileId){
            if(eq==null||string.IsNullOrEmpty(profileId))return;
            if(visualOwners.Count>2048)visualOwners.Clear();
            IntPtr key=eq.Pointer;
            if(!visualOwners.TryGetValue(key,out var id)){id=new VisualIdentity();visualOwners[key]=id;}
            id.ProfileId=profileId;
        }
        private static void Remember(PlayerVisualRepresentation visual,string profileId){
            if(visual?.Equipment!=null&&!string.IsNullOrEmpty(profileId))
                RememberEquipment(visual.Equipment,profileId);
        }
        private static void RememberView(PlayerModelView view,string profileId){
            if(view==null||string.IsNullOrEmpty(profileId))return;
            if(previewOwners.Count>512)previewOwners.Clear();
            IntPtr key=view.Pointer;
            if(!previewOwners.TryGetValue(key,out var id)){id=new VisualIdentity();previewOwners[key]=id;}
            id.ProfileId=profileId;
        }
        internal static string MatchmakerPreviewOwner(PlayerModelView view){
            if(view==null)return null;
            if(previewOwners.TryGetValue(view.Pointer,out var known)&&!string.IsNullOrEmpty(known.ProfileId))
                return known.ProfileId;
            var mm=view.GetComponentInParent<MatchMakerPlayerPreview>(true);
            if(mm!=null&&Gfl2Cast.Is<RaidPlayer>(PreviewPlayerField?.GetValue(mm),out var rp)&&!string.IsNullOrEmpty(rp.Id)){
                Remember(rp.PlayerVisualRepresentation,rp.Id);
                RememberView(view,rp.Id);
                return rp.Id;
            }
            return null;
        }
        [HarmonyPatch(typeof(InventoryPlayerModelWithStatsWindow),"ShowPreview")]
        internal static class OverviewShowPreview {
            private static void Postfix(InventoryPlayerModelWithStatsWindow __instance){if(__instance!=null)DefaultPortraitFraming.Open(__instance._playerModelView);}
        }
        // MCS can switch the active inventory to a hire while EFT's cached
        // Overall controller continues to supply the authenticated owner's PMC.
        // This overload feeds the stock display panel only.
        [HarmonyPatch(typeof(InventoryPlayerModelWithStatsWindow),nameof(InventoryPlayerModelWithStatsWindow.Show),
            typeof(Profile),typeof(IEftSession),typeof(InventoryController),typeof(bool),typeof(bool))]
        internal static class OverviewProfile {
            private static void Prefix(ref Profile __0){
                if(DestroyerAppearance.Instance!=null)__0=DestroyerAppearance.Instance.PresentedProfile(__0);
            }
        }
        [HarmonyPatch(typeof(PlayerModelView),nameof(PlayerModelView.Show),typeof(Profile),typeof(InventoryController),
            typeof(Il2CppSystem.Action),typeof(float),typeof(Il2CppSystem.Nullable<Vector3>),typeof(bool))]
        internal static class MenuProfile {
            private static void Prefix(PlayerModelView __instance,ref Profile __0){
                if(DestroyerAppearance.Instance!=null&&__instance.GetComponentInParent<MenuScreen>()!=null)
                    __0=DestroyerAppearance.Instance.PresentedProfile(__0);
                if(__0!=null){
                    RememberView(__instance,__0.Id);
                    if(__0.Inventory?.Equipment!=null)
                        RememberEquipment(__0.Inventory.Equipment,__0.Id);
                }
            }
        }
        [HarmonyPatch(typeof(Profile),nameof(Profile.GetVisualEquipmentState))]
        internal static class ProfileVisual
        {
            private static void Prefix(Profile __instance){RememberProfileRole(__instance);CustomizationFallback.SanitizeProfile(__instance);}
            private static void Postfix(Profile __instance,PlayerVisualRepresentation __result){
                Remember(__result,__instance.Id);
            }
        }
        [HarmonyPatch(typeof(Profile),nameof(Profile.GetAllPrefabPaths))]
        internal static class ProfilePrefabPaths
        {
            private static void Prefix(Profile __instance){CustomizationFallback.SanitizeProfile(__instance);}
        }
        [HarmonyPatch(typeof(PlayerModelLoader),nameof(PlayerModelLoader.Load))]
        internal static class ModelLoaderSanitize
        {
            private static void Prefix(PlayerVisualRepresentation playerVisual){CustomizationFallback.SanitizeVisual(playerVisual);}
        }
        [HarmonyPatch(typeof(Player),nameof(Player.Init))]
        internal static class PlayerVoiceGuard
        {
            private static void Prefix(Profile profile){
                RememberProfileRole(profile);
                CustomizationFallback.SanitizeVoiceOnly(profile);
            }
            private static void Postfix(Player __instance,Profile profile){
                try{
                    if(__instance!=null&&__instance.PlayerBody!=null)
                        DestroyerAppearance.Instance?.NotifyPlayerSpawned(__instance,profile?.Id);
                }catch{}
            }
        }
        [HarmonyPatch(typeof(ObservedPlayerControllerFactory),nameof(ObservedPlayerControllerFactory.CreateInstance))]
        internal static class ObservedVoiceGuard
        {
            private static void Prefix(ObservedPlayerSpawnMessage message){
                if(message.Customization!=null)CustomizationFallback.Sanitize(message.Customization,message.Side,includeHands:false,includeVoice:true);
            }
        }
        [HarmonyPatch(typeof(ObjectsFactory.Pools),nameof(ObjectsFactory.Pools.ConvertResourceInfo),typeof(Il2CppSystem.Collections.Generic.ICollection<ResourceKey>))]
        internal static class PoolResourceGuard
        {
            private static void Prefix(ref Il2CppSystem.Collections.Generic.ICollection<ResourceKey> resources){CustomizationFallback.FilterValidResources(ref resources);}
        }
        // Includes group joins, transit, websocket refreshes, and profiles whose
        // visual equipment is cloned. Track the instance passed to PlayerBody.Init.
        [HarmonyPatch(typeof(RaidPlayer),nameof(RaidPlayer.UpdateVisualRepresentation))]
        internal static class GroupVisual {
            private static void Prefix(RaidPlayer __instance,PlayerVisualRepresentation __0){
                CustomizationFallback.SanitizeVisual(__0);
                Remember(__0,__instance.Id);
            }
        }
        // Matchmaker lobby slots can reuse existing RaidPlayer visuals without calling
        // UpdateVisualRepresentation again. Record both Equipment and PlayerModelView
        // ownership before PlayerModelLoader starts, and trigger an immediate escort sync.
        [HarmonyPatch(typeof(MatchMakerPlayerPreview),nameof(MatchMakerPlayerPreview.Show))]
        internal static class MatchmakerPreviewShow {
            private static void Prefix(MatchMakerPlayerPreview __instance,RaidPlayer player){
                if(player==null||string.IsNullOrEmpty(player.Id))return;
                Remember(player.PlayerVisualRepresentation,player.Id);
                if(Gfl2Cast.Is<PlayerModelView>(PreviewModelViewField?.GetValue(__instance),out var mv))RememberView(mv,player.Id);
                DestroyerAppearance.Instance?.NotifyMatchmakerPreview(player.Id,player.PlayerVisualRepresentation?.Equipment?.Id.ToString());
            }
        }
        [HarmonyPatch(typeof(MatchMakerPlayerPreview),nameof(MatchMakerPlayerPreview.UpdateVisual))]
        internal static class MatchmakerPreviewVisual {
            private static void Prefix(MatchMakerPlayerPreview __instance){
                if(!Gfl2Cast.Is<RaidPlayer>(PreviewPlayerField?.GetValue(__instance),out var player)||string.IsNullOrEmpty(player.Id))return;
                Remember(player.PlayerVisualRepresentation,player.Id);
                if(Gfl2Cast.Is<PlayerModelView>(PreviewModelViewField?.GetValue(__instance),out var mv))RememberView(mv,player.Id);
                DestroyerAppearance.Instance?.NotifyMatchmakerPreview(player.Id,player.PlayerVisualRepresentation?.Equipment?.Id.ToString());
            }
        }
        [HarmonyPatch(typeof(PlayerBody), nameof(PlayerBody.Init),
            typeof(BodyCustomization), typeof(InventoryEquipment), typeof(Diz.Binding.BindableState<Item>),
            typeof(int), typeof(EPlayerSide), typeof(string),
            typeof(Il2CppSystem.Collections.Generic.Dictionary<EquipmentSlot, Transform>), typeof(bool))]
        internal static class BodyInitializedFull
        {
            private static bool Prefix(
                PlayerBody __instance,
                BodyCustomization __0,
                InventoryEquipment __1,
                EPlayerSide __4,
                Il2CppSystem.Collections.Generic.Dictionary<EquipmentSlot, Transform> __6,
                ref Il2CppSystem.Threading.Tasks.Task __result)
            {
                if ((object)__instance == null || __instance == null || __0 == null || __1 == null ||
                    !Comfort.Common.Singleton<CustomizationSolver>.Instantiated ||
                    __instance.BodyCustomizationId == null || __instance.PlayerSide == null ||
                    __instance.SlotViews == null || __instance.BodySkins == null ||
                    __instance.SkeletonRootJoint == null ||
                    ((__6 == null || __6.Count == 0) && (__instance.PlayerBones == null || __instance.PlayerBones.Head == null || __instance.PlayerBones.RightShoulder == null)))
                {
                    __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                    return false;
                }
                try { DestroyerAppearance.Instance?.ForgetBody(__instance); } catch { }
                try
                {
                    if (!__0.ContainsKey(EBodyModelPart.Body))
                        CustomizationFallback.Sanitize(__0, __4, includeHands: __0.ContainsKey(EBodyModelPart.Hands), includeVoice: false);
                }
                catch { }
                return true;
            }
            private static void Postfix(PlayerBody __instance, int layer, string playerProfileID, bool isYourPlayer, bool __runOriginal){
                try{
                    if(!__runOriginal || __instance==null)return;
                    bool portrait=string.IsNullOrEmpty(playerProfileID)&&layer!=LayersMaskController.PlayerLayer&&__instance.GetComponentInParent<Player>()==null;
                    DestroyerAppearance.Instance?.TrackBody(__instance,playerProfileID,isYourPlayer,portrait);
                }catch(Exception e){
                    Rendering.Plugin.Log?.LogWarning("PlayerBody.Init TrackBody guard: "+e.Message);
                }
            }
            private static Exception Finalizer(Exception __exception, ref Il2CppSystem.Threading.Tasks.Task __result)
            {
                if (__exception != null)
                {
                    Rendering.Plugin.Log?.LogWarning("Guarded PlayerBody.Init exception: " + __exception.GetType().Name + ": " + __exception.Message);
                    if (__result == null) __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                }
                return null;
            }
        }
        [HarmonyPatch(typeof(PlayerBody), nameof(PlayerBody.Init),
            typeof(BodyCustomization), typeof(int), typeof(EPlayerSide))]
        internal static class BodyInitializedSimple
        {
            private static bool Prefix(
                PlayerBody __instance,
                BodyCustomization __0,
                EPlayerSide __2,
                ref Il2CppSystem.Threading.Tasks.Task __result)
            {
                if ((object)__instance == null || __instance == null || __0 == null ||
                    !Comfort.Common.Singleton<CustomizationSolver>.Instantiated ||
                    __instance.BodyCustomizationId == null || __instance.PlayerSide == null ||
                    __instance.SlotViews == null || __instance.BodySkins == null ||
                    __instance.SkeletonRootJoint == null)
                {
                    __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                    return false;
                }
                try { DestroyerAppearance.Instance?.ForgetBody(__instance); } catch { }
                try
                {
                    if (!__0.ContainsKey(EBodyModelPart.Body))
                        CustomizationFallback.Sanitize(__0, __2, includeHands: __0.ContainsKey(EBodyModelPart.Hands), includeVoice: false);
                }
                catch { }
                return true;
            }
            private static void Postfix(PlayerBody __instance, int layer, bool __runOriginal){
                try{
                    if(!__runOriginal || __instance==null)return;
                    bool portrait=layer!=LayersMaskController.PlayerLayer&&__instance.GetComponentInParent<Player>()==null;
                    DestroyerAppearance.Instance?.TrackBody(__instance,null,false,portrait);
                }catch(Exception e){
                    Rendering.Plugin.Log?.LogWarning("PlayerBody.Init(simple) TrackBody guard: "+e.Message);
                }
            }
            private static Exception Finalizer(Exception __exception, ref Il2CppSystem.Threading.Tasks.Task __result)
            {
                if (__exception != null)
                {
                    Rendering.Plugin.Log?.LogWarning("Guarded PlayerBody.Init(simple) exception: " + __exception.GetType().Name + ": " + __exception.Message);
                    if (__result == null) __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                }
                return null;
            }
        }
        [HarmonyPatch(typeof(PlayerBody),nameof(PlayerBody.SetSkin))]
        internal static class SkinChanged {private static void Postfix(PlayerBody __instance){try{DestroyerAppearance.Instance?.RebindBody(__instance);}catch{}}}
        [HarmonyPatch(typeof(PlayerBody),nameof(PlayerBody.OnSlotViewChanged))]
        internal static class GearChanged {private static void Postfix(PlayerBody __instance){try{DestroyerAppearance.Instance?.NotifyWearChanged(__instance);DestroyerAppearance.Instance?.RebindBody(__instance);}catch{}}}
        [HarmonyPatch(typeof(PlayerBody),nameof(PlayerBody.UpdatePlayerRenders))]
        internal static class BodyRendersUpdated {private static void Postfix(PlayerBody __instance){try{DestroyerAppearance.Instance?.NotifyWearChanged(__instance);}catch{}}}
        [HarmonyPatch]
        internal static class HoodedDressValidated
        {
            // EquipmentSlot overload is inlined into ValidateHoodedDress(GameObject) under IL2CPP.
            private static IEnumerable<MethodBase> TargetMethods(){return typeof(PlayerBody).GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Where(m=>m.Name=="ValidateHoodedDress"&&m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType==typeof(GameObject));}
            private static void Postfix(PlayerBody __instance){try{DestroyerAppearance.Instance?.NotifyWearChanged(__instance);}catch{}}
        }
        // DestroyCurrentModel returns the whole model to EFT's pool and clears the slot references.
        [HarmonyPatch(typeof(PlayerBody.SlotView), nameof(PlayerBody.SlotView.DestroyCurrentModel))]
        internal static class SlotViewModelReleasing
        {
            private static void Prefix(PlayerBody.SlotView __instance)
            {
                try { DestroyerAppearance.Instance?.ReleaseWornGear(__instance); }
                catch (Exception ex) { Rendering.Plugin.Log?.LogWarning("Wearable release failed: " + ex.GetBaseException().Message); }
            }
        }
        [HarmonyPatch(typeof(PlayerBody.SlotView),"CreateAndParent")]
        internal static class SlotViewModelAttached
        {
            private static void Postfix(PlayerBody playerBody)
            {
                try{DestroyerAppearance.Instance?.NotifyWearChanged(playerBody);}catch{}
            }
        }
        [HarmonyPatch(typeof(EFT.Visual.Dress),nameof(EFT.Visual.Dress.Skin))]
        internal static class DressSkinned
        {
            private static void Postfix(EFT.Visual.Dress __instance)
            {
                try{
                    if(__instance!=null){
                        var pb=__instance.GetComponentInParent<PlayerBody>();
                        if(pb!=null)DestroyerAppearance.Instance?.NotifyWearChanged(pb);
                    }
                }catch{}
            }
        }
        [HarmonyPatch(typeof(EFT.Visual.ArmBandView),"SetBodyHandler")]
        internal static class ArmBandBodyChanged
        {
            private static void Postfix(EFT.Visual.ArmBandView __instance)
            {
                try{
                    if(__instance!=null){
                        var pb=__instance.GetComponentInParent<PlayerBody>();
                        if(pb!=null)DestroyerAppearance.Instance?.NotifyWearChanged(pb);
                    }
                }catch{}
            }
        }
        [HarmonyPatch(typeof(PlayerBody),nameof(PlayerBody.Dispose))]
        internal static class BodyDisposed {private static void Prefix(PlayerBody __instance){try{DestroyerAppearance.Instance?.ForgetBody(__instance);}catch{}}}
        [HarmonyPatch(typeof(PlayerBody),nameof(PlayerBody.IsVisible))]
        internal static class BodyVisibility
        {
            private static void Postfix(PlayerBody __instance,ref bool __result)
            {
                try{if(!__result)DestroyerAppearance.Instance?.CheckBodyVisible(__instance,ref __result);}catch{}
            }
        }
        [HarmonyPatch]
        internal static class CorpseReady
        {
            private static bool Prepare(){return TargetMethod()!=null;}
            private static MethodBase TargetMethod(){return typeof(EFT.Interactive.Corpse).GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly).FirstOrDefault(m=>m.Name=="Init"&&m.GetParameters().Length>0&&m.GetParameters()[0].ParameterType==typeof(string));}
            private static void Postfix(EFT.Interactive.Corpse __instance){
                try{
                    if(__instance==null)return;
                    var body=__instance.GetComponentInChildren<PlayerBody>(true);
                    if(body!=null){
                        DestroyerAppearance.Instance?.ForgetBody(body);
                        DestroyerAppearance.Instance?.TrackBody(body,__instance.PlayerProfileID,false,false,true);
                    }
                }catch{}
            }
        }
        [HarmonyPatch(typeof(PlayerModelView),nameof(PlayerModelView.OnLoadingCompleted))]
        internal static class PreviewReady {private static void Prefix(PlayerModelView __instance){try{DestroyerAppearance.Instance?.PreviewLoaded(__instance);}catch{}}}
        [HarmonyPatch]
        internal static class PreviewReload
        {
            private static bool Prepare(){return TargetMethod()!=null;}
            private static MethodBase TargetMethod(){return typeof(PlayerModelView).GetMethods().FirstOrDefault(m=>m.Name=="Show"&&m.GetParameters().Length>=3&&m.GetParameters()[0].ParameterType==typeof(PlayerVisualRepresentation)&&m.GetParameters()[2].ParameterType==typeof(Il2CppSystem.Action));}
            private static void Prefix(PlayerModelView __instance, PlayerVisualRepresentation __0){
                try{
                    if(__0?.Equipment!=null&&visualOwners.TryGetValue(__0.Equipment.Pointer,out var known)&&!string.IsNullOrEmpty(known.ProfileId))
                        RememberView(__instance,known.ProfileId);
                    else if(__instance!=null)
                        previewOwners.Remove(__instance.Pointer);
                    var cancel=Gfl2Cast.As<Il2CppSystem.Threading.CancellationTokenSource>(ViewCancelField?.GetValue(__instance));
                    if(cancel!=null){try{__instance.Destroy();}catch{}}
                    var oldLoader=Gfl2Cast.As<PlayerModelLoader>(ViewLoaderField?.GetValue(__instance));
                    if(oldLoader!=null){
                        oldLoader.LoadingCompletedEventField=null;
                        try{oldLoader.Clear();}catch{}
                        ViewLoaderField.SetValue(__instance,new PlayerModelLoader());
                    }
                }catch{}
            }
        }
        [HarmonyPatch(typeof(CameraImage),nameof(CameraImage.InitCamera))]
        internal static class ImageCamera {private static void Postfix(CameraImage __instance){try{PreviewResources.Register(__instance);}catch{}}}
        [HarmonyPatch(typeof(CameraImage),nameof(CameraImage.RecreateTexture))]
        internal static class ImageTexture {private static void Postfix(CameraImage __instance){try{PreviewResources.Register(__instance);}catch{}}}
        [HarmonyPatch(typeof(CameraImage),nameof(CameraImage.CleanUp))]
        internal static class ImageClosed {private static void Prefix(CameraImage __instance){try{if(__instance!=null){DestroyerAppearance.Instance?.ReleasePreview(__instance.targetCamera);PreviewResources.Unregister(__instance);}}catch{}}}
        [HarmonyPatch(typeof(PlayerProfilePreview),nameof(PlayerProfilePreview.Show))]
        internal static class ProfileCamera {private static void Prefix(PlayerProfilePreview __instance){try{if(__instance!=null)PreviewResources.RegisterCamera(__instance._camera);}catch{}}}
        [HarmonyPatch(typeof(CameraViewporter),nameof(CameraViewporter.Update))]
        internal static class ViewportCamera {private static void Postfix(CameraViewporter __instance){try{if(__instance!=null&&__instance._weaponPreview!=null)PreviewResources.RegisterCamera(__instance.TargetCamera);}catch{}}}
        [HarmonyPatch(typeof(CameraViewporter),nameof(CameraViewporter.OnDisable))]
        internal static class ViewportClosed {private static void Prefix(CameraViewporter __instance){try{if(__instance==null||__instance._weaponPreview==null)return;var cam=__instance.TargetCamera;DestroyerAppearance.Instance?.ReleasePreview(cam);PreviewResources.UnregisterCamera(cam);}catch{}}}

        // Immediate post-culling mask re-lock (prevents 1-frame vanilla torso & 0.65s vanilla helmet/coat flash when switching spectator camera!)
        [HarmonyPatch(typeof(OfflinePlayerCulling),"ApplyVisibleState")]
        internal static class OfflineCullingMaskGuard
        {
            private static EftFieldBinding PlayerField => EftReflectionBindings.OfflineCullingPlayerField;
            private static void Postfix(OfflinePlayerCulling __instance)
            {
                try
                {
                    if (__instance == null || DestroyerAppearance.Instance == null) return;
                    var p = Gfl2Cast.As<Player>(PlayerField?.GetValue(__instance));
                    if (p?.PlayerBody != null)
                        DestroyerAppearance.Instance.EnforceBodyMaskImmediate(p.PlayerBody);
                }
                catch { }
            }
        }

        [HarmonyPatch]
        internal static class FikaCorpseCullingMaskGuard
        {
            private static Type targetType;
            private static FieldInfo obsPlayerField, obsCorpseField;
            private static bool Prepare()
            {
                targetType = WardrobeIl2CppCompat.FindTypeSafe("Fika.Core.Main.ObservedClasses.ObservedCorpseCulling");
                if (targetType == null) return false;
                obsPlayerField = AccessTools.Field(targetType, "_observedPlayer");
                obsCorpseField = AccessTools.Field(targetType, "_observedCorpse");
                return TargetMethod() != null;
            }
            private static MethodBase TargetMethod()
            {
                return targetType != null ? AccessTools.Method(targetType, "ChangeRendererState") : null;
            }
            private static void Postfix(object __instance)
            {
                try
                {
                    if (__instance == null || DestroyerAppearance.Instance == null) return;
                    if (Gfl2Cast.Is<Player>(obsPlayerField?.GetValue(__instance), out var p) && p.PlayerBody != null)
                        DestroyerAppearance.Instance.EnforceBodyMaskImmediate(p.PlayerBody);
                    else if (Gfl2Cast.Is<EFT.Interactive.Corpse>(obsCorpseField?.GetValue(__instance), out var c) && c != null)
                    {
                        var pb = c.GetComponentInChildren<PlayerBody>(true);
                        if (pb != null) DestroyerAppearance.Instance.EnforceBodyMaskImmediate(pb);
                    }
                }
                catch { }
            }
        }

        // Instant tactical weapon-light registration on toggle / attachment spawn (0-ms response without waiting for 15s Rescan!)
        [HarmonyPatch(typeof(TacticalComboVisualController), nameof(TacticalComboVisualController.UpdateBeams))]
        internal static class TacticalLightToggleHook
        {
            private static void Postfix(TacticalComboVisualController __instance)
            {
                try
                {
                    if (__instance != null)
                        Rendering.EftSceneBridge.RegisterDynamicLightsUnder(__instance);
                }
                catch { }
            }
        }
        internal static void Install(Harmony h){
            foreach(var type in typeof(AppearanceLifecycle).GetNestedTypes(BindingFlags.NonPublic)){
                try{h.CreateClassProcessor(type).Patch();}
                catch(Exception e){Rendering.Plugin.Log?.LogWarning("Optional lifecycle hook skipped ("+type.Name+"): "+e.GetBaseException().Message);}
            }
            foreach(var image in UnityEngine.Object.FindObjectsByType<CameraImage>(FindObjectsSortMode.None))PreviewResources.Register(image);
        }
    }
}
