using System;
using Section = Gfl2.Destroyer.RuntimeContracts501.Part;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using HarmonyLib.Public.Patching;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Mono.Cecil;
using MonoMod.Utils;
using Result = HostilityEvaluationResult;
using Emit = System.Reflection.Emit;

namespace Gfl2.Destroyer
{
    // The default IL2CPP patcher copies these by-value results into a native
    // return buffer and boxes each native input afresh. Only its private,
    // read-only managed conversions may share a wrapper. No decision is cached.
    internal static class HostilityValues
    {
        private const string AdapterOwner = "local.gfl2.wardrobe.valueinput";
        private sealed class Attempt
        {
            internal string Owner;
            internal MethodInfo Target, Prefix, Postfix, Map, Emitter, Bridge;
            internal Type Patcher;
            internal bool Applied;
        }

        [ThreadStatic] private static Attempt installing;
        private static volatile bool verified;
        private static int mainThread;
        private static volatile Result[] slots = new Result[256];

        internal static void Clear() => slots = new Result[256];
        internal static void Reset()
        {
            verified = false;
            mainThread = 0;
            Clear();
        }

        private static void Warn(string stage, Exception error)
        {
            try { Rendering.Plugin.Log?.LogWarning("[GFL2] Hostility adapter " + stage + " (" + error.GetType().Name + ")"); }
            catch { }
        }


        private static bool MatchesRuntime()
        {
            if (IntPtr.Size != 8 || !BitConverter.IsLittleEndian ||
                !RuntimeContracts501.Matches(Section.Hostility, typeof(Result).Module) ||
                !RuntimeContracts501.Matches(Section.Interop, typeof(IL2CPP).Module) ||
                !RuntimeContracts501.Matches(Section.Harmony, typeof(Harmony).Module) ||
                !RuntimeContracts501.Matches(Section.MonoMod, typeof(DynamicMethodDefinition).Module) ||
                !RuntimeContracts501.Matches(Section.Cecil, typeof(GenericInstanceMethod).Module) ||
                Enum.GetUnderlyingType(typeof(BotHostilityStatus)) != typeof(int))
                return false;
            RuntimeHelpers.RunClassConstructor(typeof(Result).TypeHandle);
            IntPtr klass = Il2CppClassPointerStore<Result>.NativeClassPtr;
            uint alignment = 0;
            if (klass == IntPtr.Zero || IL2CPP.il2cpp_class_value_size(klass, ref alignment) != 16 || alignment != 8) return false;
            int Offset(string field)
            {
                var f = typeof(Result).GetField("NativeFieldOffset_" + field, BindingFlags.NonPublic | BindingFlags.Static);
                return f == null ? -1 : (int)f.GetValue(null);
            }
            var check = new Result(BotHostilityStatus.Warn, "gfl2.verified");
            var ptr = check.Pointer;
            var raw = IL2CPP.il2cpp_object_unbox(ptr);
            int off = checked((int)(raw.ToInt64() - ptr.ToInt64()));
            bool ok = off == 16 && Offset("Hostility") == off && Offset("Rule") == off + 8 &&
                      Marshal.ReadInt32(raw) == (int)BotHostilityStatus.Warn &&
                      IL2CPP.Il2CppStringToManaged(Marshal.ReadIntPtr(raw, 8)) == "gfl2.verified" &&
                      check.Rule == "gfl2.verified";
            GC.KeepAlive(check);
            return ok;
        }

        private static Result ForReturn(IntPtr ptr) => GetBox(ptr, false);
        private static Result ForInput(IntPtr ptr) => GetBox(ptr, true);
        private static Result Fresh(IntPtr box, bool input) => input
            ? Il2CppObjectBase.WrapValueBox<Result>(box) : new Result(box);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CanReuse(IntPtr ptr)
            => verified && Environment.CurrentManagedThreadId == mainThread && unchecked((ulong)ptr.ToInt64()) >= 65536;

