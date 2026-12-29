using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    internal static partial class SignatureVisual
    {
        // The source uses paired, quasi-stationary stretch particles for a soft
        // strip along a rigid prop (32221 E1430). A camera-facing stretch in a
        // perspective camera drifts beyond the end of a scaled model. Preserve
        // the captured quad's local size, UV direction and depth instead.
        private static bool TrySurfaceStrip(Transform node,Effect e,Material mat,SignatureVisualLease lease)
        {
            if (!lease.World || e.render!=(int)ParticleSystemRenderMode.Stretch || !e.loop ||
                e.source==null || e.uniform || e.size==null || e.size.Length<2 || e.length<=0 ||
                !mat.HasProperty("_UseGIFlatten") || mat.GetFloat("_UseGIFlatten")<1.5f ||
                e.size[0][0]!=e.size[0][1] || e.size[1][0]!=e.size[1][1] ||
                Enabled(e.source["ShapeModule"]) || Enabled(e.source["VelocityModule"]) ||
                Enabled(e.source["SizeModule"]) || Enabled(e.source["ColorModule"])) return false;
            float half=e.size[0][0]*.5f, end=-e.size[1][0]*e.length;
            var mesh=new Mesh {name="Refit soft strip",hideFlags=HideFlags.HideAndDontSave};
            lease.Meshes.Add("strip:"+node.GetInstanceID(),mesh);
            mesh.vertices=new[]{new Vector3(0,-half,0),new Vector3(0,-half,end),
                                new Vector3(0,half,end),new Vector3(0,half,0)};
            mesh.uv=new[]{Vector2.up,Vector2.one,Vector2.right,Vector2.zero};
            mesh.colors=new[]{Color.white,Color.white,Color.white,Color.white};
            mesh.triangles=new[]{0,1,2,0,2,3};
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            node.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=node.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=mat;
            renderer.sortingOrder=I(e.renderer,"m_SortingOrder");
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.lightProbeUsage=LightProbeUsage.Off;
            renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
            node.gameObject.SetActive(true);
            return true;
        }

        // The barracks uses mesh bursts with a one-second lifetime and a paused
        // ring buffer as permanent inserts. A rigid local renderer keeps them
        // alive through changes of the off-screen camera's culling state.
        private static bool TryFixedEmitter(Transform node, Effect e, Material mat, SignatureVisualLease lease, bool surface)
        {
            // Capture 51640 has twelve steady mesh layers authored as a
            // one-slot pool with very fast refill instead of a single burst.
            bool filled = e.bursts != null && e.bursts.Length == 1 && e.bursts[0][0] == 0 &&
                e.bursts[0][1] >= e.capacity && e.bursts[0][4] == 1;
            bool continuous = e.capacity == 1 && e.loop && (e.prewarm || filled) &&
                e.rate * e.lifetime[0] >= 1;
            // A collapsed box shell describes a mirrored pair of sheet meshes.
            // Keep one instance on each face instead of relying on random re-emission.
            bool pair = e.hold && e.shape != null && e.shape.kind == (int)ParticleSystemShapeType.BoxShell &&
                e.shape.scale[0] == 0 && e.shape.scale[1] == 0 && e.shape.scale[2] != 0 &&
                e.bursts != null && e.bursts.Length == 1 && e.bursts[0][0] == 0 &&
                e.bursts[0][1] == 2 && e.bursts[0][4] == 1;
            bool single = e.rate <= .0001f && e.bursts != null && e.bursts.Length == 1 &&
                e.bursts[0][0] == 0 && e.bursts[0][1] == 1 && e.bursts[0][2] == 1 && e.bursts[0][4] == 1;
            if (e.source == null || e.render != 4 || e.alignment != 2 || string.IsNullOrEmpty(e.mesh) ||
                e.delay > 0 || (!continuous && !single && !pair) ||
                e.speed[0] != 0 || e.speed[1] != 0 || e.lifetime[0] != e.lifetime[1] ||
                I(e.source,"moveWithTransform") != 0 || (!continuous && !e.hold && (!e.loop || Mathf.Abs(e.lifetime[0]-e.duration) > .001f)))
                return false;
            var init = e.source["InitialModule"];
            if (I(init["startColor"],"minMaxState") != 0 || F(init["gravityModifier"],"scalar") != 0 ||
                I(init["startRotation"],"minMaxState") != 0 || I(init["startSize"],"minMaxState") != 0 ||
                F(init,"randomizeRotationDirection") > 0) return false;
            foreach (var module in e.source.Properties())
            {
                if (!module.Name.EndsWith("Module",System.StringComparison.Ordinal) ||
                    module.Name == "InitialModule" || module.Name == "EmissionModule" || module.Name == "ColorModule") continue;
                if (pair && module.Name == "ShapeModule") continue;
                if (Enabled(module.Value)) return false;
            }
            var color = e.source["ColorModule"];
            if (Enabled(color) && I(color["gradient"],"minMaxState") != 1) return false;
            var flip = V(e.renderer?["m_Flip"]);
            for (int i=0; i<3; i++)
                if ((flip[i] != 0 && flip[i] != 1) || e.size[i][0] != e.size[i][1]) return false;

            var mesh = MeshAsset(e.mesh,lease,true);
            if (mesh.vertexCount <= 12) return false; // crossed cards retain the original billboard treatment
            var draw = Child(node,"Source mesh");
            var scale = new Vector3(e.size[0][0],e.size[1][0],e.size[2][0]);
            scale = Vector3.Scale(scale,Vector3.one - 2f*flip);
            draw.localScale = scale;
            draw.localRotation = Quaternion.Euler(Vector(e.rotation)*Mathf.Rad2Deg);
            // E1468/E1471 differ only in the flipped side of their authored pivot.
            var pivot = Vector3.Scale(mesh.bounds.size,V(e.renderer?["m_Pivot"]));
            draw.localPosition = draw.localRotation * Vector3.Scale(scale,pivot);
            draw.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = draw.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.sortingOrder = I(e.renderer,"m_SortingOrder");
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            var tint = mat.GetVector("_BaseColor");
            Color initial = C(init["startColor"]?["maxColor"]);
            if (!surface && Enabled(color))
            {
                var driver = draw.gameObject.AddComponent<SignatureFxGradient>();
                driver.Setup(mat,tint,initial,GradientKeys(color["gradient"]["maxGradient"]),e.lifetime[0],e.simulationSpeed,e.loop);
            }
            else if (!surface) mat.SetVector("_BaseColor",Vector4.Scale(tint,initial.linear));
            if (pair)
            {
                Vector3 offset = Vector(e.shape.scale)*.5f;
                draw.localPosition += Vector(e.shape.position) + offset;
                var other = Child(node,"Source mesh opposite");
                other.localScale = draw.localScale;
                other.localRotation = draw.localRotation;
                other.localPosition = draw.localPosition - 2f*offset;
                other.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                var second = other.gameObject.AddComponent<MeshRenderer>();
                second.sharedMaterial = mat;
                second.sortingOrder = renderer.sortingOrder;
                second.shadowCastingMode = ShadowCastingMode.Off;
                second.receiveShadows = false;
                second.lightProbeUsage = LightProbeUsage.Off;
                second.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
            node.gameObject.SetActive(true);
            return true;
        }
    }

    // Keep the authored gradient on rigid decorations, including the independent
    // clock-face and interference layers, even when no particles need simulating.
    internal sealed class SignatureFxGradient : MonoBehaviour
    {
        public SignatureFxGradient(System.IntPtr ptr) : base(ptr) { }
        private static readonly int Tint = Shader.PropertyToID("_BaseColor");
        private Material material;
        private Vector4 original;
        private Color initial;
        private Gradient gradient;
        private float rate, started;
        private bool repeat;

        internal void Setup(Material value, Vector4 tint, Color startColor, Gradient ramp, float lifetime, float speed, bool loop)
        {
            material = value;
            original = tint;
            initial = startColor;
            gradient = ramp;
            repeat = loop;
            rate = speed/Mathf.Max(.001f,lifetime);
            Apply(0);
        }
        private void OnEnable() { started = Time.unscaledTime; }
        internal void ResetGradient501() { if (material && gradient!=null) Apply(0); }
        private void Apply(float f)
        {
            var c = initial*gradient.Evaluate(f);
            material.SetVector(Tint,Vector4.Scale(original,c.linear));
        }
        private void LateUpdate()
        {
            if (!material) return;
            float phase = (Time.unscaledTime-started)*rate;
            Apply(repeat ? Mathf.Repeat(phase,1) : Mathf.Clamp01(phase));
        }
    }
}
