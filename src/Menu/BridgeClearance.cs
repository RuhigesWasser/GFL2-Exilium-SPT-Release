using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // A resident clip already contains motion on the long strands. Camera IK
        // rotates their parent after sampling. Keep the scalp attachment fixed and
        // aim the hanging section back at its animated endpoint, preserving the
        // authored roll, the bend between joints, and every segment length.
        private sealed class StrandGuide
        {
            internal Transform Joint, Tip;
            internal float Swing, Lateral, Compliance;
            private Quaternion local, world;
            private Vector3 start, end;
            private bool sampled;

            internal void Capture()
            {
                if (!Joint || !Tip) return;
                start = Joint.position;
                end = Tip.position;
                local = Joint.localRotation;
                world = Joint.rotation;
                sampled = true;
            }

            internal void Place(Vector3 right, Vector3 forward, bool allowSwing)
            {
                if (!sampled || !Joint) return;
                var from = end - start;
                var to = end - Joint.position;
                if (from.sqrMagnitude < .001f || to.sqrMagnitude < .001f || Vector3.Dot(from, to) <= 0) return;
                var orientation = Quaternion.FromToRotation(from, to) * world;
                if (allowSwing)
                {
                    orientation = Quaternion.AngleAxis(Lateral, forward) *
                                  Quaternion.AngleAxis(Swing, right) * orientation;
                }
                // The least correction that clears the arm limits stretching
                // across quads shared with the crown and adjacent strands.
                Joint.rotation = Compliance < 1f
                    ? Quaternion.Slerp(Joint.rotation, orientation, Compliance)
                    : orientation;
            }

            internal void Restore()
            {
                if (sampled && Joint) Joint.localRotation = local;
                sampled = false;
            }
        }

        private static void BindLook(SpawnedDollActor actor)
        {
            var gaze = actor.Sight;
            if (gaze == null) return;
            var motion = actor.MotionInstance;
            var key = motion?.GetType().GetProperty("SourceModel", AllFlags)?.GetValue(motion) as string;
            if (string.IsNullOrEmpty(key)) return;
            if (LookWeights.TryGetValue(key, out var weights)) gaze.Weights = weights;
            if (!StrandFits.TryGetValue(key, out var data)) return;
            Transform Joint(string name) => actor.JointIndex.TryGetValue(name, out int i) &&
                (uint)i < actor.Joints.Length ? actor.Joints[i] : null;
            var guides = new List<StrandGuide>();
            foreach (var fit in data)
            {
                Transform root = Joint(fit.Start), end = Joint(fit.End);
                if (!root || !end || !root.IsChildOf(gaze.Head) || !end.IsChildOf(root)) continue;
                guides.Add(new StrandGuide { Joint = root, Tip = end, Swing = fit.Swing, Lateral = fit.Lateral, Compliance = fit.Compliance });
            }
            gaze.Guides = guides.ToArray();
            gaze.LeftArm = Joint("Shoulder_L");
            gaze.RightArm = Joint("Shoulder_R");
        }

        private static void PlaceStrands(SpawnedDollActor actor)
        {
            var g = actor?.Sight;
            if (g?.Guides == null || !g.LeftArm || !g.RightArm || !g.Root || actor.Resident == null) return;
            var right = Vector3.ProjectOnPlane(g.RightArm.position - g.LeftArm.position, g.Root.up).normalized;
            if (right.sqrMagnitude < .9f) return;
            var forward = Vector3.Cross(right, g.Root.up);
            foreach (var guide in g.Guides) guide.Place(right, forward, !actor.Resident.InWatch);
        }

        private struct StrandFit
        {
            internal readonly string Start, End;
            internal readonly float Swing, Lateral, Compliance;
            internal StrandFit(string start, string end, float swing, float lateral, float compliance = 1f)
            {
                Start = start; End = end; Swing = swing; Lateral = lateral; Compliance = compliance;
            }
        }
    }
}
