using EFT.Ballistics;
using EFT.Interactive;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Designation follows the visible scene. Navigation and bullet impacts still use
    // their own solid collision masks, including physically intact windows.
    public static class EchelonTacticalSight
    {
        internal const float NormalRange = 150f;
        internal const float OverwatchRange = 200f;
        internal const float PriorityRange = 350f;
        internal const float FocusRange = 120f;
        internal const float DoorRange = 28f;
        internal const float AroundRadius = 26f;
        internal const float PointRadius = 30f;

        // Low-poly movement hulls can span an open window. Only use the actual
        // sight geometry and the dedicated door layer when designating a point.
        // SPT 5.0 IL2CPP: LayersMaskController..cctor wrapper does not force il2cpp_runtime_class_init;
        // construct verified TagManager layer bits directly (9=DoorLowPolyCollider, 11=Terrain,
        // 12=HighPolyCollider, 18=LowPolyCollider, 30=TransparentCollider) while keeping SightMask ABI intact.
        private const int DoorLayerBit = 1 << 9;
        private const int TerrainLayerBit = 1 << 11;
        private const int HighPolyLayerBit = 1 << 12;
        private const int LowPolyLayerBit = 1 << 18;
        private const int TransparentLayerBit = 1 << 30;
        public static readonly int SightMask = TerrainLayerBit | HighPolyLayerBit | DoorLayerBit;
        private static readonly int DoorMask = SightMask | LowPolyLayerBit;
        internal static readonly int SolidMask = DoorMask | TransparentLayerBit;
        [System.ThreadStatic] private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RaycastHit> buffer;

        internal static float PointRange(EchelonWheelActionKind kind) =>
            kind == EchelonWheelActionKind.SniperPriorityZone ? PriorityRange :
            kind == EchelonWheelActionKind.SniperOverwatch ? OverwatchRange : NormalRange;

        internal static Ray AimRay(EFT.Player player)
        {
            var cam = EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance.Camera : Camera.main;
            return cam != null ? new Ray(cam.transform.position, cam.transform.forward) :
                new Ray(player.Position + Vector3.up * 1.5f, player.LookDirection);
        }

        private static bool Transparent(RaycastHit hit)
        {
            var collider = hit.collider;
            if (collider == null) return false;
            try
            {
                if (collider.GetComponent<WindowBreaker>() != null) return true;
                var surface = collider.GetComponent<BallisticCollider>();
                if (surface != null)
                {
                    // A composer relays hits to several colliders. Its default material
                    // cannot identify a particular pane or part of the frame.
                    if (Gfl2Cast.Is<BallisticColliderComposer>(surface)) return false;
                    switch (surface.TypeOfMaterial)
                    {
                        case MaterialType.Grate: return Mathf.Abs(hit.normal.y) < 0.45f;
                        case MaterialType.Glass:
                        case MaterialType.GlassShattered:
                        case MaterialType.Chainfence:
                        case MaterialType.GrassLow:
                        case MaterialType.GrassHigh: return true;
                    }
                }
            }
            catch { return false; }
            return false;
        }

        private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RaycastHit> Hits(Ray ray, float length, int mask, QueryTriggerInteraction triggers, out int count)
        {
            var hits = buffer ?? (buffer = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RaycastHit>(32));
            count = Physics.RaycastNonAlloc(ray, hits, length, mask, triggers);
            // Saturated NonAlloc queries are unordered and may omit the nearest wall.
            if (count < hits.Length) return hits;
            hits = Physics.RaycastAll(ray, length, mask, triggers);
            count = hits.Length;
            return hits;
        }

        internal static bool TrySurface(Ray ray, float length, out RaycastHit hit)
        {
            if (!Physics.Raycast(ray, out hit, length, SightMask, QueryTriggerInteraction.Ignore)) return false;
            if (!Transparent(hit)) return true;
            var hits = Hits(ray, length, SightMask, QueryTriggerInteraction.Ignore, out int count);
            hit = default;
            float closest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                if (hits[i].distance >= closest || Transparent(hits[i])) continue;
                hit = hits[i];
                closest = hit.distance;
            }
            return closest < float.PositiveInfinity;
        }

        public static void BodyPoints(EFT.Player player, out Vector3 chest, out Vector3 head)
        {
            var bones = player.PlayerBones;
            bool hasChest = bones != null && bones.Ribcage?.Original != null;
            bool hasHead = bones != null && bones.Head?.Original != null;
            chest = hasChest ? bones.Ribcage.position : hasHead ? bones.Head.position : player.Position + Vector3.up;
            head = hasHead ? bones.Head.position : chest;
        }

        public static bool Clear(Vector3 start, Vector3 end) => Clear(start, end, out _);

        internal static bool Clear(Vector3 start, Vector3 end, out RaycastHit blocker)
        {
            blocker = default;
            Vector3 delta = end - start;
            return delta.sqrMagnitude < 0.0001f || !TrySurface(new Ray(start, delta), delta.magnitude, out blocker);
        }

        internal static bool TryAimPart(Ray ray, Vector3 point, ref float bestAngle)
        {
            Vector3 delta = point - ray.origin;
            if (delta.sqrMagnitude < 2.25f) return false;
            float angle = Vector3.Angle(ray.direction, delta);
            if (angle > bestAngle || !Clear(ray.origin, point)) return false;
            bestAngle = angle;
            return true;
        }

        internal static Door FindDoor(Ray ray)
        {
            // Interaction triggers can extend through walls. Only physical door hits count.
            bool blocked = TrySurface(ray, DoorRange, out var surface);
            float closest = blocked ? surface.distance : DoorRange;
            var door = blocked ? surface.collider.GetComponentInParent<Door>() : null;
            var hits = Hits(ray, closest, DoorMask, QueryTriggerInteraction.Ignore, out int count);
            for (int i = 0; i < count; i++)
            {
                var h = hits[i];
                if (h.distance >= closest) continue;
                var candidate = h.collider.GetComponentInParent<Door>();
                if (candidate == null) continue;
                closest = h.distance;
                door = candidate;
            }
            return door;
        }
    }
}
