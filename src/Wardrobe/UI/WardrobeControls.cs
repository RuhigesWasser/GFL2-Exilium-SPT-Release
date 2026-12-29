using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.Destroyer
{
    // Exact CSS cubic-bezier & motion curves from elmo_refit_l1_real_demo.html
    internal static class ElmoMotion
    {
        // Exact cubic-bezier(0.16, 1, 0.3, 1) (--ease-elmo-supple)
        internal static float EaseSuppleOut(float t)
        {
            return EvalCubicBezier(0.16f, 1.0f, 0.30f, 1.0f, t);
        }

        // Exact cubic-bezier(0.22, 1, 0.36, 1) (--ease-elmo-snap)
        internal static float EaseSnapOut(float t)
        {
            return EvalCubicBezier(0.22f, 1.0f, 0.36f, 1.0f, t);
        }

        internal static float EaseOutCubic(float t)
        {
            t = Mathf.Clamp01(t);
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        private static float EvalCubicBezier(float x1, float y1, float x2, float y2, float t)
        {
            t = Mathf.Clamp01(t);
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;

            // Solve x(u) = t via 5-iteration Newton-Raphson + bisection guard
            float u = t;
            float lo = 0f, hi = 1f;
            for (int i = 0; i < 6; i++)
            {
                float inv = 1f - u;
                float xu = 3f * inv * inv * u * x1 + 3f * inv * u * u * x2 + u * u * u;
                float err = xu - t;
                if (Mathf.Abs(err) < 1e-5f) break;
                if (err < 0f) lo = u; else hi = u;
                float dx = 3f * inv * inv * x1 + 6f * inv * u * (x2 - x1) + 3f * u * u * (1f - x2);
                if (dx > 1e-5f)
                {
                    float next = u - err / dx;
                    u = (next > lo && next < hi) ? next : 0.5f * (lo + hi);
                }
                else
                {
                    u = 0.5f * (lo + hi);
                }
            }
            float iu = 1f - u;
            return 3f * iu * iu * u * y1 + 3f * iu * u * u * y2 + u * u * u;
        }
    }

    internal sealed class Gfl2HoverCallbacks : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public Gfl2HoverCallbacks(IntPtr ptr) : base(ptr) { }
        internal Action OnEnter;
        internal Action OnExit;
        private bool hovered;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (hovered) return;
            hovered = true;
            OnEnter?.Invoke();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (!hovered) return;
            hovered = false;
            OnExit?.Invoke();
        }

        private void OnDisable()
        {
            if (!hovered) return;
            hovered = false;
            OnExit?.Invoke();
        }
    }

    // Exact 6-vertex hexagonal contour for #top-gantry left switch (0,0 -> W,0 -> W,H -> 19.5,H -> 19.5,30 -> 0,24)
    internal sealed class Gfl2HexSwitchGraphic : MaskableGraphic
    {
        public Gfl2HexSwitchGraphic(IntPtr ptr) : base(ptr) { }
        public override void OnPopulateMesh(Mesh m) { var vh = new VertexHelper(); OnPopulateMesh(vh); vh.FillMesh(m); vh.Dispose(); useLegacyMeshGeneration = false; }
        private Color fillCol = Color.clear;
        private Color strokeCol = Color.clear;
        private float strokeWidth = 1.5f;

        internal void SetVisual(Color fill, Color stroke, float width = 1.5f)
        {
            fillCol = fill;
            strokeCol = stroke;
            strokeWidth = width;
            SetVerticesDirty();
        }

        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width < 8f || r.height < 8f) return;

            float sx = r.width / 364.5f;
            float sy = r.height / 37.5f;
            // Convert top-down prototype coords (x, yDown) into Unity Rect coords (xMin + x, yMax - yDown)
            Vector2[] pts =
            {
                new Vector2(r.xMin, r.yMax),
                new Vector2(r.xMax, r.yMax),
                new Vector2(r.xMax, r.yMin),
                new Vector2(r.xMin + 19.5f * sx, r.yMin),
                new Vector2(r.xMin + 19.5f * sx, r.yMax - 30.0f * sy),
                new Vector2(r.xMin, r.yMax - 24.0f * sy)
            };

            if (fillCol.a > 0.004f)
            {
                Color fc = fillCol * color;
                Vector2 c = r.center;
                vh.AddVert(c, fc, Vector2.zero);
                for (int i = 0; i < pts.Length; i++)
                    vh.AddVert(pts[i], fc, Vector2.zero);
                for (int i = 0; i < pts.Length; i++)
                    vh.AddTriangle(0, 1 + i, 1 + ((i + 1) % pts.Length));
            }

            if (strokeWidth > 0.1f && strokeCol.a > 0.004f)
            {
                Color sc = strokeCol * color;
                for (int i = 0; i < pts.Length; i++)
                    AddPolyEdge(vh, pts[i], pts[(i + 1) % pts.Length], strokeWidth, sc);
            }
        }

        private static void AddPolyEdge(VertexHelper vh, Vector2 a, Vector2 b, float w, Color c)
        {
            Vector2 d = b - a;
            float l = d.magnitude;
            if (l < 0.01f) return;
            d /= l;
            Vector2 n = new Vector2(-d.y, d.x) * (w * 0.5f);
            int s = vh.currentVertCount;
            vh.AddVert(a - n, c, Vector2.zero);
            vh.AddVert(a + n, c, Vector2.zero);
            vh.AddVert(b + n, c, Vector2.zero);
            vh.AddVert(b - n, c, Vector2.zero);
            vh.AddTriangle(s, s + 1, s + 2);
            vh.AddTriangle(s, s + 2, s + 3);
        }
    }

    // Crisp 4-corner L-shaped targeting reticle for Hostile L1 & Hostile L2 portrait wells
    internal sealed class Gfl2ReticleGraphic : MaskableGraphic
    {
        public Gfl2ReticleGraphic(IntPtr ptr) : base(ptr) { }
        public override void OnPopulateMesh(Mesh m) { var vh = new VertexHelper(); OnPopulateMesh(vh); vh.FillMesh(m); vh.Dispose(); useLegacyMeshGeneration = false; }
        internal float ArmLength = 7f;
        internal float Thickness = 1.5f;
        internal float Inset = 1.5f;

        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width < 8f || r.height < 8f) return;
            float arm = Mathf.Min(ArmLength, r.width * 0.32f, r.height * 0.32f);
            float x0 = r.xMin + Inset, x1 = r.xMax - Inset;
            float y0 = r.yMin + Inset, y1 = r.yMax - Inset;

            // TL
            AddBar(vh, x0, y1 - arm, x0 + Thickness, y1, color);
            AddBar(vh, x0, y1 - Thickness, x0 + arm, y1, color);
            // TR
            AddBar(vh, x1 - Thickness, y1 - arm, x1, y1, color);
            AddBar(vh, x1 - arm, y1 - Thickness, x1, y1, color);
            // BL
            AddBar(vh, x0, y0, x0 + Thickness, y0 + arm, color);
            AddBar(vh, x0, y0, x0 + arm, y0 + Thickness, color);
            // BR
            AddBar(vh, x1 - Thickness, y0, x1, y0 + arm, color);
            AddBar(vh, x1 - arm, y0, x1, y0 + Thickness, color);
        }

        private static void AddBar(VertexHelper vh, float xMin, float yMin, float xMax, float yMax, Color c)
        {
            int s = vh.currentVertCount;
            vh.AddVert(new Vector2(xMin, yMin), c, Vector2.zero);
            vh.AddVert(new Vector2(xMin, yMax), c, Vector2.zero);
            vh.AddVert(new Vector2(xMax, yMax), c, Vector2.zero);
            vh.AddVert(new Vector2(xMax, yMin), c, Vector2.zero);
            vh.AddTriangle(s, s + 1, s + 2);
            vh.AddTriangle(s, s + 2, s + 3);
        }
    }

    // Live 60fps 3-bar audio equalizer for 03 档案 slips & Hostile L2 encrypted cassettes
    internal sealed class Gfl2AnimatedEqGraphic : MaskableGraphic
    {
        public Gfl2AnimatedEqGraphic(IntPtr ptr) : base(ptr) { }
        public override void OnPopulateMesh(Mesh m) { var vh = new VertexHelper(); OnPopulateMesh(vh); vh.FillMesh(m); vh.Dispose(); useLegacyMeshGeneration = false; }
        internal bool Playing;
        internal float BarWidth = 2.6f;
        internal float Gap = 2.2f;

        private void Update()
        {
            if (Playing)
                SetVerticesDirty();
        }

        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width < 4f || r.height < 4f) return;

            float t = Time.unscaledTime;
            float[] ratios = Playing
                ? new[]
                {
                    0.28f + 0.70f * Mathf.Abs(Mathf.Sin(t * 7.8f + 0.2f)),
                    0.34f + 0.66f * Mathf.Abs(Mathf.Sin(t * 9.6f + 1.4f)),
                    0.24f + 0.72f * Mathf.Abs(Mathf.Sin(t * 6.9f + 2.7f))
                }
                : new[] { 0.35f, 0.72f, 0.48f };

            float totalW = BarWidth * 3f + Gap * 2f;
            float startX = r.center.x - totalW * 0.5f;
            for (int i = 0; i < 3; i++)
            {
                float bh = Mathf.Max(2f, r.height * Mathf.Clamp01(ratios[i]));
                float x0 = startX + i * (BarWidth + Gap);
                float x1 = x0 + BarWidth;
                float y0 = r.yMin;
                float y1 = r.yMin + bh;
                int s = vh.currentVertCount;
                vh.AddVert(new Vector2(x0, y0), color, Vector2.zero);
                vh.AddVert(new Vector2(x0, y1), color, Vector2.zero);
                vh.AddVert(new Vector2(x1, y1), color, Vector2.zero);
                vh.AddVert(new Vector2(x1, y0), color, Vector2.zero);
                vh.AddTriangle(s, s + 1, s + 2);
                vh.AddTriangle(s, s + 2, s + 3);
            }
        }
    }

    // Soft vertical luminous sweep beam for Friendly L1 Sortie Ignite / Standby Shutter
    internal sealed class Gfl2SweepBeamGraphic : MaskableGraphic
    {
        public Gfl2SweepBeamGraphic(IntPtr ptr) : base(ptr) { }
        public override void OnPopulateMesh(Mesh m) { var vh = new VertexHelper(); OnPopulateMesh(vh); vh.FillMesh(m); vh.Dispose(); useLegacyMeshGeneration = false; }
        private Color coreCol = new Color(0.20f, 0.85f, 0.62f, 0.55f);
        private Color edgeCol = new Color(0.96f, 0.68f, 0.20f, 0.0f);

        internal void SetBeamColors(Color center, Color outer)
        {
            coreCol = center;
            edgeCol = outer;
            raycastTarget = false;
            SetVerticesDirty();
        }

        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width < 2f || r.height < 4f) return;
            float ym = r.center.y;
            Color cCore = coreCol * color;
            Color cEdge = new Color(edgeCol.r, edgeCol.g, edgeCol.b, 0f);
            vh.AddVert(new Vector2(r.xMin, r.yMin), cEdge, Vector2.zero);
            vh.AddVert(new Vector2(r.xMax, r.yMin), cEdge, Vector2.zero);
            vh.AddVert(new Vector2(r.xMin, ym), cCore, Vector2.zero);
            vh.AddVert(new Vector2(r.xMax, ym), cCore, Vector2.zero);
            vh.AddVert(new Vector2(r.xMin, r.yMax), cEdge, Vector2.zero);
            vh.AddVert(new Vector2(r.xMax, r.yMax), cEdge, Vector2.zero);
            vh.AddTriangle(0, 2, 3); vh.AddTriangle(0, 3, 1);
            vh.AddTriangle(2, 4, 5); vh.AddTriangle(2, 5, 3);
        }
    }

    internal enum LockerGlyph
    {
        Hanger, Search, Clear, Check, Sound, Folder, Arrow, Reset, Plus, Back,
        Stop, Play, Sync, Shield, Spark
    }

    internal sealed class LockerButton : Button
    {
        public LockerButton(IntPtr ptr) : base(ptr) { }
        internal void SyncTint()
        {
            DoStateTransition(currentSelectionState, true);
        }
    }

    // Crisp vector icon renderer for micro-controls; high-res GFL2 sprites handle hero emblems.
    internal sealed class LockerIcon : MaskableGraphic
    {
        public LockerIcon(IntPtr ptr) : base(ptr) { }
        public override void OnPopulateMesh(Mesh m) { var vh = new VertexHelper(); OnPopulateMesh(vh); vh.FillMesh(m); vh.Dispose(); useLegacyMeshGeneration = false; }
        internal LockerGlyph Shape;

        public override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = GetPixelAdjustedRect();
            float unit = Mathf.Min(rect.width, rect.height) / 24f;
            Vector2 origin = rect.center + new Vector2(-12f * unit, 12f * unit);
            Action<float, float, float, float> stroke = (x, y, ex, ey) =>
            {
                Vector2 a = origin + new Vector2(x, -y) * unit;
                Vector2 b = origin + new Vector2(ex, -ey) * unit;
                Vector2 d = (b - a);
                if (d.sqrMagnitude < 1e-5f) return;
                d.Normalize();
                Vector2 n = new Vector2(-d.y, d.x) * (unit * 0.92f);
                int start = mesh.currentVertCount;
                mesh.AddVert(a - n, color, Vector2.zero);
                mesh.AddVert(a + n, color, Vector2.zero);
                mesh.AddVert(b + n, color, Vector2.zero);
                mesh.AddVert(b - n, color, Vector2.zero);
                mesh.AddTriangle(start, start + 1, start + 2);
                mesh.AddTriangle(start, start + 2, start + 3);
            };

            switch (Shape)
            {
                case LockerGlyph.Hanger:
                    stroke(9, 7, 10, 5); stroke(10, 5, 13, 5); stroke(13, 5, 15, 7); stroke(15, 7, 15, 9);
                    stroke(15, 9, 12, 11); stroke(12, 11, 12, 12); stroke(12, 12, 22, 18);
                    stroke(22, 18, 21, 20); stroke(21, 20, 3, 20); stroke(3, 20, 2, 18); stroke(2, 18, 12, 12); break;
                case LockerGlyph.Search:
                    for (int i = 0; i < 20; i++)
                    {
                        float a = i * Mathf.PI / 10f, b = (i + 1) * Mathf.PI / 10f;
                        stroke(10 + 5.8f * Mathf.Cos(a), 10 + 5.8f * Mathf.Sin(a), 10 + 5.8f * Mathf.Cos(b), 10 + 5.8f * Mathf.Sin(b));
                    }
                    stroke(14.3f, 14.3f, 20.5f, 20.5f); break;
                case LockerGlyph.Clear:
                    stroke(6, 6, 18, 18); stroke(18, 6, 6, 18); break;
                case LockerGlyph.Check:
                    stroke(4, 12.5f, 9.5f, 18); stroke(9.5f, 18, 20.5f, 6.5f); break;
                case LockerGlyph.Sound:
                    stroke(3, 9, 7, 9); stroke(7, 9, 12, 5); stroke(12, 5, 12, 19); stroke(12, 19, 7, 15);
                    stroke(7, 15, 3, 15); stroke(3, 15, 3, 9); stroke(15.5f, 8.5f, 18, 11); stroke(18, 11, 18, 13);
                    stroke(18, 13, 15.5f, 15.5f); stroke(18.5f, 5.5f, 21.5f, 10); stroke(21.5f, 10, 21.5f, 14); stroke(21.5f, 14, 18.5f, 18.5f); break;
                case LockerGlyph.Folder:
                    stroke(3, 6, 9, 6); stroke(9, 6, 12, 9); stroke(12, 9, 21, 9); stroke(21, 9, 21, 19);
                    stroke(21, 19, 3, 19); stroke(3, 19, 3, 6); break;
                case LockerGlyph.Arrow:
                    stroke(9, 5, 16, 12); stroke(16, 12, 9, 19); break;
                case LockerGlyph.Back:
                    stroke(15, 5, 8, 12); stroke(8, 12, 15, 19); stroke(8.5f, 12, 19.5f, 12); break;
                case LockerGlyph.Plus:
                    stroke(12, 5, 12, 19); stroke(5, 12, 19, 12); break;
                case LockerGlyph.Reset:
                    stroke(4, 5, 4, 11); stroke(4, 11, 10, 11); stroke(4, 11, 9, 6); stroke(9, 6, 16, 6);
                    stroke(16, 6, 20, 10); stroke(20, 10, 20, 15); stroke(20, 15, 16, 19); stroke(16, 19, 8, 19); break;
                case LockerGlyph.Stop:
                    stroke(6, 6, 18, 6); stroke(18, 6, 18, 18); stroke(18, 18, 6, 18); stroke(6, 18, 6, 6); break;
                case LockerGlyph.Play:
                    stroke(7, 5, 19, 12); stroke(19, 12, 7, 19); stroke(7, 19, 7, 5); break;
                case LockerGlyph.Sync:
                    stroke(6, 9, 10, 5); stroke(10, 5, 17, 5); stroke(17, 5, 20, 9);
                    stroke(18, 15, 14, 19); stroke(14, 19, 7, 19); stroke(7, 19, 4, 15); break;
                case LockerGlyph.Shield:
                    stroke(12, 3.5f, 19.5f, 6.5f); stroke(19.5f, 6.5f, 18.5f, 14.5f); stroke(18.5f, 14.5f, 12, 20.5f);
                    stroke(12, 20.5f, 5.5f, 14.5f); stroke(5.5f, 14.5f, 4.5f, 6.5f); stroke(4.5f, 6.5f, 12, 3.5f); break;
                case LockerGlyph.Spark:
                    stroke(12, 3, 14.5f, 9.5f); stroke(14.5f, 9.5f, 21, 12); stroke(21, 12, 14.5f, 14.5f);
                    stroke(14.5f, 14.5f, 12, 21); stroke(12, 21, 9.5f, 14.5f); stroke(9.5f, 14.5f, 3, 12); stroke(3, 12, 9.5f, 9.5f); stroke(9.5f, 9.5f, 12, 3); break;
            }
        }
    }

    // Authentic Girls' Frontline 2 45-degree chamfered industrial card/button graphic.
    // Supports top-right & bottom-left corner cuts, 2-stop vertical gradient, crisp 1px perimeter border,
    // and optional tactical corner bracket accents.
    internal sealed class Gfl2ChamferGraphic : MaskableGraphic
    {
        public Gfl2ChamferGraphic(IntPtr ptr) : base(ptr) { }
        public override void OnPopulateMesh(Mesh m) { var vh = new VertexHelper(); OnPopulateMesh(vh); vh.FillMesh(m); vh.Dispose(); useLegacyMeshGeneration = false; }
        private Color topCol = LockerDraw.Panel;
        private Color botCol = LockerDraw.Back;
        private Color borderCol = LockerDraw.Border;
        private Color cornerTickCol = Color.clear;
        private float cutTR = 8f;
        private float cutBL = 6f;
        private float borderWidth = 1f;

        internal void Configure(Color top, Color bottom, Color border, float trCut = 8f, float blCut = 6f, float stroke = 1f, Color? tickColor = null, bool raycast = false)
        {
            topCol = top;
            botCol = bottom;
            borderCol = border;
            cutTR = Mathf.Max(0f, trCut);
            cutBL = Mathf.Max(0f, blCut);
            borderWidth = Mathf.Max(0f, stroke);
            cornerTickCol = tickColor ?? Color.clear;
            raycastTarget = raycast;
            color = Color.white;
            SetVerticesDirty();
        }

        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width < 2f || r.height < 2f) return;

            float maxCut = Mathf.Min(r.width * 0.35f, r.height * 0.45f);
            float tr = Mathf.Min(cutTR, maxCut);
            float bl = Mathf.Min(cutBL, maxCut);

            // Polygon vertices clockwise starting top-left
            Vector2[] pts = new Vector2[6];
            int count = 0;
            pts[count++] = new Vector2(r.xMin, r.yMax); // TL
            if (tr > 0.5f)
            {
                pts[count++] = new Vector2(r.xMax - tr, r.yMax);
                pts[count++] = new Vector2(r.xMax, r.yMax - tr);
            }
            else
            {
                pts[count++] = new Vector2(r.xMax, r.yMax);
            }
            pts[count++] = new Vector2(r.xMax, r.yMin); // BR
            if (bl > 0.5f)
            {
                pts[count++] = new Vector2(r.xMin + bl, r.yMin);
                pts[count++] = new Vector2(r.xMin, r.yMin + bl);
            }
            else
            {
                pts[count++] = new Vector2(r.xMin, r.yMin);
            }

            // Multiply by graphic's live vertex tint (so Button state transitions tint smoothly!)
            Color tint = color;
            Vector2 center = r.center;
            Color cMid = Color.Lerp(botCol, topCol, 0.5f) * tint;
            vh.AddVert(center, cMid, Vector2.zero);

            for (int i = 0; i < count; i++)
            {
                float t = Mathf.InverseLerp(r.yMin, r.yMax, pts[i].y);
                Color vc = Color.Lerp(botCol, topCol, t) * tint;
                vh.AddVert(pts[i], vc, Vector2.zero);
            }
            for (int i = 0; i < count; i++)
            {
                int a = 1 + i;
                int b = 1 + ((i + 1) % count);
                vh.AddTriangle(0, a, b);
            }

            if (borderWidth > 0.1f && borderCol.a > 0.01f)
            {
                Color bc = new Color(borderCol.r, borderCol.g, borderCol.b, borderCol.a * tint.a);
                for (int i = 0; i < count; i++)
                {
                    AddSegment(vh, pts[i], pts[(i + 1) % count], borderWidth, bc);
                }
            }

            if (cornerTickCol.a > 0.02f && r.width >= 40f && r.height >= 26f)
            {
                Color tc = new Color(cornerTickCol.r, cornerTickCol.g, cornerTickCol.b, cornerTickCol.a * tint.a);
                float len = Mathf.Min(10f, r.width * 0.18f, r.height * 0.28f);
                // Top-left L-bracket
                AddSegment(vh, new Vector2(r.xMin + 1f, r.yMax - 1f), new Vector2(r.xMin + 1f + len, r.yMax - 1f), 2f, tc);
                AddSegment(vh, new Vector2(r.xMin + 1f, r.yMax - 1f), new Vector2(r.xMin + 1f, r.yMax - 1f - len), 2f, tc);
                // Bottom-right L-bracket
                AddSegment(vh, new Vector2(r.xMax - 1f, r.yMin + 1f), new Vector2(r.xMax - 1f - len, r.yMin + 1f), 2f, tc);
                AddSegment(vh, new Vector2(r.xMax - 1f, r.yMin + 1f), new Vector2(r.xMax - 1f, r.yMin + 1f + len), 2f, tc);
            }
        }

        private static void AddSegment(VertexHelper vh, Vector2 a, Vector2 b, float thickness, Color c)
        {
            Vector2 d = b - a;
            float l = d.magnitude;
            if (l < 0.01f) return;
            d /= l;
            Vector2 n = new Vector2(-d.y, d.x) * (thickness * 0.5f);
            int s = vh.currentVertCount;
            vh.AddVert(a - n, c, Vector2.zero);
            vh.AddVert(a + n, c, Vector2.zero);
            vh.AddVert(b + n, c, Vector2.zero);
            vh.AddVert(b - n, c, Vector2.zero);
            vh.AddTriangle(s, s + 1, s + 2);
            vh.AddTriangle(s, s + 2, s + 3);
        }
    }

    // Smooth 3-band vertical gradient vignette for GFL2 vertical character pillar cards.
    internal sealed class Gfl2VignetteGraphic : MaskableGraphic
    {
        public Gfl2VignetteGraphic(IntPtr ptr) : base(ptr) { }
        public override void OnPopulateMesh(Mesh m) { var vh = new VertexHelper(); OnPopulateMesh(vh); vh.FillMesh(m); vh.Dispose(); useLegacyMeshGeneration = false; }
        private Color topC, midC, botC;
        private float midSplit = 0.48f;

        internal void SetStops(Color top, Color mid, Color bottom, float split = 0.48f)
        {
            topC = top; midC = mid; botC = bottom; midSplit = Mathf.Clamp(split, 0.1f, 0.9f);
            raycastTarget = false;
            SetVerticesDirty();
        }

        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            float ym = Mathf.Lerp(r.yMin, r.yMax, midSplit);
            vh.AddVert(new Vector2(r.xMin, r.yMin), botC, Vector2.zero);
            vh.AddVert(new Vector2(r.xMax, r.yMin), botC, Vector2.zero);
            vh.AddVert(new Vector2(r.xMin, ym), midC, Vector2.zero);
            vh.AddVert(new Vector2(r.xMax, ym), midC, Vector2.zero);
            vh.AddVert(new Vector2(r.xMin, r.yMax), topC, Vector2.zero);
            vh.AddVert(new Vector2(r.xMax, r.yMax), topC, Vector2.zero);
            vh.AddTriangle(0, 2, 3); vh.AddTriangle(0, 3, 1);
            vh.AddTriangle(2, 4, 5); vh.AddTriangle(2, 5, 3);
        }
    }

    // Subtle GFL2 45-degree industrial telemetry diagonal stripe pattern (////).
    internal sealed class Gfl2StripeGraphic : MaskableGraphic
    {
        public Gfl2StripeGraphic(IntPtr ptr) : base(ptr) { }
        public override void OnPopulateMesh(Mesh m) { var vh = new VertexHelper(); OnPopulateMesh(vh); vh.FillMesh(m); vh.Dispose(); useLegacyMeshGeneration = false; }
        internal float Pitch = 11f;
        internal float BarWidth = 3.2f;

        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width < 4f || r.height < 4f) return;
            float h = r.height;
            for (float x = r.xMin - h; x < r.xMax + h; x += Pitch)
            {
                float x0 = Mathf.Clamp(x, r.xMin, r.xMax);
                float x1 = Mathf.Clamp(x + h, r.xMin, r.xMax);
                if (x1 - x0 < 0.5f && Mathf.Abs(x - x0) > 0.5f) continue;

                Vector2 a = new Vector2(x, r.yMin);
                Vector2 b = new Vector2(x + h, r.yMax);
                Vector2 c = new Vector2(x + h + BarWidth, r.yMax);
                Vector2 d = new Vector2(x + BarWidth, r.yMin);
                // Clip horizontally to rect via RectMask2D or clamp if inside
                if (c.x < r.xMin || a.x > r.xMax) continue;
                int s = vh.currentVertCount;
                vh.AddVert(a, color, Vector2.zero);
                vh.AddVert(b, color, Vector2.zero);
                vh.AddVert(c, color, Vector2.zero);
                vh.AddVert(d, color, Vector2.zero);
                vh.AddTriangle(s, s + 1, s + 2);
                vh.AddTriangle(s, s + 2, s + 3);
            }
        }
    }

    internal sealed class LockerFinish : MaskableGraphic
    {
        public LockerFinish(IntPtr ptr) : base(ptr) { }
        public override void OnPopulateMesh(Mesh m) { var vh = new VertexHelper(); OnPopulateMesh(vh); vh.FillMesh(m); vh.Dispose(); useLegacyMeshGeneration = false; }
        private Color high, low;
        private bool hatch;

        internal void Set(Color light, Color shadow, bool marking)
        {
            high = light; low = shadow; hatch = marking; raycastTarget = false;
            SetVerticesDirty();
        }

        public override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var r = GetPixelAdjustedRect();
            mesh.AddVert(new Vector2(r.xMin, r.yMin), low, Vector2.zero);
            mesh.AddVert(new Vector2(r.xMin, r.yMax), high, Vector2.zero);
            mesh.AddVert(new Vector2(r.xMax, r.yMax), Color.Lerp(high, low, .52f), Vector2.zero);
            mesh.AddVert(new Vector2(r.xMax, r.yMin), low, Vector2.zero);
            mesh.AddTriangle(0, 1, 2); mesh.AddTriangle(0, 2, 3);
            if (!hatch || r.width < 60 || r.height < 22) return;
            var ink = new Color(0.95f, 0.45f, 0.12f, 0.08f);
            float span = Mathf.Min(30f, r.height * .28f);
            for (int i = 0; i < 6; i++)
            {
                float x = r.xMin + 4 + i * 7;
                int v = mesh.currentVertCount;
                mesh.AddVert(new Vector2(x, r.yMin), ink, Vector2.zero);
                mesh.AddVert(new Vector2(x + span, r.yMin + span), ink, Vector2.zero);
                mesh.AddVert(new Vector2(x + span + 1.6f, r.yMin + span), ink, Vector2.zero);
                mesh.AddVert(new Vector2(x + 1.6f, r.yMin), ink, Vector2.zero);
                mesh.AddTriangle(v, v + 1, v + 2); mesh.AddTriangle(v, v + 2, v + 3);
            }
        }
    }

    internal sealed class LockerList
    {
        internal readonly ScrollRect Scroll;
        internal readonly RectTransform Content;
        private readonly RectTransform viewport;
        private readonly GameObject rail;
        internal float Height { get { return viewport.rect.height; } }

        internal LockerList(RectTransform parent, string name, float x, float y, float width, float height)
        {
            var outer = LockerDraw.Box(parent, name, x, y, width, height);
            outer.gameObject.AddComponent<Image>().color = Color.clear;
            Scroll = outer.gameObject.AddComponent<ScrollRect>();
            viewport = LockerDraw.Box(outer, "Viewport", 0, 0, width - 8, height);
            viewport.gameObject.AddComponent<RectMask2D>();
            Content = LockerDraw.Box(viewport, "Content", 0, 0, width - 8, height);
            Scroll.viewport = viewport;
            Scroll.content = Content;
            Scroll.horizontal = false;
            Scroll.movementType = ScrollRect.MovementType.Clamped;
            Scroll.scrollSensitivity = 48;
            var track = LockerDraw.Image(outer, "Scroll track", width - 6, 0, 6, height, LockerDraw.Deep, true);
            rail = track.gameObject;
            var bar = track.gameObject.AddComponent<Scrollbar>();
            var thumbArea = LockerDraw.Box(track.rectTransform, "Thumb area", 0, 0, 6, height);
            LockerDraw.Stretch(thumbArea);
            var handle = LockerDraw.Image(thumbArea, "Scroll thumb", 0, 0, 4, height, LockerDraw.BorderBright, true);
            LockerDraw.Stretch(handle.rectTransform);
            handle.rectTransform.offsetMin = new Vector2(1, 0);
            handle.rectTransform.offsetMax = new Vector2(-1, 0);
            bar.handleRect = thumbArea;
            bar.targetGraphic = handle;
            bar.direction = Scrollbar.Direction.BottomToTop;
            Scroll.verticalScrollbar = bar;
        }

        internal void SetHeight(float height)
        {
            Content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(Height, height));
            rail.SetActive(height > Height + 1);
            if (height <= Height) Top();
        }

        internal void Top()
        {
            Scroll.StopMovement();
            Content.anchoredPosition = Vector2.zero;
            Scroll.verticalNormalizedPosition = 1;
        }
    }

    // Authentic Girls' Frontline 2: Exilium ("艾莫号整备室") Color & Layout Primitives
    internal static class LockerDraw
    {
        // Carbon-Titanium Neutral Surfaces
        internal static readonly Color Deep         = C(11, 13, 18);
        internal static readonly Color Back         = C(17, 20, 27);
        internal static readonly Color Panel        = C(24, 28, 37);
        internal static readonly Color Row          = C(30, 35, 46);
        internal static readonly Color Raised       = C(38, 44, 58);
        internal static readonly Color Line         = C(44, 50, 65);
        internal static readonly Color Border       = C(58, 66, 84);
        internal static readonly Color BorderBright = C(82, 93, 118);
        internal static readonly Color Black        = C(8, 10, 14);

        // Typography
        internal static readonly Color Ink   = C(242, 245, 250);
        internal static readonly Color Muted = C(158, 168, 186);
        internal static readonly Color Dim   = C(104, 114, 134);

        // Signature Elmo Persimmon Orange & Tactical Accents
        internal static readonly Color Accent       = C(242, 108, 29); // #F26C1D Elmo Orange
        internal static readonly Color AccentBright = C(255, 138, 61);
        internal static readonly Color On           = C(64, 36, 23);   // Selected Warm Amber-Dark Surface
        internal static readonly Color Gold         = C(238, 184, 75); // Commander / Signature Gold
        internal static readonly Color GoldBg       = C(56, 44, 22);

        // Covenant / High Affinity Rose-Gold
        internal static readonly Color Covenant   = C(245, 110, 138);
        internal static readonly Color CovenantBg = C(58, 28, 39);

        // Active Deployment & Live Audio Cyan-Emerald
        internal static readonly Color Green   = C(56, 214, 168);
        internal static readonly Color GreenBg = C(20, 50, 44);
        internal static readonly Color Cyan    = C(64, 196, 232);
        internal static readonly Color CyanBg  = C(20, 46, 60);

        // Hostile / Boss Crimson
        internal static readonly Color Red    = C(235, 82, 82);
        internal static readonly Color RedOn  = C(62, 24, 28);
        internal static readonly Color RedInk = C(252, 178, 178);

        internal static Color C(byte r, byte g, byte b, byte a = 255) { return new Color32(r, g, b, a); }

        internal static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
        {
            var box = new GameObject(name, Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>()).GetComponent<RectTransform>();
            box.SetParent(parent, false);
            box.anchorMin = box.anchorMax = box.pivot = new Vector2(0, 1);
            box.anchoredPosition = new Vector2(x, -y);
            box.sizeDelta = new Vector2(Mathf.Max(0f, w), Mathf.Max(0f, h));
            return box;
        }

        internal static void Stretch(RectTransform box)
        {
            box.anchorMin = Vector2.zero; box.anchorMax = Vector2.one;
            box.offsetMin = box.offsetMax = Vector2.zero;
        }

        internal static Image Image(Transform parent, string name, float x, float y, float w, float h, Color color, bool raycast = false)
        {
            var image = Box(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            image.color = color; image.raycastTarget = raycast;
            return image;
        }

        internal static Gfl2ChamferGraphic Chamfer(Transform parent, string name, float x, float y, float w, float h,
            Color top, Color bottom, Color border, float trCut = 8f, float blCut = 6f, float stroke = 1f, Color? tickColor = null, bool raycast = false)
        {
            var g = Box(parent, name, x, y, w, h).gameObject.AddComponent<Gfl2ChamferGraphic>();
            g.Configure(top, bottom, border, trCut, blCut, stroke, tickColor, raycast);
            return g;
        }

        internal static LockerIcon Icon(Transform parent, LockerGlyph glyph, float x, float y, float size, Color color)
        {
            var icon = Box(parent, glyph.ToString(), x, y, size, size).gameObject.AddComponent<LockerIcon>();
            icon.Shape = glyph; icon.color = color; icon.raycastTarget = false;
            return icon;
        }

        internal static Button Button(RectTransform r, Color normal, bool selected = false)
        {
            Graphic target = r.GetComponent<Graphic>();
            if (target == null)
            {
                var img = r.gameObject.AddComponent<Image>();
                img.color = Color.white;
                target = img;
            }
            target.raycastTarget = true;
            var button = r.gameObject.AddComponent<LockerButton>();
            button.targetGraphic = target;
            if (target is Gfl2ChamferGraphic)
                StyleChamfer(button, selected);
            else
                Style(button, normal, selected);
            return button;
        }

        internal static void StyleChamfer(Button button, bool selected)
        {
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = selected ? new Color(1.12f, 1.08f, 1.05f, 1f) : new Color(1.22f, 1.24f, 1.28f, 1f);
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(0.82f, 0.82f, 0.85f, 1f);
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.75f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            var lb = button as LockerButton;
            if (lb != null) lb.SyncTint();
        }

        internal static void Style(Button button, Color normal, bool selected = false)
        {
            var colors = button.colors;
            colors.normalColor = normal;
            colors.highlightedColor = Color.Lerp(normal, selected ? AccentBright : Ink, .18f);
            colors.selectedColor = Color.Lerp(normal, selected ? Accent : Muted, .10f);
            colors.pressedColor = Color.Lerp(normal, Black, .34f);
            colors.disabledColor = normal;
            colors.fadeDuration = .08f;
            button.colors = colors;
            var lockerButton = button as LockerButton;
            if (lockerButton != null) lockerButton.SyncTint();
        }

        internal static void Clear(RectTransform root)
        {
            if (root == null) return;
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                var child = root.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
        }
    }
}
