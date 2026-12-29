using System;
using System.Linq;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using EFT;
using EFT.UI;
using EFT.UI.Screens;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu
{
    // Use the current screen's own menu and taskbar handlers. A shortcut
    // into an inventory tab affects one newly issued controller only.
    internal static class BridgeNavigation
    {
        private const string WardrobeGuid = "local.gfl2.destroyerappearance";
        private static bool _hooked;
        private static bool _dispatching;
        private static int _lastDispatch = -1;
        private static PendingTab _request;

        private sealed class PendingTab
        {
            public readonly Assembly Assembly;
            public readonly EInventoryTab Key;
            // Keep the IL2CPP wrapper alive across the asynchronous screen transition.
            // The pending request is consumed by Show or discarded on cancel/navigation.
            public InventoryScreen.InventoryScreenController Controller;
            public bool NativeShortcut=>ForceTab && Assembly==null;
            public bool ForceTab;
            public PendingTab(Assembly assembly,EInventoryTab key){Assembly=assembly;Key=key;}
        }

        internal static bool OwnsMenu(MenuScreen screen)
        {
            if(screen==null || !screen.isActiveAndEnabled)return false;
            var current=EftScreenManager.Instance?.CurrentScreenController;
            return current!=null && current.ScreenType==EEftScreenType.MainMenu &&
                   Il2CppBridge.SameObject(screen.ScreenController,current);
        }

        internal static void Install(Harmony harmony)
        {
            var factory=AccessTools.Method(typeof(MainMenuShowOperation),"InventoryScreenControllerFactory",new[]{typeof(EInventoryTab)});
            // ShowWithTab is inlined into InventoryScreen.Show(..., EInventoryTab tab, ...) in IL2CPP; patch the non-inlined caller.
            MethodInfo open=null;
            foreach(var m in typeof(InventoryScreen).GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly))
            {
                if(m.Name!="Show")continue;
                var ps=m.GetParameters();
                if(ps.Length>=7 && ps[6].ParameterType==typeof(EInventoryTab)){open=m;break;}
            }
            if(factory==null || open==null)
            {
                Plugin.Log.LogWarning("[Bridge] Inventory shortcut unavailable on this client. Using native inventory.");
                return;
            }
            harmony.Patch(factory,postfix:new HarmonyMethod(typeof(BridgeNavigation),nameof(CaptureController)));
            harmony.Patch(open,prefix:new HarmonyMethod(typeof(BridgeNavigation),nameof(ChooseInitialTabIl2Cpp)){priority=Priority.Last});
            _hooked=true;
        }

        private static PendingTab WardrobeTarget()
        {
            try
            {
                if(!_hooked || !IL2CPPChainloader.Instance.Plugins.TryGetValue(WardrobeGuid,out var info) ||
                    info.Instance==null)return null;
                var assembly=info.Instance.GetType().Assembly;
                var field=assembly.GetType("Gfl2.Destroyer.WardrobeUI")?.GetField("TabId",
                    BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
                if(field==null || !field.IsLiteral || field.FieldType!=typeof(EInventoryTab))return null;
                return new PendingTab(assembly,(EInventoryTab)Convert.ToInt32(field.GetRawConstantValue()));
            }
            catch(Exception e)
            {
                Plugin.Log.LogWarning("[Bridge] Optional wardrobe integration: "+e.Message);
                return null;
            }
        }

        internal static void Open(MenuScreen menu,EMenuType destination,bool refit=false,bool tasks=false,
            EInventoryTab stashTab=EInventoryTab.Unchanged)
        {
            if(BridgeInput.Held || !Plugin.IsBridgeActive || !OwnsMenu(menu) || _dispatching || _lastDispatch==Time.frameCount)return;
            _lastDispatch=Time.frameCount;
            _dispatching=true;
            _request=null;
            try
            {
                if(destination==EMenuType.Player)
                {
                    // Native shortcuts work without the optional wardrobe provider.
                    if(tasks)stashTab=EInventoryTab.Quests;
                    if(_hooked && (stashTab==EInventoryTab.Gear || stashTab==EInventoryTab.Quests || stashTab==EInventoryTab.Skills))
                        _request=new PendingTab(null,stashTab){ForceTab=true};
                    else{
                        _request=WardrobeTarget();
                        if(_request!=null) _request.ForceTab=refit;
                        else if(refit) Plugin.Log.LogInfo("[Bridge] No active refitting room provider. Opening native inventory.");
                    }
                }
                Plugin.Controls.ForwardNative(menu,destination);
            }
            catch(Exception e)
            {
                _request=null;
                Plugin.Log.LogWarning("[Bridge] Menu action "+destination+" failed: "+e);
            }
            finally
            {
                _dispatching=false;
                // No controller means the click was cancelled or intercepted.
                // Never leave an unbound request for another plugin to consume.
                if(_request?.Controller==null)_request=null;
            }
        }

        private static void CaptureController(InventoryScreen.InventoryScreenController __result)
        {
            if(!_dispatching || _request==null || _request.Controller!=null || __result==null)return;
            if(__result.TryCast<InventoryScreen.LobbyInventoryScreenController>()!=null ||
               __result.TryCast<InventoryScreen.MatchmakingInventoryScreenController>()!=null)
            {
                var intent=_request;
                if(!intent.ForceTab)
                {
                    _request=null;
                    var last=__result.LastSelectedTab;
                    if(last!=null && last.HasValue && last.Value==intent.Key)
                        __result.LastSelectedTab=new Il2CppSystem.Nullable<EInventoryTab>(EInventoryTab.Gear);
                    return;
                }
                intent.Controller=__result;
            }
        }

        internal static void ScreenChanged(EEftScreenType next)
        {
            if(next==EEftScreenType.Inventory && _request?.Controller!=null &&
                Il2CppBridge.SameObject(_request.Controller,EftScreenManager.Instance?.CurrentScreenController))return;
            if(!_dispatching || next!=EEftScreenType.None)_request=null;
        }

        internal static void Cancel(){ _request=null; }

        private static void ChooseInitialTabIl2Cpp(InventoryScreen __instance, ref EInventoryTab __6)
        {
            ChooseInitialTab(__instance, ref __6);
        }
        private static void ChooseInitialTab(InventoryScreen __instance,ref EInventoryTab __0)
        {
            var intent=_request;
            if(intent==null || __instance==null || intent.Controller==null)return;
            try
            {
                var controller=__instance.ScreenController;
                if(controller==null || !Il2CppBridge.SameObject(intent.Controller,controller))return;
                _request=null;
                if(!Plugin.CfgEnableOverhaul.Value || controller.InRaid || controller.IsInventoryBlocked ||
                   !Il2CppBridge.SameObject(controller,EftScreenManager.Instance?.CurrentScreenController) ||
                   (!intent.NativeShortcut && __0!=EInventoryTab.Gear && __0!=EInventoryTab.Unchanged))return;
                var registered=__instance._tabDictionary;
                global::Tab target = null;
                // Show(10 args) Prefix runs before InventoryScreen.ShowGameObject() activates the screen hierarchy,
                // so check target.gameObject.activeSelf && target.enabled rather than isActiveAndEnabled.
                bool hasTab = registered != null && registered.TryGetValue(intent.Key, out target) &&
                              target != null && target.gameObject.activeSelf && target.enabled && target.Interactable;
                bool controllerOwned = hasTab;
                if (hasTab && intent.Assembly != null)
                {
                    if (target.Controller == null)
                    {
                        controllerOwned = false;
                    }
                    else
                    {
                        controllerOwned = target.Controller.GetType().Assembly == intent.Assembly;
                        if (!controllerOwned)
                        {
                            // In IL2CPP, Tab.Controller is typed as the EFT.UI.ITabController interface proxy
                            // (Assembly-CSharp), so inspect the underlying runtime Il2CppClass name directly.
                            var klass = Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(target.Controller.Pointer);
                            var cname = klass != IntPtr.Zero
                                ? System.Runtime.InteropServices.Marshal.PtrToStringAnsi(Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_name(klass))
                                : null;
                            controllerOwned = string.Equals(cname, "NativePage", StringComparison.Ordinal);
                        }
                    }
                }
                if(!hasTab || !controllerOwned)
                {
                    Plugin.Log.LogInfo("[Bridge] Requested tab "+intent.Key+" unavailable. Keeping native selection.");
                    return;
                }
                // 48982's Show prefers this controller's remembered selection over argument 6.
                // Both the native shortcuts and the validated refit click need the same tab
                // on this controller. An explicit external refit entry was filtered above.
                if(intent.ForceTab)controller.LastSelectedTab=new Il2CppSystem.Nullable<EInventoryTab>(intent.Key);
                __0=intent.Key;
            }
            catch(Exception e)
            {
                _request=null;
                Plugin.Log.LogWarning("[Bridge] Could not resolve the requested inventory tab: "+e);
            }
        }
    }
}
