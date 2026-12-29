using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using BonePalette = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Transform>;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        // A failed second solve for a late camera must invalidate the first one.
        private int completedHandFrame = -1;
        internal bool ReadyForShadow(Player actor) =>
            player == actor && Valid && completedHandFrame == Time.frameCount;

        internal string ShadowJoint(int index) => shape.SourceNames[index];
    }

    public sealed partial class DestroyerAppearance
    {
        // Only the local body in ShadowsOnly mode uses this palette. Never feed a
        // view-model correction into the player's animated bones, hitboxes or IK.
        private HeldShadow heldShadow;

        private void ReleaseHeldShadow()
        {
            var previous = heldShadow;
            heldShadow = null;
            try { previous?.Dispose(); }
            catch (Exception ex) { WarnOnce("held-shadow-restore:" + ex.GetType().Name, "Shadow cleanup: " + ex.Message); }
        }

        private void UpdateHeldShadow(Camera main = null)
        {
            Player player;
            try
            {
                var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                // LateUpdate clears the pass while the wardrobe is open or the
                // world is changing. Do not recreate its palette in pre-skinning.
                if (!world || !Gfl2Ref.Same(world, appearanceWorld) || !isActiveAndEnabled || wardrobe?.IsOpen == true)
                {
                    ReleaseHeldShadow();
                    return;
                }
                player = world.MainPlayer;
                if (!player || !player.IsYourPlayer || !CanShowCommanderView(player) ||
                    !Gfl2Cast.Is<Player.FirearmController>(player.HandsController) || QualitySettings.shadows == ShadowQuality.Disable)
                {
                    heldShadow?.Reset();
                    return;
                }
                var body = player.PlayerBody;
                if (heldShadow != null && !heldShadow.Matches(body)) ReleaseHeldShadow();
                if (heldShadow == null)
                {
                    Change torso = null, hands = null;
                    foreach (var c in changed.Values)
                    {
                        if (c.Owner != body || !c.Renderer || !c.Renderer.enabled || !c.Renderer.gameObject.activeInHierarchy) continue;
                        if (c.Slot == 0 && c.SourceRig != null && c.Binding?.Bones != null &&
                            c.Renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly) torso = c;
                        if (c.Slot == 3 && c.Binding?.Hand != null && c.SourceRig != null) hands = c;
                    }
                    if (torso != null && hands != null && torso.Pack == hands.Pack && torso.SourceRig == hands.SourceRig &&
                        hands.Binding.Hand.ReadyForShadow(player))
                        heldShadow = new HeldShadow(torso, hands);
                }
                heldShadow?.Pose(player);
            }
            catch (Exception ex)
            {
                ReleaseHeldShadow();
                WarnOnce("held-shadow:" + ex.GetType().Name, "Restored original shadow palette: " + ex.Message);
                return;
            }
        }


        private sealed class HeldShadow : IDisposable
        {
            private const int SideCount = FirstPersonHandShape.SideCount;
            private const int Wrist = FirstPersonHandShape.Wrist;
            private const int Elbow = FirstPersonHandShape.Elbow;
            private readonly Change body, hands;
            // The hand mesh uses a different bind basis. Reuse the solved world
            // coordinates but keep a local palette for the body's actual bind poses.
            private readonly Transform[] original, visible;
            // Keep native arrays alive across nested RenderStack cameras. Assigning a
            // managed array to Renderer.bones marshals the entire palette each time.
            private readonly BonePalette originalPalette, shadowPalette;
            private readonly Transform frame;
            private readonly Transform[] joints = new Transform[2 * SideCount];
            private readonly Link[] links;
            private bool bound;
            private int solvedFrame = -1;

            private struct Link
            {
                internal int Key;
                internal Transform Source, Target;
                internal Quaternion BindRotation;
                internal Vector3 Scale;
                internal bool Direct;
            }

            public HeldShadow(Change torso, Change hand)
            {
                body = torso;
                hands = hand;
                original = body.Binding.Bones;
                var shadow = (Transform[])original.Clone();
                var rig = torso.SourceRig;
                var pose = hand.Binding.Hand;
                var proxy = rig.ProxyBones;
                visible = pose.Palette;
                int[] map = new int[proxy.Length];
                for (int j = 0; j < joints.Length; ++j)
                {
                    if (!rig.BoneIds.TryGetValue(pose.ShadowJoint(j), out int index)) continue;
                    map[index] = j + 1;
                    joints[j] = proxy[index];
                }
                for (int i = 0; i < 2; i++)
                {
                    int k = i * SideCount;
                    if (!joints[k] || !joints[k + Elbow] || !joints[k + Wrist]) return;
                }
                var source = rig.SourceBones;
                var list = new List<Link>(joints.Length);
                frame = new GameObject("Wardrobe held shadow") { hideFlags = HideFlags.HideAndDontSave }.transform;
                try
                {
                    // A palette slot may already have an independent ornament driver.
                    // Bind only real arm joints and helpers below those same joints.
                    var indices = new Dictionary<int, int>(proxy.Length);
                    for (int i = 0; i < proxy.Length; ++i) if (proxy[i]) indices[proxy[i].GetInstanceID()] = i;
                    for (int i = 0; i < original.Length; i++)
                    {
                        var b = original[i];
                        if (!b || !indices.TryGetValue(b.GetInstanceID(), out int index)) continue;
                        int at = index;
                        while (at >= 0 && map[at] == 0) at = source[at].Parent;
                        if (at < 0) continue;
                        int key = map[at] - 1;
                        var t = new GameObject("Shadow " + b.name) { hideFlags = HideFlags.HideAndDontSave }.transform;
                        t.SetParent(frame, false);
                        shadow[i] = t;
                        list.Add(new Link { Key = key, Target = t, Source = b, Direct = at == index,
                            BindRotation = source[at].Rest.rotation, Scale = source[index].Rest.lossyScale });
                    }
                    links = list.ToArray();
                    originalPalette = original;
                    shadowPalette = shadow;
                }
                catch
                {
                    Object.Destroy(frame.gameObject);
                    throw;
                }
            }

            internal bool Owns(Change c) => c == body || c == hands;
            internal bool Matches(PlayerBody owner) => body.Owner == owner && body.Renderer && hands.Renderer &&
                body.Binding?.Bones == original && hands.Binding?.Hand?.Palette == visible;

            internal void Pose(Player player)
            {
                solvedFrame = -1;
                if (frame && links.Length != 0 && body.Renderer && body.Renderer.enabled && body.Renderer.gameObject.activeInHierarchy &&
                    body.Renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly &&
                    hands.Renderer && hands.Renderer.enabled && hands.Renderer.gameObject.activeInHierarchy &&
                    hands.Binding.Hand.ReadyForShadow(player) &&
                    Solve(0) && Solve(SideCount)) solvedFrame = Time.frameCount;
                ForCamera(true);
            }

            internal void ForCamera(bool main)
            {
                bool use = main && solvedFrame == Time.frameCount && body.Renderer &&
                    body.Renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly;
                if (use == bound || !body.Renderer) return;
                body.Renderer.bones = use ? shadowPalette : originalPalette;
                bound = use;
            }

            internal void Reset() { solvedFrame = -1; ForCamera(false); }
            public void Dispose()
            {
                try { Reset(); }
                finally { if (frame) Object.Destroy(frame.gameObject); }
            }

            private bool Solve(int start)
            {
                // FP shoulders are virtual origins. Keep the real shoulder fixed and
                // solve the elbow in the body's bend plane toward the rendered wrist.
                var a = joints[start];
                var b = joints[start + Elbow];
                var c = joints[start + Wrist];
                var wrist = visible[start + Wrist];
                if (!a || !b || !c || !wrist) return false;
                Vector3 origin = a.position, joint = b.position, tip = wrist.position;
                Vector3 upper = joint - origin, lower = c.position - joint, span = tip - origin;
                float length = span.magnitude, u = upper.magnitude, v = lower.magnitude;
                if (!(length > .005f && length < 1.35f && u > .025f && v > .025f)) return false;
                var axis = span / length;
                var bend = Vector3.ProjectOnPlane(upper, axis);
                if (bend.sqrMagnitude < .0001f && visible[start + Elbow])
                    bend = Vector3.ProjectOnPlane(visible[start + Elbow].position - origin, axis);
                if (bend.sqrMagnitude < 1e-7f) bend = Vector3.ProjectOnPlane(-a.up, axis);
                if (bend.sqrMagnitude < 1e-7f) return false;
                // Absorb a longer view-model reach in the shadow arm only. Both
                // sections share the excess. Never move a grip or the firearm.
                float stretch = Mathf.Max(1f, length / ((u + v) * .995f));
                float along = Mathf.Clamp((length * length + (u * u - v * v) * stretch * stretch) / (2f * length), .002f, length - .002f);
                float height = Mathf.Sqrt(Mathf.Max(0f, u * u * stretch * stretch - along * along));
                var elbow = origin + axis * along + bend.normalized * height;
                var upperSwing = Quaternion.FromToRotation(upper, elbow - origin);
                var lowerSwing = Quaternion.FromToRotation(lower, tip - elbow);
                for (int i = 0; i < links.Length; ++i)
                {
                    ref var link = ref links[i];
                    int part = link.Key - start;
                    if (part < 0 || part >= SideCount) continue;
                    Transform src = link.Source;
                    if (!src || !link.Target) return false;
                    Vector3 pos;
                    Quaternion rot;
                    if (part >= Wrist)
                    {
                        var hand = visible[link.Key];
                        if (!hand) return false;
                        // The FP hand uses a translation-only bind. The torso
                        // mesh also has the source bone rotation in its bind.
                        hand.GetPositionAndRotation(out pos, out var handRotation);
                        rot = handRotation * link.BindRotation;
                        if (!link.Direct)
                        {
                            var parent = joints[link.Key];
                            if (!parent) return false;
                            src.GetPositionAndRotation(out var sourcePos, out var sourceRotation);
                            pos += rot * parent.InverseTransformPoint(sourcePos);
                            rot = rot * Quaternion.Inverse(parent.rotation) * sourceRotation;
                        }
                        link.Target.localScale = link.Scale;
                    }
                    else
                    {
                        bool forearm = part >= Elbow;
                        Quaternion delta = forearm ? lowerSwing : upperSwing;
                        Vector3 edge = forearm ? lower : upper;
                        src.GetPositionAndRotation(out var sourcePos, out var sourceRotation);
                        Vector3 offset = sourcePos - (forearm ? joint : origin);
                        float t = Mathf.Clamp01(Vector3.Dot(offset, edge) / edge.sqrMagnitude);
                        Vector3 wanted = forearm ? tip - elbow : elbow - origin;
                        pos = (forearm ? elbow : origin) + wanted * t + delta * (offset - edge * t);
                        rot = delta * sourceRotation;
                        link.Target.localScale = src.lossyScale;
                    }
                    link.Target.SetLocalPositionAndRotation(pos, rot);
                }
                return true;
            }
        }
    }
}
