using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using Il2CppInterop.Runtime.InteropTypes;

namespace Gfl2.Destroyer
{
    // Read an existing hostile's contact only while BigBrain is running a SAIN combat layer.
    // Never create a contact, query hidden positions, write GoalEnemy or override the fire lane.
    internal sealed class EchelonSainSight501
    {
        private readonly Func<BotOwner, object> activeLayer;
        private readonly Type solo, squad;
        private readonly MethodInfo getSain;
        private readonly PropertyInfo botOwner, botActive, controller, enemies, wasValid, player, info, visible, line;
        private readonly Action<string> observe;
        private readonly int ownerThread = Environment.CurrentManagedThreadId;
        private int confirmed, vetoed, fallback;
        private static bool Same(object saved, Il2CppObjectBase current) =>
            saved is Il2CppObjectBase known && current != null && current.Pointer != IntPtr.Zero && known.Pointer == current.Pointer;

        internal EchelonSainSight501(Action<string> observation)
        {
            observe = observation;
            Type Sain(string name) => EchelonSainCompatibility501.Find("SAIN", name) ?? throw new TypeLoadException(name);
            const BindingFlags fields = BindingFlags.Public | BindingFlags.Instance;
            PropertyInfo Read(Type type, string name, Type result)
            {
                var p = type.GetProperty(name, fields);
                if (p?.GetMethod == null || p.PropertyType != result || p.GetIndexParameters().Length != 0)
                    throw new MissingMemberException(type.FullName, name);
                return p;
            }
            var manager = EchelonSainCompatibility501.Find("DrakiaXYZ-BigBrain", "DrakiaXYZ.BigBrain.Brains.BrainManager");
            const BindingFlags lookup = BindingFlags.Public | BindingFlags.Static;
            var layerMethod = manager?.GetMethod("GetActiveLayer", lookup, null, new[] { typeof(BotOwner) }, null);
            if (layerMethod?.ReturnType != typeof(object) || layerMethod.IsGenericMethod ||
                layerMethod.GetParameters()[0].ParameterType != typeof(BotOwner)) throw new MissingMethodException();
            activeLayer = (Func<BotOwner, object>)layerMethod.CreateDelegate(typeof(Func<BotOwner, object>));
            solo = Sain("SAIN.Layers.Combat.Solo.CombatSoloLayer");
            squad = Sain("SAIN.Layers.Combat.Squad.CombatSquadLayer");
            var component = Sain("SAIN.Components.BotComponent");
            getSain = Sain("SAIN.SAINEnableClass").GetMethod("GetSAIN", lookup, null,
                new[] { typeof(IPlayer), component.MakeByRefType() }, null);
            if (getSain == null || getSain.IsGenericMethod || getSain.ReturnType != typeof(bool) ||
                getSain.GetParameters()[0].ParameterType != typeof(IPlayer) ||
                getSain.GetParameters()[1].ParameterType != component.MakeByRefType() ||
                !getSain.GetParameters()[1].IsOut)
                throw new MissingMethodException();
            const string enemyTypes = "SAIN.SAINComponent.Classes.EnemyClasses.";
            var ctrl = Sain(enemyTypes + "SAINEnemyController");
            var enemy = Sain(enemyTypes + "Enemy");
            botOwner = Read(component, "BotOwner", typeof(BotOwner));
            botActive = Read(component, "BotActive", typeof(bool));
            controller = Read(component, "EnemyController", ctrl);
            enemies = Read(ctrl, "Enemies", typeof(Dictionary<,>).MakeGenericType(typeof(string), enemy));
            wasValid = Read(enemy, "WasValid", typeof(bool));
            player = Read(enemy, "EnemyPlayer", typeof(Player));
            info = Read(enemy, "EnemyInfo", typeof(EnemyInfo));
            visible = Read(enemy, "IsVisible", typeof(bool));
            line = Read(enemy, "InLineOfSight", typeof(bool));
        }

        // False only vetoes a proposed redirect, never the observer's own original goal.
        internal bool CanSee(BotOwner observer, string profile)
        {
            bool native = false;
            try
            {
                if (observer == null || observer.Pointer == IntPtr.Zero ||
                    !EchelonRuntime.TryGetMember(profile, out var member) || member.Player == null ||
                    member.IsDowned || !member.IsAlive || EchelonRuntime.RoleOf(member) != EchelonRole.Defender)
                    return false;
                var contacts = observer.EnemiesController?.EnemyInfos;
                if (contacts == null || !contacts.TryGetValue(member.Player, out var target) || target == null ||
                    !Same(target.Owner, observer) || !Same(target.Person, member.Player) || !target.IsVisible) return false;
                native = true;
                // SAIN publishes its live contact dictionary on the Unity thread.
                if (Environment.CurrentManagedThreadId != ownerThread) return native;
                var layer = activeLayer(observer);
                if (!solo.IsInstanceOfType(layer) && !squad.IsInstanceOfType(layer)) return native;
                object[] args = { observer, null };
                if (!(getSain.Invoke(null, args) is true) || args[1] == null) return native;
                object bot = args[1];
                if (!Same(botOwner.GetValue(bot), observer) || !(botActive.GetValue(bot) is true)) return native;
                var ec = controller.GetValue(bot);
                if (ec == null || !(enemies.GetValue(ec) is IDictionary known)) return native;
                // GetEnemy and CheckValid can mutate SAIN's cache. Only read its managed dictionary.
                object record = known[profile];
                if (record == null || !(wasValid.GetValue(record) is true) ||
                    !Same(player.GetValue(record), member.Player) || !Same(info.GetValue(record), target)) return native;
                bool seen = visible.GetValue(record) is true && line.GetValue(record) is true;
                if (observe != null)
                {
                    if (seen && ++confirmed <= 8) EchelonSainCompatibility501.Trace(observe, "BigBrain combat + SAIN sight confirmed");
                    if (!seen && ++vetoed <= 8) EchelonSainCompatibility501.Trace(observe, "BigBrain combat + SAIN sight withheld");
                }
                return seen;
            }
            catch
            {
                if (observe != null && ++fallback <= 2) EchelonSainCompatibility501.Trace(observe, "Optional sight read unavailable");
                return native;
            }
        }
    }
}