        private static Result GetBox(IntPtr ptr, bool input)
        {
            // A reset can occur reentrantly during a wrapper allocation. Never
            // publish an earlier generation's reference into the replacement table.
            var table = slots;
            if (!CanReuse(ptr))
                return Fresh(ptr, input);

            int index = -1;
            bool enemy;
            try
            {
                var raw = IL2CPP.il2cpp_object_unbox(ptr);
                long first = Marshal.ReadInt64(raw);
                int state = unchecked((int)first);
                enemy = state == (int)BotHostilityStatus.Enemy;
                // Preserve the existing isolation for Enemy arguments. Shared
                // result wrappers are read-only, including in evaluation postfixes.
                if (!input || !enemy)
                {
                    long rule = Marshal.ReadInt64(raw, 8);
                    index = unchecked(((int)(rule >> 4) * 23 + state * 53) & (table.Length - 1));
                    var saved = table[index];
                    if (!ReferenceEquals(saved, null))
                    {
                        var old = IL2CPP.il2cpp_object_unbox(saved.Pointer);
                        // The trampoline copies 16 bytes, including the padding.
                        if (Marshal.ReadInt64(old) == first && Marshal.ReadInt64(old, 8) == rule)
                        {
                            return saved;
                        }
                    }
                }
            }
            catch (Exception error)
            {
                Reset();
                var original = Fresh(ptr, input);
                Warn("conversion disabled", error);
                return original;
            }

            // Wrap exactly once, before doing anything that can run a logger.
            var created = Fresh(ptr, input);
            if (index >= 0) table[index] = created;
            return created;
        }

        // The installation pre-check alone is not atomic with Harmony.Patch.
        // Recheck the live patch lists inside the emission lock as well.
        internal static bool Exclusive(MethodBase target, string owner, MethodInfo prefix, MethodInfo postfix, MethodInfo transpiler)
        {
            var p = Harmony.GetPatchInfo(target);
            static bool Exact(IList<Patch> group, string id, MethodInfo expected)
                => expected == null ? group.Count == 0 :
                   group.Count == 1 && group[0].owner == id && group[0].PatchMethod == expected;
            return p != null && p.Finalizers.Count == 0 && p.ILManipulators.Count == 0 &&
                   Exact(p.Prefixes, owner, prefix) && Exact(p.Postfixes, owner, postfix) &&
                   Exact(p.Transpilers, owner, transpiler);
        }

        private static bool OwnGeneration(Attempt a)
            => PatchManager.GetMethodPatcher(a.Target)?.GetType() == a.Patcher &&
               Exclusive(a.Target, a.Owner, a.Prefix, a.Postfix, a.Map);

        // Any later re-patch runs the original conversion, even if it restores
        // our exact patch list. A managed caller never receives a cached proxy.
        private static IEnumerable<CodeInstruction> MapReturn(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var a = installing;
            if (a == null || a.Target != __originalMethod || a.Map == null || a.Applied) return instructions;
            try
            {
                if (!OwnGeneration(a)) return instructions;
                var code = new List<CodeInstruction>(instructions);
                var expected = typeof(Result).GetConstructor(new[] { typeof(IntPtr) });
                int match = -1;
                for (int i = 0; i < code.Count; i++)
                    if (code[i].opcode == Emit.OpCodes.Newobj && expected != null && Equals(code[i].operand, expected))
                    {
                        if (match != -1) return code;
                        match = i;
                    }
                var next = AccessTools.DeclaredMethod(typeof(HostilityValues), nameof(ForReturn));
                if (match < 0 || next == null) return code;
                code[match].opcode = Emit.OpCodes.Call;
                code[match].operand = next;
                a.Applied = true;
                return code;
            }
            catch (Exception error) { Warn("return conversion skipped", error); return instructions; }
        }

        // Harmony's managed transpiler never sees the native input conversion.
        // Inspect only the local generator result created for this installation.
        private static void InputBridge(MethodPatcher __instance, DynamicMethodDefinition __result)
        {
            var a = installing;
            if (a == null || a.Emitter == null || a.Applied || __result == null ||
                __instance?.Original != a.Target || __instance.GetType() != a.Patcher) return;
            try
            {
                if (!OwnGeneration(a) || !Exclusive(a.Emitter, AdapterOwner, null, a.Bridge, null)) return;
                Mono.Cecil.Cil.Instruction site = null;
                foreach (var ins in __result.Definition.Body.Instructions)
                {
                    if (ins.OpCode != Mono.Cecil.Cil.OpCodes.Call ||
                        !(ins.Operand is GenericInstanceMethod method) ||
                        method.Name != nameof(Il2CppObjectBase.WrapValueBox) ||
                        method.DeclaringType.FullName != typeof(Il2CppObjectBase).FullName ||
                        method.GenericArguments.Count != 1 || method.GenericArguments[0].FullName != typeof(Result).FullName ||
                        method.HasThis || method.Parameters.Count != 1 ||
                        method.Parameters[0].ParameterType.FullName != typeof(IntPtr).FullName) continue;
                    if (site != null) return;
                    site = ins;
                }
                if (site == null) return;
                var replacement = AccessTools.DeclaredMethod(typeof(HostilityValues), nameof(ForInput));
                if (replacement == null) return;
                var imported = __result.Definition.Module.ImportReference(replacement);
                if (imported == null) return;
                site.Operand = imported;
                a.Applied = true;
            }
            catch (Exception error) { Warn("input conversion skipped", error); }
        }

