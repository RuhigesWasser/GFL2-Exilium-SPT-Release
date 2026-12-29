namespace Gfl2.Destroyer
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Reflection.Emit;
    using System.Runtime.InteropServices;
    using System.Security.Cryptography;
    using System.Threading;

    // Cold, optional checks for generated wrappers and the exact published tooling.
    // Keep native layout, version and patch checks at each use site.
    internal static partial class RuntimeContracts501
    {
        internal enum Part { Harmony, Pump, Singleton, Interop, Async, Hostility, Cecil, MonoMod, Unity, Identity, Support }

        internal static bool Matches(Part part, Module module)
        {
            try
            {
                if (module == null || IntPtr.Size != 8 || !BitConverter.IsLittleEndian ||
                    (uint)part >= (uint)Known.Rules.Length) return false;
                if (part == Part.Pump || part == Part.Identity)
                    if (!Known.Player.Check(module)) return false;
                return Known.Rules[(int)part].Check(module);
            }
            catch (Exception) { return false; }
        }

        private static class Known
        {
            internal static readonly Rule Player = new Rule("Assembly-CSharp", "", "A62BB6BB3AC019EE8A6B33C50734BF316867AEEFE9232BC6424B5EBE19F09B63", 98850);
            internal static readonly Rule[] Rules = {
                new Rule("0Harmony", "7c6a454f-9011-4fe3-b0f1-62053a4b598d", "3C20C91EBC9D9B164278D03F06D91BAFAD05C5BA6A7AD40B42082204ECE883A0",
                    211,213,225,226,231,234,235,239,262,264,265,266,267,268,311,339,
                    416,417,1055,1068,1070,1071),
                new Rule("Assembly-CSharp", "", "D5830F7663EABA291704E2751074F022495488D62D2EE7716EA7D11A88F25084",
                    36154,36157,93748,93907,94087,96762,96771,96844,96860,97116,97121,97282,97324,97372,97398,99677,
                    100834,107880,107884,108130,108205,108535,108543,108575,108680,108688,108696,108706,113823,113955,115475,115492,
                    245744,245765,246206,246207,246209,246210,246211,246212,246213,246215,246217,246219,246220,246222),
                new Rule("Comfort", "", "FEE0DCE6AF6C0155021689B17E69B670334B66C39D3A4EAC2B85CC61F26DDCA7",
                    350,351,352),
                new Rule("Il2CppInterop.Runtime", "7b6d5435-28b2-4897-ba88-fc246eb31f8d", "A7236B525F1D8A5049D1E4088DB903B016F9B3E33E8149BF6785E23C5A635BA7",
                    26,28,29,129,220,235,285,1173,1178,1179,1187,1189,1195,1200,1201,1255,
                    1261,1262,1267,1268,1269,1270),
                new Rule("Il2Cppmscorlib", "", "22FBC120CD46ED8953D206CFFE39C3CA0216B1081C86291347C13314F19D5E50",
                    3248,3249,3250,3251,3252,3253,3665,3666,3668,3669,3670,3671,3672,3673,3674,3675,
                    4223,4248,5418,5428,6264,6265,6297,6307,6440,6451,6459,6465,6467,7018,7024,7207,
                    7208,7437,7441,7459,7460,7462,7478,7479,7480,7486,7496,7498,7500,7502,7506,7508,
                    7587,7620,7674,8060,8061,8062,8063,8064,8065,8183,8184,8185,8186,8187,8188,8189,
                    8190,8191,8194,8196,8201,8211,8252,8261,8262,8263,8283,8285,8291,8293,8313,8550,
                    8556,12120,12124,12131,12133,12139,12153,12155,14909,14913,15151,15152,15157,15158,15159,15221,
                    15222,15227,15228,15229,15230,15238,15868,15871,20312,20321,20338,20380,20469,20471,20472,20482,
                    20488,20494,24820,24822,24825,24827,25832,25834,25835),
                new Rule("Assembly-CSharp", "", "1C73783C07F94BB45C6AD370E300EA853D8300AF582F18F5623ACC1CB2B4F06B",
                    29110,29123,29361,29363,29364,29370,29371,29372,29373,29374,29376),
                new Rule("Mono.Cecil", "c414a22b-e4e3-4905-a6f8-4ca9c84317c4", "3A6B3311A613CB6FA687FCF2ADAFDC9BEE76160B058823A2EA0EAD8949AD301A",
                    24,25,66,1049,1294,1296,1297,1303,1401,1499,1506,1726,1728,1731,1732,1735,
                    1736,1739,1740,1743,1744,1747,1748,1824,2691,2693,2694,2729,2772,3022,3025),
                new Rule("MonoMod.Utils", "d8713a93-e588-4cdd-bb22-b6fc6460839b", "344B9319F594F6C4853765F2700C108211AB3577822A6EEC97953F8A5AA03710",
                    1096,1102,1103,1104,1110,1111),
                new Rule("UnityEngine.CoreModule", "", "C9F959D52895304793D435995EEA6658D18C0E727C807EFAC8DEEFF363F7B043",
                    9406,9412,9413,9414,9416,9451,9452,9485),
                new Rule("Assembly-CSharp", "", "674CDD01316A7FE3C125C68A47CF2DA36774D67F66E4B16319A2309B8CDD4C8D",
                    92765,92781,99423,99455,152038,152078,153424,153445),
                new Rule("Il2CppInterop.HarmonySupport", "09657ff1-be5c-4df3-8111-1b6bea15d192", "FBEA2393B20FDA24845060DD171D59072E0D11DE191A9B5CB82231C5195B31C3",
                    11,16),
            };
        }

        private sealed class Rule
        {
            private readonly string name, fixedMvid, expected;
            private readonly int[] methods;
            private Module accepted;
            private int state;

            internal Rule(string name, string fixedMvid, string expected, params int[] methods)
            {
                this.name = name;
                this.fixedMvid = fixedMvid;
                this.expected = expected;
                this.methods = methods;
            }

            internal bool Check(Module module)
            {
                int previous = Interlocked.CompareExchange(ref state, 1, 0);
                // Never block a loader, recurse, or reuse a result for another module.
                if (previous != 0) return previous == 2 && ReferenceEquals(module, accepted);
                bool pass = false;
                try
                {
                    if (module.Assembly.IsDynamic || !ReferenceEquals(module.Assembly.ManifestModule, module) ||
                        module.Assembly.GetName().Name != name || module.ModuleVersionId == Guid.Empty ||
                        (fixedMvid.Length != 0 && module.ModuleVersionId != Guid.Parse(fixedMvid)) ||
                        methods.Length == 0 || Fingerprint(module, methods) != expected) return false;
                    accepted = module;
                    pass = true;
                    return true;
                }
                finally { Volatile.Write(ref state, pass ? 2 : 3); }
            }
        }

        private static string Fingerprint(Module module, int[] methods)
        {
            using var w = new ContractWriter();
            var shapes = new HashSet<Type>();
            var references = new HashSet<int>();
            w.Write(module.Assembly.FullName);
            w.Write(module.ScopeName);
            foreach (int row in methods)
            {
                int token = 0x06000000 | row;
                var target = module.ResolveMethod(token);
                if (target.MetadataToken != token || !ReferenceEquals(target.Module, module))
                    throw new InvalidDataException();
                w.Write(token);
                Describe(w, target);
                var type = target.DeclaringType;
                if (shapes.Add(type))
                {
                    w.Write(type.MetadataToken);
                    w.Write((int)type.Attributes);
                    TypeId(w, type.BaseType);
                    var layout = type.StructLayoutAttribute;
                    w.Write(layout?.Pack ?? -1);
                    w.Write(layout?.Size ?? -1);
                }
                var pinvoke = (target.Attributes & MethodAttributes.PinvokeImpl) != 0 ? target.GetCustomAttribute<DllImportAttribute>() : null;
                w.Write(pinvoke != null);
                if (pinvoke != null)
                {
                    w.Write(pinvoke.Value);
                    w.Write(pinvoke.EntryPoint);
                    w.Write((int)pinvoke.CallingConvention);
                    w.Write((int)pinvoke.CharSet);
                    w.Write(pinvoke.SetLastError);
                    w.Write(pinvoke.ExactSpelling);
                    w.Write(pinvoke.PreserveSig);
                }
                var body = target.GetMethodBody();
                w.Write(body != null);
                if (body == null) continue;
                w.Write(body.InitLocals);
                w.Write(body.MaxStackSize);
                w.Write(body.LocalVariables.Count);
                foreach (var local in body.LocalVariables)
                {
                    TypeId(w, local.LocalType);
                    w.Write(local.IsPinned);
                }
                w.Write(body.ExceptionHandlingClauses.Count);
                foreach (var block in body.ExceptionHandlingClauses)
                {
                    w.Write((int)block.Flags);
                    w.Write(block.TryOffset);
                    w.Write(block.TryLength);
                    w.Write(block.HandlerOffset);
                    w.Write(block.HandlerLength);
                    if (block.Flags == ExceptionHandlingClauseOptions.Clause) TypeId(w, block.CatchType);
                    if (block.Flags == ExceptionHandlingClauseOptions.Filter) w.Write(block.FilterOffset);
                }
                var bytes = body.GetILAsByteArray();
                w.Write(bytes.Length);
                w.Write(bytes);
                Bindings(w, target, bytes, references);
            }
            return w.Digest();
        }

        private sealed class ContractWriter : BinaryWriter
        {
            internal readonly Dictionary<Type, int> Types = new Dictionary<Type, int>();
            internal ContractWriter() : base(new MemoryStream(8192)) { }
            internal string Digest()
            {
                Flush();
                var data = (MemoryStream)BaseStream;
                return Convert.ToHexString(SHA256.HashData(data.GetBuffer().AsSpan(0, checked((int)data.Length))));
            }
        }

        private static void TypeId(ContractWriter w, Type t)
        {
            if (t == null) { w.Write(0); return; }
            if (w.Types.TryGetValue(t, out int id)) { w.Write(id); return; }
            id = w.Types.Count + 1;
            w.Types.Add(t, id);
            w.Write(-id);
            w.Write(t.Assembly.FullName);
            w.Write(t.FullName ?? t.ToString());
        }

        private static void Describe(ContractWriter w, MemberInfo item)
        {
            w.Write((int)item.MemberType);
            w.Write(item.MetadataToken);
            w.Write(item.Name);
            TypeId(w, item.DeclaringType);
            if (item is Type type) TypeId(w, type);
            else if (item is FieldInfo field)
            {
                w.Write((int)field.Attributes);
                TypeId(w, field.FieldType);
            }
            else if (item is MethodBase method)
            {
                w.Write((int)method.Attributes);
                w.Write((int)method.GetMethodImplementationFlags());
                w.Write((int)method.CallingConvention);
                TypeId(w, (method as MethodInfo)?.ReturnType);
                var generics = method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes;
                w.Write(generics.Length);
                foreach (var a in generics) TypeId(w, a);
                var parameters = method.GetParameters();
                w.Write(parameters.Length);
                foreach (var p in parameters)
                {
                    TypeId(w, p.ParameterType);
                    w.Write((int)p.Attributes);
                }
            }
            else throw new InvalidDataException();
        }

        private static class Operands
        {
            internal static readonly Dictionary<short, OperandType> Map = Build();
            private static Dictionary<short, OperandType> Build()
            {
                var map = new Dictionary<short, OperandType>();
                foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                    if (f.GetValue(null) is OpCode op) map[op.Value] = op.OperandType;
                return map;
            }
        }

        // A byte-identical token stream can still refer to different native fields,
        // methods or strings. Include their bindings without invoking game code.
        private static void Bindings(ContractWriter w, MethodBase method, byte[] il, HashSet<int> seen)
        {
            var module = method.Module;
            var owner = method.DeclaringType.GetGenericArguments();
            var generic = method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes;
            int i = 0;
            while (i < il.Length)
            {
                short code = il[i++];
                if (code == 0xfe) code = unchecked((short)(0xfe00 | il[i++]));
                var kind = Operands.Map[code];
                switch (kind)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                    case OperandType.ShortInlineBrTarget: i++; break;
                    case OperandType.InlineVar: i += 2; break;
                    case OperandType.InlineBrTarget:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineI: i += 4; break;
                    case OperandType.InlineR:
                    case OperandType.InlineI8: i += 8; break;
                    case OperandType.InlineSwitch:
                        uint count = BitConverter.ToUInt32(il, i);
                        i = checked(i + 4 + (int)count * 4);
                        break;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                        int token = BitConverter.ToInt32(il, i);
                        i += 4;
                        // The raw token and its context are always included in the IL
                        // and owner signature. Hash each metadata entry on its first use.
                        if (!seen.Add(token)) break;
                        w.Write(token);
                        if (kind == OperandType.InlineString) w.Write(module.ResolveString(token));
                        else if (kind == OperandType.InlineSig)
                        {
                            var signature = module.ResolveSignature(token);
                            w.Write(signature.Length);
                            w.Write(signature);
                        }
                        else Describe(w, module.ResolveMember(token, owner, generic));
                        break;
                    default: throw new InvalidDataException();
                }
            }
            if (i != il.Length) throw new InvalidDataException();
        }
    }
}
