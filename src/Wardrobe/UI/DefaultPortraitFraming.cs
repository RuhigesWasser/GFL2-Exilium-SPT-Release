using System;
using System.Collections.Generic;
using EFT.UI;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Asymmetric safe-window framing for Overall / Wardrobe PlayerModelView:
    // - Top safe NDC (+0.755) clears the CharacterPanel Level/XP overlay (+0.785..+1.000).
    // - Bottom safe NDC (-0.705) clears BottomBarTile / ClothingPanel (-1.000..-0.776), matching stock EFT floor (-0.711).
    // - Native scroll zoom and pan retain their exact coordinates and limits.
    internal static class DefaultPortraitFraming
    {
        private const float TopSafeNdc = 0.755f;
        private const float BottomSafeAbsNdc = 0.705f;
        private const float SpanNdc = TopSafeNdc + BottomSafeAbsNdc;

        private sealed class View
        {
            internal Vector3 Home, BeforeRender, DuringRender;
            internal Quaternion Rotation;
            internal float Field;
            internal object Subject;
            internal string Choice;
            internal int FirstFrame;
            internal bool Measured, Rendering;
            internal float Up, Back, FadeDistance;
        }

        private static readonly Dictionary<Camera, View> views = new Dictionary<Camera, View>();
        private static Mesh scratch;

        private static bool Close(Vector3 a, Vector3 b) { return (a - b).sqrMagnitude < .00000001f; }

        internal static void Open(PlayerModelView view)
        {
            if (view == null) return;
            var cam = view.GetComponentInChildren<Camera>(true);
            if (cam == null || cam.orthographic) return;
            if (views.TryGetValue(cam, out var old))
            {
                End(cam);
                if (!Close(cam.transform.localPosition, old.Home)) return;
            }
            views[cam] = new View
            {
                Home = cam.transform.localPosition,
                Rotation = cam.transform.localRotation,
                Field = cam.fieldOfView
            };
        }

        internal static void Native(Camera cam)
        {
            if (cam == null || !views.TryGetValue(cam, out var view)) return;
            End(cam);
            view.Subject = null;
            view.Choice = null;
            view.Measured = false;
            view.Up = view.Back = 0f;
        }

        internal static void CloseView(Camera cam)
        {
            if (ReferenceEquals(cam, null)) return;
            if (cam == null)
            {
                PruneDead();
                return;
            }
            Native(cam);
            views.Remove(cam);
        }

        internal static void PruneDead()
        {
            Rendering.EftSceneBridge.PruneDeadKeys(views);
        }

        internal static void Reset()
        {
            foreach (var cam in views.Keys) Native(cam);
            views.Clear();
            if (scratch != null) UnityEngine.Object.Destroy(scratch);
            scratch = null;
        }

        internal static bool NeedsMeasure(Camera cam, object subject)
        {
            if (!views.TryGetValue(cam, out var view)) return false;
            End(cam);
            var choice = DestroyerAppearance.Instance?.PreviewOrSelectedId;
            if (!Gfl2Ref.Same(view.Subject, subject) || view.Choice != choice)
            {
                view.Up = view.Back = 0f;
                view.Measured = false;
                view.Subject = subject;
                view.Choice = choice;
                view.FirstFrame = Time.frameCount;
            }
            return !view.Measured &&
                   Close(cam.transform.localPosition, view.Home) &&
                   Quaternion.Angle(cam.transform.localRotation, view.Rotation) < .05f &&
                   Mathf.Abs(cam.fieldOfView - view.Field) < .005f;
        }

        internal static void Apply(Camera cam)
        {
            if (!views.TryGetValue(cam, out var view) || !view.Measured || (view.Up == 0f && view.Back == 0f))
                return;
            var pos = cam.transform.localPosition;
            float distance = cam.transform.parent == null
                ? (pos - view.Home).magnitude
                : cam.transform.parent.TransformVector(pos - view.Home).magnitude;
            float weight = Mathf.Clamp01(1f - distance / view.FadeDistance);
            if (weight <= 0f ||
                Quaternion.Angle(cam.transform.localRotation, view.Rotation) > .05f ||
                Mathf.Abs(cam.fieldOfView - view.Field) > .005f)
                return;
            view.BeforeRender = pos;
            cam.transform.position += weight * (cam.transform.up * view.Up - cam.transform.forward * view.Back);
            view.DuringRender = cam.transform.localPosition;
            view.Rendering = true;
        }

        internal static void End(Camera cam)
        {
            if (!views.TryGetValue(cam, out var view) || !view.Rendering) return;
            if (Close(cam.transform.localPosition, view.DuringRender))
                cam.transform.localPosition = view.BeforeRender;
            view.Rendering = false;
        }

        private struct Extent
        {
            internal bool Cut;
            internal int Count;
            internal float Upper, Lower, Tan, Nearest;

            internal void Sample(Vector4 clip, bool gateUpper, bool gateLower)
            {
                if (clip.w <= .02f) return;
                float y = clip.y / clip.w;
                if ((gateUpper && y > TopSafeNdc) || (gateLower && y < -BottomSafeAbsNdc))
                    Cut = true;
                Nearest = Mathf.Min(Nearest, clip.w);
                if (gateUpper)
                    Upper = Mathf.Max(Upper, (clip.y - TopSafeNdc * clip.w) * Tan);
                if (gateLower)
                    Lower = Mathf.Min(Lower, (clip.y + BottomSafeAbsNdc * clip.w) * Tan);
                Count++;
            }
        }

        private static void Read(Camera cam, SkinnedMeshRenderer renderer, bool gateUpper, bool gateLower, float floorBaseY, ref Extent extent)
        {
            if (renderer == null) return;
            if (scratch == null) scratch = new Mesh { name = "Wardrobe overview framing" };
            renderer.BakeMesh(scratch);
            var vertices = scratch.vertices;
            // Parked accessories can be far outside the visible model (Helen 03).
            // Cache the world-space limits once per mesh, outside the IL2CPP loop.
            var bounds = renderer.bounds;
            bounds.Expand(.2f);
            var min = bounds.min;
            var max = bounds.max;
            Matrix4x4 l2w = renderer.transform.localToWorldMatrix;
            var mx = cam.projectionMatrix * cam.worldToCameraMatrix * l2w;
            int step = vertices.Length > 12000 ? 2 : 1;
            for (int i = 0; i < vertices.Length; i += step)
            {
                Vector3 lv = vertices[i];
                float wy = l2w.m10 * lv.x + l2w.m11 * lv.y + l2w.m12 * lv.z + l2w.m13;
                // Ignore any dangling sub-floor prop ribbons (< -6cm below stage floor) when gating lower soles
                bool useLower = gateLower && wy >= floorBaseY - 0.06f && wy <= floorBaseY + 0.35f;
                bool useUpper = gateUpper && wy >= floorBaseY + 1.15f;
                if ((!useUpper && !useLower) || wy < min.y || wy > max.y) continue;
                float wx = l2w.m00 * lv.x + l2w.m01 * lv.y + l2w.m02 * lv.z + l2w.m03;
                float wz = l2w.m20 * lv.x + l2w.m21 * lv.y + l2w.m22 * lv.z + l2w.m23;
                if (!(wx >= min.x && wx <= max.x && wz >= min.z && wz <= max.z)) continue;

                Vector4 v = lv;
                v.w = 1f;
                extent.Sample(mx * v, useUpper, useLower);
            }
        }

        internal static void Measure(Camera cam, SkinnedMeshRenderer head, bool[] faceSlots, SkinnedMeshRenderer feet, SkinnedMeshRenderer body = null)
        {
            if (head == null || feet == null || !views.TryGetValue(cam, out var view)) return;
            float floorBaseY = feet.transform.position.y;
            var extent = new Extent
            {
                Upper = float.NegativeInfinity,
                Lower = float.PositiveInfinity,
                Tan = 1f / cam.projectionMatrix.m11,
                Nearest = float.PositiveInfinity
            };
            Read(cam, head, true, false, floorBaseY, ref extent);
            Read(cam, feet, false, true, floorBaseY, ref extent);
            if (body != null)
                Read(cam, body, true, true, floorBaseY, ref extent);
            if (extent.Count == 0 || float.IsInfinity(extent.Upper) || float.IsInfinity(extent.Lower))
                return;
            view.Measured = true;
            if (!extent.Cut) return;

            float back = Mathf.Max(0f, (extent.Upper - extent.Lower) / (SpanNdc * extent.Tan));
            if (!(extent.Nearest + back < cam.farClipPlane)) return;
            float minimum = extent.Upper - TopSafeNdc * back * extent.Tan;
            float maximum = extent.Lower + BottomSafeAbsNdc * back * extent.Tan;
            float up = minimum > maximum ? (minimum + maximum) * .5f : Mathf.Clamp(0f, minimum, maximum);
            view.Up = up;
            view.Back = back;
            view.FadeDistance = Mathf.Max(cam.nearClipPlane, extent.Nearest * .75f);
        }
    }
}