        private static bool Empty(MethodInfo target) => (Harmony.GetPatchInfo(target)?.Owners.Count ?? 0) == 0;

        private static Attempt Prepare(Harmony h, MethodInfo target, HarmonyMethod prefix, HarmonyMethod postfix)
        {
            if (installing != null || !Empty(target) || prefix?.method == null || (postfix != null && postfix.method == null))
                return null;
            // Both EvaluateHostility overloads can now have a postfix. Only
            // UpdatePlayerHostilityCollection consumes an input value box.
            bool input = target.DeclaringType == typeof(BotGroupHostility);
            var args = target.GetParameters();
            if (target.IsStatic || args.Length != 2) return null;
            if (input)
            {
                if (postfix == null ||
                    target.Name != nameof(BotGroupHostility.UpdatePlayerHostilityCollection) ||
                    args[0].ParameterType != typeof(EFT.IPlayer) || args[1].ParameterType != typeof(Result) ||
                    target.ReturnType != typeof(bool)) return null;
            }
            else if (target.DeclaringType != typeof(BotHostilityService) ||
                     target.Name != nameof(BotHostilityService.EvaluateHostility) ||
                     args[0].ParameterType != typeof(BotGroupInnerHostilityData) ||
                     (args[1].ParameterType != typeof(BotHostilityData) && args[1].ParameterType != typeof(PlayerHostilityData)) ||
                     target.ReturnType != typeof(Result)) return null;

            var type = PatchManager.GetMethodPatcher(target)?.GetType();
            if (type?.FullName != "Il2CppInterop.HarmonySupport.Il2CppDetourMethodPatcher" ||
                !RuntimeContracts501.Matches(Section.Support, type.Module) ||
                (!verified && !MatchesRuntime())) return null;

            var a = new Attempt { Owner = h.Id, Target = target, Prefix = prefix.method, Postfix = postfix?.method, Patcher = type };
            if (input)
            {
                a.Emitter = AccessTools.DeclaredMethod(type, "GenerateNativeToManagedTrampoline", new[] { typeof(MethodInfo) });
                a.Bridge = AccessTools.DeclaredMethod(typeof(HostilityValues), nameof(InputBridge));
                if (a.Emitter == null || a.Emitter.ReturnType != typeof(DynamicMethodDefinition) ||
                    a.Emitter.IsStatic || a.Bridge == null || !Empty(a.Emitter)) return null;
            }
            else
            {
                a.Map = AccessTools.DeclaredMethod(typeof(HostilityValues), nameof(MapReturn));
                if (a.Map == null) return null;
            }
            if (!verified) mainThread = Environment.CurrentManagedThreadId;
            if (mainThread != Environment.CurrentManagedThreadId) return null;
            verified = true;
            return a;
        }

        internal static void Install(Harmony h, MethodInfo target, HarmonyMethod prefix, HarmonyMethod postfix = null)
        {
            Attempt a = null;
            try { a = Prepare(h, target, prefix, postfix); }
            catch (Exception error) { Warn("guard failed", error); }
            if (a != null)
            {
                Harmony temporary = null;
                bool attempted = false;
                try
                {
                    try
                    {
                        if (a.Emitter != null)
                        {
                            temporary = new Harmony(AdapterOwner);
                            temporary.Patch(a.Emitter, postfix: new HarmonyMethod(a.Bridge));
                        }
                        installing = a;
                        attempted = true;
                        h.Patch(target, prefix: prefix, postfix: postfix,
                            transpiler: a.Map != null ? new HarmonyMethod(a.Map) : null);
                    }
                    finally
                    {
                        installing = null;
                        if (temporary != null)
                        {
                            try { temporary.Unpatch(a.Emitter, a.Bridge); }
                            catch (Exception error)
                            {
                                Warn("retrying temporary detachment", error);
                                temporary.Unpatch(a.Emitter, a.Bridge);
                            }
                        }
                    }
                    return;
                }
                catch (Exception error)
                {
                    // Harmony records the methods before compiling its trampoline.
                    // Remove only our registration on this target before retrying.
                    Warn("retrying original patch", error);
                    if (attempted)
                    {
                        try { h.Unpatch(target, HarmonyPatchType.All, h.Id); }
                        catch (Exception cleanup)
                        {
                            Warn("registration cleanup failed", cleanup);
                            if (Harmony.GetPatchInfo(target)?.Owners.Contains(h.Id) == true) throw;
                        }
                    }
                }
            }
            h.Patch(target, prefix: prefix, postfix: postfix);
        }
    }
}
