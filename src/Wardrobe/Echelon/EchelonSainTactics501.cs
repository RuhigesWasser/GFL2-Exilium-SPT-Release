namespace Gfl2.Destroyer
{
    using System;
    using System.Reflection;
    using UnityEngine;

    // Geometry queries only. No player, SAIN bot, combat layer, mover or cover claim
    // is created. Bind once to the inspected rc4 build; other builds stay native.
    internal sealed class EchelonSainTactics501
    {
        internal delegate bool SightQuery(Vector3 point, Vector3 known, out float pose);
        private readonly SightQuery sight;
        private readonly Func<Vector3, Vector3, bool> cover;
        private readonly Func<Vector3, Vector3, Vector3, float, bool> near;
        private readonly Action<string> warn;
        private readonly int thread = Environment.CurrentManagedThreadId;
        private bool failed;

        internal static EchelonSainTactics501 Active;
        internal bool Available => !failed && Environment.CurrentManagedThreadId == thread;

        internal EchelonSainTactics501(object plugin, Action<string> warning)
            : this(VerifiedAssembly(plugin), warning) { }

        private static Assembly VerifiedAssembly(object plugin)
        {
            var type = plugin?.GetType();
            if (type?.FullName != "SAIN.SAINPlugin") throw new NotSupportedException("No active SAIN.");
            return type.Assembly;
        }

        private EchelonSainTactics501(Assembly assembly, Action<string> warning)
        {
            if (assembly.IsDynamic || assembly.GetName().Name != "SAIN" ||
                assembly.GetName().Version != new Version(5, 0, 0, 0) ||
                assembly.ManifestModule.ModuleVersionId != new Guid("94467463-e4ba-472c-83e7-2b1f13154adb"))
                throw new NotSupportedException("Unrecognized SAIN tactics build.");

            const string root = "SAIN.SAINComponent.";
            var v = typeof(Vector3);
            T Bind<T>(string owner, string name, int token, params Type[] args) where T : Delegate
            {
                var target = assembly.GetType(root + owner, true);
                var method = target.GetMethod(name, BindingFlags.Static | BindingFlags.DeclaredOnly |
                    BindingFlags.NonPublic | BindingFlags.Public, null, args, null);
                if (method == null || method.IsGenericMethod || method.MetadataToken != token ||
                    method.ReturnType != typeof(bool) || (typeof(T) == typeof(SightQuery) && !method.GetParameters()[2].IsOut))
                    throw new MissingMethodException(target.FullName, name);
                return (T)method.CreateDelegate(typeof(T));
            }
            sight = Bind<SightQuery>("Classes.Tactics.SquadCombatClass", "SightFrom",
                0x0600123b, v, v, typeof(float).MakeByRefType());
            cover = Bind<Func<Vector3, Vector3, bool>>("Classes.Tactics.DoorTacticClass", "HasSceneCover",
                0x060011f7, v, v);
            near = Bind<Func<Vector3, Vector3, Vector3, float, bool>>("SubComponents.CoverFinder.CoverAnalyzer",
                "IsPositionNearLineSegment", 0x06000ce3, v, v, v, typeof(float));
            warn = warning;
        }

        private void Disable(Exception ex)
        {
            failed = true;
            try { warn?.Invoke("[GFL2-Echelon] Native position selection restored: " + ex.GetType().Name); }
            catch { }
        }

        // Distances in this SAIN method are squared. Only prefer a different
        // route; never strand an escort if the sole safe path is close to a foe.
        internal bool CrossesContact(Vector3 known, Vector3 from, Vector3 to)
        {
            if (!Available) return false;
            try { return near(known, from, to, .5f); }
            catch (Exception ex) { Disable(ex); return false; }
        }

        internal int Score(Vector3 goal, Vector3 known, bool crossesContact)
        {
            if (!Available) return 0;
            try
            {
                // The mover arrives standing. A crouch-only or side-only report
                // does not imply an open shot here. Even a standing result needs
                // an independent projected barrel check against our solid mask.
                int grade = 0;
                if (sight(goal, known, out float pose))
                {
                    if (pose == 1f && !Physics.Linecast(goal + Vector3.up * 1.35f, known + Vector3.up * 1.25f,
                            EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore))
                        grade = cover(goal, known) ? 4 : 3;
                    else if (pose == .8f) grade = 1;
                }
                return crossesContact ? grade - 5 : grade;
            }
            catch (Exception ex) { Disable(ex); return 0; }
        }
    }

    // A single synchronous planning pass. Keep at most the original three legal
    // alternatives and try the next one if EFT refuses the preferred route.
    internal struct EchelonPositionPlan501
    {
        private readonly EchelonSainTactics501 queries;
        private struct Option { internal Vector3 Goal; internal int Score; }
        private Option a, b, c;
        private int count, tried;

        internal EchelonPositionPlan501(bool visible) : this()
        {
            var active = EchelonSainTactics501.Active;
            if (visible && active?.Available == true) queries = active;
        }

        internal bool Enabled => queries != null && queries.Available;
        internal readonly bool Crosses(Vector3 known, Vector3 from, Vector3 to) =>
            queries != null && queries.CrossesContact(known, from, to);

        // Stop at the first best possible result. A failed adapter restores the
        // exact input order, including earlier candidates already evaluated.
        internal bool WantMore(Vector3 goal, Vector3 known, bool crosses)
        {
            if (count >= 3) return false;
            var option = new Option { Goal = goal, Score = Enabled ? queries.Score(goal, known, crosses) : 0 };
            if (count == 0) a = option;
            else if (count == 1) b = option;
            else c = option;
            ++count;
            return Enabled && count < 3 && option.Score < 4;
        }

        internal bool Take(out Vector3 goal, out bool changed)
        {
            int best = -1;
            int score = int.MinValue;
            goal = default;
            bool rank = Enabled;
            for (int i = 0; i < count; i++)
            {
                if ((tried & (1 << i)) != 0) continue;
                var option = i == 0 ? a : i == 1 ? b : c;
                if (rank && option.Score <= score) continue;
                goal = option.Goal;
                best = i;
                score = option.Score;
                if (!rank) break;
            }
            changed = rank && best > 0 && (tried & 1) == 0;
            if (best < 0) return false;
            tried |= 1 << best;
            return true;
        }
    }
}
