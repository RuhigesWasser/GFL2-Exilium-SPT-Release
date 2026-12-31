using System;
using System.Reflection;
using BepInEx.Bootstrap;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Zero-hard-dependency coexistence &amp; adaptation bridge for top community SPT 4.1.6 camera plugins:
    ///   - Terkoiz.Freecam (`com.terkoiz.freecam`, v1.4.8)
    ///   - Janky-HollywoodCam (`com.janky.hollywoodcam`, v1.3.0)
    ///
    /// Resolves 5 IL-verified runtime conflicts without modifying any third-party DLL binary:
    ///   1. Mutual Camera Fight: Pauses HollywoodCam.ThirdPersonView.UpdateCamera() whenever Terkoiz.Freecam
    ///      (or built-in F4 FreeCameraController) is active, so HollywoodCam never snaps Freecam back to 1P/3P.
    ///   2. Clean Screenshots: Hides HollywoodCam's 3P crosshair (DrawHud) during FreeCam, Terkoiz `Numpad *`
    ///      UI-hide mode, and Wardrobe UI, and exposes IsAnyUiHidden so Echelon HUD &amp; Voice Subtitles hide too.
    ///   3. Hideout Protection: Guards HollywoodCam.GameWorldStartedPostfixPatch &amp; Terkoiz.FreecamPatch against
    ///      HideoutGameWorld / null MainPlayer so HideoutElmoExpansion (Drydock + Elmo Lounge) stays crash-free.
    ///   4. Stuck `_controlsToggled` &amp; POV Exit Fix: Resets Terkoiz.Freecam's `_controlsToggled` flag on
    ///      SetPlayerToFirstPersonMode exit and synchronizes PlayerBody.PointOfView cleanly back to 1P or HollywoodCam 3P.
    ///   5. GFL2 Appearance Sync: Triggers immediate Wardrobe refresh on FreeCam enter/exit and exposes live
    ///      per-frame-cached camera state for DestroyerAppearance, ThirdPersonView, and FreeCameraController.
    /// </summary>
    internal static class ExternalCameraBridge
    {
        internal const string TerkoizFreecamGuid = "com.terkoiz.freecam";
        internal const string HollywoodCamGuid = "com.janky.hollywoodcam";

        private static bool installed;

        // Terkoiz.Freecam reflection bindings
        private static bool hasTerkoizFreecam;
        private static FieldInfo fcControllerInstanceField;   // static FreecamPlugin.FreecamControllerInstance
        private static FieldInfo fcScriptField;               // FreecamController._freeCamScript
        private static FieldInfo fcScriptIsActiveField;       // Freecam.IsActive
        private static FieldInfo fcControlsToggledField;      // FreecamController._controlsToggled
        private static FieldInfo fcUiHiddenField;             // FreecamController._uiHidden

        // HollywoodCam reflection bindings
        private static bool hasHollywoodCam;
        private static PropertyInfo hcSingletonInstanceProp;  // Comfort.Common.Singleton<HollywoodCam.ThirdPersonView>.Instance
        private static FieldInfo hcLocalPlayerField;          // HollywoodCam.ThirdPersonView.localPlayer
        private static FieldInfo hcThirdPersonEnabledField;   // HollywoodCam.ThirdPersonView._thirdPersonEnabled
        private static PropertyInfo hcIsViewThirdPersonProp;  // HollywoodCam.ThirdPersonView.IsViewThirdPerson

        // Per-frame state cache (avoids repeated reflection across PreCull / LateUpdate / OnGUI / Tick)
        private static int cachedStateFrame = -1;
        private static bool cachedExtFreecamActive;
        private static bool cachedExtUiHidden;
        private static bool cachedExtThirdPersonActive;
        private static bool cachedExtThirdPersonWanted;

        internal static bool IsExternalFreecamInstalled => hasTerkoizFreecam;
        internal static bool IsExternalThirdPersonInstalled => hasHollywoodCam;

        internal static bool IsExternalFreecamActive
        {
            get
            {
                if (!hasTerkoizFreecam) return false;
                EnsureFrameState();
                return cachedExtFreecamActive;
            }
        }

        internal static bool IsExternalUiHidden
        {
            get
            {
                if (!hasTerkoizFreecam) return false;
                EnsureFrameState();
                return cachedExtUiHidden;
            }
        }

        internal static bool IsExternalThirdPersonActive
        {
            get
            {
                if (!hasHollywoodCam) return false;
                EnsureFrameState();
                return cachedExtThirdPersonActive;
            }
        }

        internal static bool IsExternalThirdPersonWanted
        {
            get
            {
                if (!hasHollywoodCam) return false;
                EnsureFrameState();
                return cachedExtThirdPersonWanted;
            }
        }

        internal static bool IsAnyFreecamActive => IsExternalFreecamActive;

        internal static bool IsAnyUiHidden => IsExternalUiHidden;

        internal static void InvalidateCache()
        {
            cachedStateFrame = -1;
        }

        internal static void Install(Harmony harmony)
        {
            if (installed || harmony == null) return;
            installed = true;
            cachedStateFrame = -1;

            BindTerkoizFreecam(harmony);
            BindHollywoodCam(harmony);
        }

        internal static void Reset()
        {
            installed = false;
            hasTerkoizFreecam = false;
            hasHollywoodCam = false;
            cachedStateFrame = -1;
            cachedExtFreecamActive = false;
            cachedExtUiHidden = false;
            cachedExtThirdPersonActive = false;
            cachedExtThirdPersonWanted = false;
            fcControllerInstanceField = null;
            fcScriptField = null;
            fcScriptIsActiveField = null;
            fcControlsToggledField = null;
            fcUiHiddenField = null;
            hcSingletonInstanceProp = null;
            hcLocalPlayerField = null;
            hcThirdPersonEnabledField = null;
            hcIsViewThirdPersonProp = null;
        }

        private static void BindTerkoizFreecam(Harmony harmony)
        {
            if (!Chainloader.PluginInfos.TryGetValue(TerkoizFreecamGuid, out var info) || info?.Instance == null)
                return;

            try
            {
                Assembly asm = info.Instance.GetType().Assembly;
                Type pluginType = asm.GetType("Terkoiz.Freecam.FreecamPlugin", false);
                Type controllerType = asm.GetType("Terkoiz.Freecam.FreecamController", false);
                Type freecamType = asm.GetType("Terkoiz.Freecam.Freecam", false);
                Type patchType = asm.GetType("Terkoiz.Freecam.Patches.FreecamPatch", false);

                if (pluginType == null || controllerType == null || freecamType == null)
                    return;

                fcControllerInstanceField = AccessTools.Field(pluginType, "FreecamControllerInstance");
                fcScriptField = AccessTools.Field(controllerType, "_freeCamScript");
                fcScriptIsActiveField = AccessTools.Field(freecamType, "IsActive");
                fcControlsToggledField = AccessTools.Field(controllerType, "_controlsToggled");
                fcUiHiddenField = AccessTools.Field(controllerType, "_uiHidden");

                if (fcControllerInstanceField == null || fcScriptField == null || fcScriptIsActiveField == null)
                    return;

                // Patch 1: Skip attaching FreecamController inside HideoutGameWorld (keeps Elmo Lounge / Drydock clean)
                if (patchType != null)
                {
                    MethodInfo patchPostFix = AccessTools.Method(patchType, "PatchPostFix");
                    if (patchPostFix != null)
                    {
                        harmony.Patch(
                            patchPostFix,
                            prefix: new HarmonyMethod(typeof(ExternalCameraBridge), nameof(OnTerkoizFreecamPatchPrefix)));
                    }
                }

                // Patch 2: Refresh Wardrobe & yield internal 3P on Freecam enter
                MethodInfo enterMethod = AccessTools.Method(controllerType, "SetPlayerToFreecamMode", new[] { typeof(Player) });
                if (enterMethod != null)
                {
                    harmony.Patch(
                        enterMethod,
                        postfix: new HarmonyMethod(typeof(ExternalCameraBridge), nameof(OnTerkoizEnterFreecamPostfix)));
                }

                // Patch 3: Clear stuck `_controlsToggled` flag & cleanly restore 1P / HollywoodCam 3P on Freecam exit
                MethodInfo exitMethod = AccessTools.Method(controllerType, "SetPlayerToFirstPersonMode", new[] { typeof(Player) });
                if (exitMethod != null)
                {
                    harmony.Patch(
                        exitMethod,
                        postfix: new HarmonyMethod(typeof(ExternalCameraBridge), nameof(OnTerkoizExitFreecamPostfix)));
                }

                hasTerkoizFreecam = true;
                Rendering.Plugin.Log?.LogInfo("ExternalCameraBridge: Adapted Terkoiz.Freecam (v" + info.Metadata.Version + ") for GFL2 Wardrobe & HUD.");
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("ExternalCameraBridge: Terkoiz.Freecam adaptation skipped: " + e.GetBaseException().Message);
            }
        }

        private static void BindHollywoodCam(Harmony harmony)
        {
            if (!Chainloader.PluginInfos.TryGetValue(HollywoodCamGuid, out var info) || info?.Instance == null)
                return;

            try
            {
                Assembly asm = info.Instance.GetType().Assembly;
                Type tpvType = asm.GetType("HollywoodCam.ThirdPersonView", false);
                Type startPatchType = asm.GetType("HollywoodCam.Patches.GameWorldStartedPostfixPatch", false);

                if (tpvType == null)
                    return;

                Type singletonType = typeof(Singleton<>).MakeGenericType(tpvType);
                hcSingletonInstanceProp = singletonType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                hcLocalPlayerField = AccessTools.Field(tpvType, "localPlayer");
                hcThirdPersonEnabledField = AccessTools.Field(tpvType, "_thirdPersonEnabled");
                hcIsViewThirdPersonProp = AccessTools.Property(tpvType, "IsViewThirdPerson");

                // Patch 1: Guard HollywoodCam against HideoutGameWorld / null MainPlayer crash
                if (startPatchType != null)
                {
                    MethodInfo gwStartPostfix = AccessTools.Method(startPatchType, "Postfix", new[] { typeof(GameWorld) });
                    if (gwStartPostfix != null)
                    {
                        harmony.Patch(
                            gwStartPostfix,
                            prefix: new HarmonyMethod(typeof(ExternalCameraBridge), nameof(OnHollywoodGameWorldStartedPrefix)));
                    }
                }

                // Patch 2: Pause HollywoodCam camera controller whenever any FreeCam is active (fixes fatal camera fight!)
                MethodInfo updateCameraMethod = AccessTools.Method(tpvType, "UpdateCamera");
                if (updateCameraMethod != null)
                {
                    harmony.Patch(
                        updateCameraMethod,
                        prefix: new HarmonyMethod(typeof(ExternalCameraBridge), nameof(OnHollywoodUpdateCameraPrefix)));
                }

                // Patch 3: Hide HollywoodCam 3P crosshair during FreeCam, Terkoiz `Numpad *` UI-off, and Wardrobe UI
                MethodInfo drawHudMethod = AccessTools.Method(tpvType, "DrawHud");
                if (drawHudMethod != null)
                {
                    harmony.Patch(
                        drawHudMethod,
                        prefix: new HarmonyMethod(typeof(ExternalCameraBridge), nameof(OnHollywoodDrawHudPrefix)));
                }

                hasHollywoodCam = true;
                Rendering.Plugin.Log?.LogInfo("ExternalCameraBridge: Adapted Janky-HollywoodCam (v" + info.Metadata.Version + ") for GFL2 Wardrobe & FreeCam coexistence.");
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("ExternalCameraBridge: HollywoodCam adaptation skipped: " + e.GetBaseException().Message);
            }
        }

        private static void EnsureFrameState()
        {
            int frame = Time.frameCount;
            if (cachedStateFrame == frame) return;
            cachedStateFrame = frame;

            cachedExtFreecamActive = false;
            cachedExtUiHidden = false;
            cachedExtThirdPersonActive = false;
            cachedExtThirdPersonWanted = false;

            if (hasTerkoizFreecam && fcControllerInstanceField != null)
            {
                try
                {
                    object ctrlObj = fcControllerInstanceField.GetValue(null);
                    if (ctrlObj is UnityEngine.Object unityCtrl && unityCtrl != null)
                    {
                        object scriptObj = fcScriptField.GetValue(ctrlObj);
                        bool scriptActive = scriptObj is UnityEngine.Object unityScript && unityScript != null &&
                                            (bool)fcScriptIsActiveField.GetValue(scriptObj);
                        bool controlsToggled = fcControlsToggledField != null &&
                                               (bool)fcControlsToggledField.GetValue(ctrlObj);
                        cachedExtFreecamActive = scriptActive || controlsToggled;
                        cachedExtUiHidden = fcUiHiddenField != null && (bool)fcUiHiddenField.GetValue(ctrlObj);
                    }
                }
                catch
                {
                    cachedExtFreecamActive = false;
                    cachedExtUiHidden = false;
                }
            }

            if (hasHollywoodCam && hcSingletonInstanceProp != null)
            {
                try
                {
                    object tpvObj = hcSingletonInstanceProp.GetValue(null, null);
                    if (tpvObj is UnityEngine.Object unityTpv && unityTpv != null)
                    {
                        if (hcThirdPersonEnabledField != null)
                            cachedExtThirdPersonWanted = (bool)hcThirdPersonEnabledField.GetValue(tpvObj);

                        Player lp = hcLocalPlayerField != null ? Gfl2Cast.As<Player>(hcLocalPlayerField.GetValue(tpvObj)) : null;
                        if (lp != null && lp.PlayerBody != null && lp.PlayerBody.PointOfView != null)
                        {
                            if (hcIsViewThirdPersonProp != null)
                                cachedExtThirdPersonActive = (bool)hcIsViewThirdPersonProp.GetValue(tpvObj, null);
                            else
                                cachedExtThirdPersonActive = lp.PlayerBody.PointOfView.Value == EPointOfView.ThirdPerson;
                        }
                    }
                }
                catch
                {
                    cachedExtThirdPersonActive = false;
                    cachedExtThirdPersonWanted = false;
                }
            }
        }

        // ===================== HARMONY COEXISTENCE HOOKS =====================

        private static bool OnTerkoizFreecamPatchPrefix()
        {
            if (!Singleton<GameWorld>.Instantiated) return false;
            var world = Singleton<GameWorld>.Instance;
            if (world == null || Gfl2Cast.Is<HideoutGameWorld>(world) || world.MainPlayer == null)
                return false;
            return true;
        }

        private static bool OnHollywoodGameWorldStartedPrefix(GameWorld __0)
        {
            if (__0 == null || Gfl2Cast.Is<HideoutGameWorld>(__0) || __0.MainPlayer == null)
                return false;
            return true;
        }

        private static bool OnHollywoodUpdateCameraPrefix()
        {
            if (IsAnyFreecamActive)
                return false;
            return true;
        }

        private static bool OnHollywoodDrawHudPrefix()
        {
            if (IsAnyFreecamActive || IsAnyUiHidden || WardrobeUI.IsBlockingInput())
                return false;
            return true;
        }

        private static void OnTerkoizEnterFreecamPostfix()
        {
            InvalidateCache();
            DestroyerAppearance.Instance?.ForceImmediateRefresh();
        }

        private static void OnTerkoizExitFreecamPostfix(object __instance, Player __0)
        {
            // Bugfix: Terkoiz.Freecam's SetPlayerToFirstPersonMode does not reset `_controlsToggled`,
            // which would leave IsFreecamActive stuck true if the user had used `Numpad .` earlier!
            if (__instance != null && fcControlsToggledField != null)
            {
                try { fcControlsToggledField.SetValue(__instance, false); } catch { }
            }

            InvalidateCache();

            // When HollywoodCam wants 3P, leave POV as FirstPerson so HollywoodCam's next LateUpdate
            // detects `PointOfView != ThirdPerson` and seamlessly re-applies full 3P rig + nearClipPlane.
            // Otherwise guarantee PlayerBody.PointOfView is cleanly back to FirstPerson (never stuck FreeCamera).
            bool wantExternal3P = IsExternalThirdPersonWanted;
            bool wantInternal3P = false;
            if (!wantExternal3P && !wantInternal3P && __0 != null)
            {
                try
                {
                    if (__0.PlayerBody?.PointOfView != null && __0.PlayerBody.PointOfView.Value != EPointOfView.FirstPerson)
                    {
                        __0.PlayerBody.PointOfView.Value = EPointOfView.FirstPerson;
                        var camCtrl = __0.GetComponent<PlayerCameraController>();
                        if (camCtrl != null) camCtrl.UpdatePointOfView();
                    }
                }
                catch { }
            }

            DestroyerAppearance.Instance?.ForceImmediateRefresh();
        }
    }
}
