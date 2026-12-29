using System;
using System.Reflection;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // The caller authorizes the turn and limits the direction before dispatch.
    // rc4 SetXAngle is stateless. Bind its plain managed receiver once without
    // registering a SAIN player, bot, layer or patch.
    internal sealed class EchelonSainTurn501
    {
        private readonly int thread = Environment.CurrentManagedThreadId;
        private readonly Action<BotOwner, Vector3> applyYaw;

        public EchelonSainTurn501(object activeSain)
        {
            if (activeSain == null) throw new ArgumentNullException(nameof(activeSain));
            var plugin = activeSain.GetType();
            var assembly = plugin.Assembly;
            if (plugin.FullName != "SAIN.SAINPlugin" || assembly.IsDynamic ||
                assembly.GetName().Name != "SAIN" || assembly.GetName().Version != new System.Version(5, 0, 0, 0) ||
                assembly.ManifestModule.ModuleVersionId != new Guid("94467463-e4ba-472c-83e7-2b1f13154adb"))
                throw new NotSupportedException("Unsupported SAIN turn controller.");

            var type = assembly.GetType("SAIN.Classes.PlayerMovementController", true);
            var ctor = type.GetConstructor(Type.EmptyTypes);
            var method = type.GetMethod("SetXAngle", BindingFlags.Public | BindingFlags.Instance |
                BindingFlags.DeclaredOnly, null, new[] { typeof(BotOwner), typeof(Vector3) }, null);
            if (type.BaseType != typeof(object) || ctor == null || ctor.MetadataToken != 0x0600088f ||
                method == null || method.MetadataToken != 0x06000886 || method.IsGenericMethod ||
                method.ReturnType != typeof(void))
                throw new MissingMethodException(type.FullName, "SetXAngle");
            var args = method.GetParameters();
            if (args.Length != 2 || args[0].ParameterType != typeof(BotOwner) ||
                args[1].ParameterType != typeof(Vector3))
                throw new MissingMethodException(type.FullName, "SetXAngle");

            applyYaw = (Action<BotOwner, Vector3>)method.CreateDelegate(
                typeof(Action<BotOwner, Vector3>), ctor.Invoke(Array.Empty<object>()));
        }

        internal bool TryApply(BotOwner owner, Vector3 limitedDirection)
        {
            if (Environment.CurrentManagedThreadId != thread) return false;
            float length = limitedDirection.sqrMagnitude;
            if (!(length >= .998f && length <= 1.002f) ||
                limitedDirection.x * limitedDirection.x + limitedDirection.z * limitedDirection.z < 1e-6f)
                return false;

            BotSteering steering;
            Player player;
            float before;
            try
            {
                if (owner == null || owner.BotState != EBotState.Active ||
                    !EchelonRuntime.TryGetMemberByBot(owner, out var member) || member.IsDowned || !member.IsAlive ||
                    owner.LookedTransform != null) return false;
                steering = owner.Steering;
                player = owner.GetPlayer;
                if (steering == null || steering._blockSteering || player == null ||
                    !Gfl2Ref.Same(player, member.Player) || owner.AimingManager?.CurrentAiming == null)
                    return false;
                before = player.Rotation.x;
            }
            catch { return false; }

            try { applyYaw(owner, limitedDirection); }
            catch
            {
                // A failing external call may already have rotated the actor. Do
                // not hand that same step to a second writer if its result is ambiguous.
                try { return player.Rotation.x != before; }
                catch { return true; }
            }

            // Yaw has been consumed. Retain native pitch limits and never
            // request a fallback yaw when the pitch controller is unavailable.
            try { steering.SetYByDir(limitedDirection); }
            catch { }
            return true;
        }
    }
}
