using System;
using System.Reflection;
using BepInEx.Bootstrap;
using EFT.Airdrop;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.SynchronizableObjects;
using HarmonyLib;

namespace Gfl2.Destroyer
{
    internal static class CompassAirdropBridge
    {
        internal const string PluginGuid = "com.kmyuhkyuk.GamePanelHUDCompass";
        [ThreadStatic] private static AirdropSynchronizableObject landing;
        private static MethodInfo getModel;
        private static FieldInfo showStatic;

        internal static void Install(Harmony harmony)
        {
            return;
        }

        internal static void InstallFor(Harmony harmony, Type compass)
        {
            // KmyTarkovReflection supplies null for the old field name on EFT 4.1.6.
            // Leave versions with a working binding alone.
            var callback = AccessTools.DeclaredMethod(compass, "RaycastGround", new[] { typeof(AirdropSynchronizableObject) });
            if (callback == null || !callback.IsStatic ||
                callback.GetParameters()[0].Name != "___airdropSynchronizableObject_0" ||
                AccessTools.Field(typeof(ClientAirDrop), "airdropSynchronizableObject_0") != null) return;
            var surface = AccessTools.DeclaredMethod(typeof(ClientAirDrop), "CheckSurface", Type.EmptyTypes);
            var model = compass.Assembly.GetType("GamePanelHUDCompass.Models.CompassStaticHUDModel", true);
            getModel = AccessTools.PropertyGetter(model, "Instance");
            showStatic = AccessTools.Field(model, "ShowStatic");
            if (surface == null || getModel == null || showStatic == null ||
                AccessTools.Field(typeof(ClientAirDrop), "_syncObject")?.FieldType != typeof(AirdropSynchronizableObject))
                throw new MissingMemberException("Unsupported airdrop or compass binding");

            harmony.Patch(callback, prefix: new HarmonyMethod(typeof(CompassAirdropBridge), nameof(PrepareMarker)));
            harmony.Patch(surface,
                prefix: new HarmonyMethod(typeof(CompassAirdropBridge), nameof(BeginLanding)),
                finalizer: new HarmonyMethod(typeof(CompassAirdropBridge), nameof(EndLanding)));
        }

        // The compass is a CheckSurface postfix. Scope the fallback to this invocation,
        // including nested callbacks, and restore it even if another patch throws.
        private static void BeginLanding(AirdropSynchronizableObject ____syncObject, out AirdropSynchronizableObject __state)
        {
            __state = landing;
            landing = ____syncObject;
        }

        private static void EndLanding(AirdropSynchronizableObject __state) => landing = __state;

        private static bool PrepareMarker(ref AirdropSynchronizableObject __0)
        {
            if (ReferenceEquals(__0, null)) __0 = landing;
            if (__0 == null) return false;
            var container = __0.GetComponentInChildren<LootableContainer>();
            if (container == null || !Gfl2Cast.Is<SearchableItem>(container.ItemOwner?.RootItem)) return false;
            var model = getModel.Invoke(null, null);
            return model != null && showStatic.GetValue(model) is Delegate;
        }
    }
}
