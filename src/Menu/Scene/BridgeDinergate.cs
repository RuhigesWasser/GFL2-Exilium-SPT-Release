using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // 16834. The packaged rigid pose has its origin at the feet. Align its
        // ImgRound2 transform with the measured eye, not with the skinning pivot.
        private Vector3 AntOrigin = new Vector3(-3.079585f, 1.582029f, .630348f);
        private Quaternion _antMotionBasis = Quaternion.identity;
        private Vector3 _antPivot16x9;
        private Quaternion _antFacing16x9,_antDrift16x9;
        private float _antAspect;
        private Quaternion AntRest = Quaternion.LookRotation(
            new Vector3(.287915f,.071449f,.954984f), new Vector3(-.117237f,.992335f,-.038907f));
        private const float AntScale = .239f;
        private const float AntCycle = 12.833275f;

        private Transform _antBody, _antEye, _antRing, _antAlert, _antLift, _antShadow;
        private Transform _antSmallGlow, _antWideGlow;
        private Quaternion _antRingBase;
        private Material _antLiftMat;
        private Material _antIdleBeam, _antPulseMat;
        private Vector3 _antIdleColor, _antShadowDirection;
        private float _antClock;
        private Mesh _antPose, _antRim;
        private Vector3[] _antBindVertices, _antBindNormals, _antVertices, _antNormals, _antRimVertices;
        private Vector3[] _antRimNormal, _antRestRimNormal;
        private Vector4[] _antTangents, _antRestTangents;
        private Transform _antPlume, _antCore;
        private Material _antHotMat, _antMarkMat, _antHaloMat;
        private readonly List<AntLeg> _antAntennae = new List<AntLeg>(2);
        private readonly List<AntLeg> _antVisor = new List<AntLeg>(2);
        private readonly List<AntLeg> _antLegs = new List<AntLeg>(4);

        private sealed class AntLeg
        {
            internal int[] Indices;
            internal Vector3 Pivot;
            internal float Sign;
        }

        private void BuildDinergate(Transform roomRoot)
        {
            if (_antBody != null || roomRoot == null) return;
            Transform body = roomRoot.Find("BR_Dinergate_2F_Companion");
            var filter = body != null ? body.GetComponent<MeshFilter>() : null;
            var renderer = body != null ? body.GetComponent<MeshRenderer>() : null;
            Transform round = roomRoot.Find("BR_DinerHud_0415_ImgRound2");
            if (filter == null || filter.sharedMesh == null || renderer == null || round == null ||
                !_shaders.ContainsKey("ElmoLounge/RoomGlass") || !_shaders.ContainsKey("ElmoLounge/RoomAdditive"))
            {
                _log?.LogWarning("[Bridge] Dinergate pose or eye material missing. Keeping the packaged scene.");
                return;
            }

            _antBody = body;
            _antEye = round;
            // A saved pose contains the initial idle offset. Express subsequent
            // offsets in the new deck orientation without turning toward a moving camera.
            if (Manifest.companionPoint?.pos?.Length >= 3 && Manifest.companionPoint.rot?.Length >= 4)
            {
                Quaternion saved=ToQuat(Manifest.companionPoint.rot,AntRest).normalized;
                _antMotionBasis=saved*Quaternion.Inverse(AntRest);
                AntRest=saved;
                AntOrigin=ToVec3(Manifest.companionPoint.pos,AntOrigin)-_antMotionBasis*new Vector3(0,-.0017f,0);
            }
            _antPivot16x9=AntOrigin+AntRest*(Vector3.up*(.3253f*AntScale));
            _antFacing16x9=AntRest;
            _antDrift16x9=_antMotionBasis;
            // Reparent in the original pose so all three authored eye layers keep
            // their relative offsets and never drift when the body turns.
            for (int i = roomRoot.childCount - 1; i >= 0; --i)
            {
                Transform part = roomRoot.GetChild(i);
                if (part.name.StartsWith("BR_DinerHud_", StringComparison.Ordinal))
                {
                    part.SetParent(body, true);
                    MeshRenderer mr = part.GetComponent<MeshRenderer>();
                    if (mr == null || mr.sharedMaterial == null) continue;
                    bool inner = part.name.EndsWith("ImgRound1", StringComparison.Ordinal);
                    bool outer = part.name.EndsWith("ImgRound3", StringComparison.Ordinal);
                    var map = mr.sharedMaterial.GetTexture(BaseMapId);
                    mr.sharedMaterial = AntMaterial(part.name, map, new Vector3(.80f,.88f,.88f),
                        inner ? .155f : (outer ? .425f : .47f), false, outer ? 3032 : 3030);
                    if (outer)
                    {
                        _antRing = part;
                        _antRingBase = part.localRotation;
                        part.localPosition += new Vector3(0,.0037f,.0084f);
                    }
                }
                else if (part.name == "BR_Dinergate_Underglow" || part.name == "BR_Dinergate_RedAlertHalo")
                    part.gameObject.SetActive(false);
            }
            body.localScale = Vector3.one * AntScale;
            body.localPosition = AntOrigin;
            body.localRotation = AntRest;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            renderer.sharedMaterial.SetVector(RmoTexStId, new Vector4(.16f,.19f,.21f,0f));
            renderer.sharedMaterial.SetFloat(EmissiveIntensityId,.74f);
            if (_shaders.TryGetValue("ElmoLounge/BridgeAntMetal", out var coating) && coating != null && coating.isSupported)
            {
                // The hull alone uses a dynamic metal response. Preserve the original
                // albedo, BC7 tangent normal and packed smoothness/metal/AO channels.
                var original = renderer.sharedMaterial;
                var painted = new Material(coating) {name = "Dinergate.Coating",renderQueue = 2000};
                _materials.Add(painted);
                painted.SetTexture(BaseMapId,original.GetTexture(BaseMapId));
                painted.SetTexture(BumpMapId,original.GetTexture(BumpMapId));
                painted.SetTexture(RampMapId,original.GetTexture(RampMapId));
                painted.SetVector(BaseMapStId,original.GetVector(BaseMapStId));
                var hullProbe=GetOrLoadCubemap("ReflectionProbe-0_gainewCH.rawcube");
                if (hullProbe!=null) painted.SetTexture("_SourceReflection",hullProbe);
                painted.SetVector(BaseColorId,new Vector4(.956f,.927f,.921f,1f));
                painted.SetFloat(ConcealLerpId,0f);
                renderer.sharedMaterial = painted;
            }

            var quad = round.GetComponent<MeshFilter>().sharedMesh;
            var cyan = new Vector3(.10f,.80f,.84f);
            var azure = new Vector3(.01f,.68f,.74f);
            var soft = AntPattern("soft", (x,y) => Mathf.Pow(Mathf.Max(0f, 1f-x*x-y*y), 5.2f));
            var disk = AntPattern("core", (x,y) => Mathf.Clamp01((.77f-x*x-y*y)*10f));
            var liftRing = AntPattern("lift", (x,y) => {
                float r = Mathf.Sqrt(x*x+y*y);
                return Mathf.Clamp01(1f-Mathf.Abs(r-.86f)*12f) + .055f * Mathf.Clamp01((.87f-r)*8);
            });
            var alert = AntPattern("notice", (x,y) => {
                x -= .252f*y;
                float stem = Mathf.Min(.212f+.078f*y-Mathf.Abs(x), Mathf.Min(y+.15f,.81f-y));
                float dot = Mathf.Min(.19f-Mathf.Abs(x),.145f-Mathf.Abs(y+.57f));
                float ring = .021f-Mathf.Abs(Mathf.Sqrt(.63f*x*x+y*y)-.57f);
                return Mathf.Max(Mathf.Clamp01(.5f+45f*Mathf.Max(stem,dot)),
                    Mathf.Abs(x)>.31f ? .37f*Mathf.Clamp01(.5f+42f*ring) : 0f);
            });
            var flare = AntPattern("axial", (x,y) => {
                float along = (y+1)*.5f;
                return Mathf.Pow(Mathf.Clamp01(1-x*x),1.65f)*Mathf.Clamp01(along*20)*Mathf.Pow(1-along,1.5f);
            });
            // The punched-out lens is almost black before the transparent passes.
            // Place the glow immediately outside the physical rim, in eye space.
            AntCard("OpticCore",round,quad,disk,new Vector3(.62f,.70f,.70f),.36f,new Vector3(0,.038f,.115f),.187f,.187f,3031);
            _antSmallGlow = AntCard("OpticNear",round,quad,soft,new Vector3(.22f,.74f,.76f),.43f,
                new Vector3(.06f,0,.06f),3.02f,2.06f,3033);
            _antWideGlow = AntCard("OpticWide",round,quad,soft,azure,.175f,
                new Vector3(.10f,.08f,.58f),4.5f,4.60f,3034);

            _antAlert = AntNode("Dinergate.Notice", body);
            _antAlert.localPosition = new Vector3(.249276f,.472442f,-.140163f);
            _antHaloMat = AntCard("NoticeHalo",_antAlert,quad,soft,new Vector3(1f,.19f,.072f),.44f,
                Vector3.zero,.42f,.31f,3026).GetComponent<MeshRenderer>().sharedMaterial;
            _antMarkMat = AntMaterial("NoticeIcon",alert,new Vector3(.95f,.68f,.61f),.69f,false,3027);
            var mark = AntMeshNode("NoticeMark",_antAlert,quad,_antMarkMat);
            mark.localScale = new Vector3(.093f,.090f,1f);
            mark.localPosition = Vector3.back*.002f;

            var under = AntNode("Dinergate.Lift",body);
            under.localPosition = new Vector3(.002f,.057f,-.060f);
            _antPlume = AntCard("Plume",under,quad,soft,cyan,.93f,Vector3.zero,.55f,.403f,3024);
            _antLiftMat = _antPlume.GetComponent<MeshRenderer>().sharedMaterial;
            _antCore = AntCard("HotCore",under,quad,soft,new Vector3(1.09f,1.57f,1.66f),1f,
                Vector3.up*.004f,.291f,.168f,3037);
            _antHotMat = _antCore.GetComponent<MeshRenderer>().sharedMaterial;
            _antLift = AntCard("Pulse",under,quad,liftRing,new Vector3(.62f,1.3f,1.42f),.97f,
                Vector3.zero,.255f,.255f,3038);
            _antPulseMat = _antLift.GetComponent<MeshRenderer>().sharedMaterial;

            _antIdleColor = new Vector3(.006f,.50f,.54f);
            _antIdleBeam = AntMaterial("OpticScatter",flare,_antIdleColor,.21f,true,3022);
            AntMeshNode("Emitter",round,AntFan(4,.493f,.191f),_antIdleBeam);
            BuildAntMechanism(filter);
            LoadOpticClip();
            BuildAntDeckShadow(roomRoot,quad);
            TickDinergate();
            _log?.LogInfo("[Bridge] Dinergate attached to 16834 eye alignment. Moving joints = " + _antLegs.Count);
        }

        private static Transform AntNode(string name, Transform parent)
        {
            GameObject go = new GameObject(name) { layer = BridgeLayer };
            go.transform.SetParent(parent,false);
            return go.transform;
        }

        private static Transform AntMeshNode(string name, Transform parent, Mesh mesh, Material mat)
        {
            Transform t = AntNode(name,parent);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = t.gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.receiveShadows = false;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return t;
        }

        private Transform AntCard(string name, Transform parent, Mesh quad, Texture tex, Vector3 color,
            float opacity, Vector3 position, float width, float height, int queue)
        {
            Transform t = AntMeshNode(name,parent,quad,AntMaterial(name,tex,color,opacity,true,queue));
            t.localPosition = position;
            t.localScale = new Vector3(width,height,1f);
            return t;
        }

        private Texture2D AntPattern(string name, Func<float,float,float> opacity)
        {
            const int n = 128;
            var tex = new Texture2D(n,n,TextureFormat.RGBA32,true,true)
            {
                name = "Dinergate." + name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
            };
            var data = new Color32[n*n];
            for (int j = 0; j < n; ++j)
                for (int i = 0; i < n; ++i)
                    data[j*n+i] = new Color32(255,255,255,(byte)Mathf.RoundToInt(255*Mathf.Clamp01(
                        opacity(2f*(i+.5f)/n-1f,2f*(j+.5f)/n-1f))));
            tex.SetPixels32(data);
            tex.Apply(true,true);
            _textures[tex.name] = tex;
            return tex;
        }

        private static void AntTint(Material m, Vector3 rgb, float a)
        {
            m.SetVector(BaseColorId,new Vector4(rgb.x,rgb.y,rgb.z,a));
        }

        private Material AntMaterial(string name, Texture tex, Vector3 color, float opacity, bool additive, int queue)
        {
            var shader = _shaders[queue < 2500 ? "ElmoLounge/RoomBakedGI" :
                (additive ? "ElmoLounge/RoomAdditive" : "ElmoLounge/RoomGlass")];
            if (queue >= 3020 && _shaders.TryGetValue(additive ? "ElmoLounge/BridgeAntLight" :
                "ElmoLounge/BridgeAntLens", out var optic) && optic != null && optic.isSupported) shader = optic;
            var mat = new Material(shader) {name = "Dinergate." + name,renderQueue = queue};
            _materials.Add(mat);
            mat.SetTexture(BaseMapId,tex != null ? tex : _whiteTex);
            mat.SetTexture(BumpMapId,_flatBumpTex);
            mat.SetTexture(RmoTexId,_whiteTex);
            mat.SetTexture(DissolveTexId,_whiteTex);
            mat.SetTexture(RampMapId,_whiteTex);
            mat.SetVector(BaseMapStId,new Vector4(1,1,0,0));
            mat.SetVector(BumpMapStId,new Vector4(0,0,2,0));
            mat.SetVector(RmoTexStId,new Vector4(1,1,0,0));
            mat.SetVector(DissolveTexStId,Vector4.zero);
            mat.SetFloat(UseRampMapId,0f);
            mat.SetFloat(ConcealLerpId,0f);
            mat.SetFloat(EmissiveIntensityId,1.36f);
            AntTint(mat,color,opacity);
            return mat;
        }

        private Mesh AntFan(int count,float length,float width)
        {
            // Eye-space ribbons in metres, fading towards the far end.
            var v = new Vector3[count*4];
            var uv = new Vector2[v.Length];
            var triangles = new int[count*6];
            for (int i=0;i<count;i++)
            {
                float phase = Mathf.PI*(.5f+(i-1.5f)*.12f);
                Vector3 radial = new Vector3(Mathf.Cos(phase),Mathf.Sin(phase),0);
                Vector3 aim=new Vector3(.027f,.025f+(i-1.5f)*.055f,1f), side=radial;
                float len=length;
                Vector3 w = side*width;
                Vector3 near = Vector3.forward*.004f;
                int j = 4*i;
                v[j] = (near-w*.096f)/.04445f;
                v[j+1] = (near+w*.096f)/.04445f;
                v[j+2] = (aim*len-w)/.04445f;
                v[j+3] = (aim*len+w)/.04445f;
                uv[j] = Vector2.zero;
                uv[j+1] = Vector2.right;
                uv[j+2] = Vector2.up;
                uv[j+3] = Vector2.one;
                int k = i*6;
                triangles[k] = j; triangles[k+1] = j+2; triangles[k+2] = j+1;
                triangles[k+3] = j+1; triangles[k+4] = j+2; triangles[k+5] = j+3;
            }
            Mesh mesh = new Mesh {name="Dinergate.Ribbons",vertices=v,uv=uv,triangles=triangles};
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            _meshes.Add(mesh);
            return mesh;
        }

        private void BuildAntMechanism(MeshFilter filter)
        {
            Mesh src = filter.sharedMesh;
            if (!src.isReadable || src.subMeshCount != 1) return;
            _antBindVertices = src.vertices;
            _antBindNormals = src.normals;
            if (_antBindNormals.Length != _antBindVertices.Length) return;
            int[] tris = src.triangles;
            // Find each mechanical strut by topology and size. Weld duplicate
            // seam vertices for grouping only, so original UVs stay untouched.
            int[] parent = new int[_antBindVertices.Length];
            int Root(int k)
            {
                while (parent[k]!=k) { parent[k] = parent[parent[k]]; k = parent[k]; }
                return k;
            }
            var weld = new Dictionary<Vector3Int,int>();
            for (int i=0;i<parent.Length;i++)
            {
                var key = Vector3Int.RoundToInt(_antBindVertices[i]*10000);
                if (!weld.TryGetValue(key,out int id)) weld[key] = id = i;
                parent[i]=id;
            }
            for (int i=0;i<tris.Length;i+=3)
            {
                int a = Root(tris[i]);
                parent[Root(tris[i+1])] = a;
                parent[Root(tris[i+2])] = a;
            }
            var groups = new Dictionary<int,List<int>>();
            for (int i=0;i<parent.Length;i++)
            {
                int a = Root(i);
                if (!groups.TryGetValue(a,out var g)) groups[a] = g = new List<int>();
                g.Add(i);
            }
            foreach (var group in groups.Values)
            {
                var box = new Bounds(_antBindVertices[group[0]],Vector3.zero);
                foreach (int i in group) box.Encapsulate(_antBindVertices[i]);
                // Two shallow, mirrored slides above the optical aperture.
                // Keep them rigid, including their edge bevels and UV seams.
                if (box.min.y>.44f && box.max.y<.54f && box.min.z>.15f &&
                    box.size.x>.1f && box.size.y>.05f)
                {
                    _antVisor.Add(new AntLeg {
                        Indices=group.ToArray(), Pivot=box.center, Sign=Mathf.Sign(box.center.x)
                    });
                    continue;
                }
                if (box.max.y>.60f && box.min.y>.49f && Mathf.Abs(box.center.x)>.11f)
                {
                    float side=Mathf.Sign(box.center.x);
                    _antAntennae.Add(new AntLeg {
                        Indices=group.ToArray(), Pivot=new Vector3(side*.128f,.519f,.070f),Sign=side
                    });
                    continue;
                }
                if (box.min.y > .08f || box.size.y < .16f || box.size.x > .06f || Mathf.Abs(box.center.x)<.11f) continue;
                bool front = box.center.z>0f;
                _antLegs.Add(new AntLeg {
                    Indices=group.ToArray(),
                    Pivot=new Vector3(box.center.x,front ? .210f:.243f,front ? .137f:-.178f),
                    Sign = front ? -1f : 1f
                });
            }
            _antVertices = src.vertices;
            _antNormals = src.normals;
            _antRimVertices = src.vertices;
            _antTangents = src.tangents;
            _antRestTangents = src.tangents;
            // Average extrusion normals only at shared positions. Independent
            // face normals at the pressed metal seams tear the outline apart.
            _antRestRimNormal = new Vector3[parent.Length];
            _antRimNormal = new Vector3[parent.Length];
            for(int i=0;i<parent.Length;i++)
                _antRimNormal[weld[Vector3Int.RoundToInt(_antBindVertices[i]*10000)]] += _antBindNormals[i];
            for(int i=0;i<parent.Length;i++)
                _antRestRimNormal[i]=_antRimNormal[weld[Vector3Int.RoundToInt(_antBindVertices[i]*10000)]].normalized;
            Array.Copy(_antRestRimNormal,_antRimNormal,parent.Length);
            _antPose = Instantiate(src);
            _antPose.MarkDynamic();
            _meshes.Add(_antPose);
            filter.sharedMesh = _antPose;
            _antRim = Instantiate(src);
            _antRim.MarkDynamic();
            _meshes.Add(_antRim);
            for (int i=0;i<tris.Length;i+=3)
            {
                int k=tris[i]; tris[i]=tris[i+2]; tris[i+2]=k;
            }
            _antRim.triangles = tris;
            AntMeshNode("Dinergate.Outline",_antBody,_antRim,
                AntMaterial("Contour",_whiteTex,new Vector3(.072f,.085f,.096f),1f,false,2010));
        }

        private void SetAntJoint(AntLeg leg,Quaternion rotation)
        {
            foreach (int k in leg.Indices)
            {
                _antVertices[k]=leg.Pivot+rotation*(_antBindVertices[k]-leg.Pivot);
                _antNormals[k]=rotation*_antBindNormals[k];
                _antRimNormal[k]=rotation*_antRestRimNormal[k];
                if(k>=_antTangents.Length) continue;
                Vector4 old=_antRestTangents[k];
                Vector3 dir=rotation*new Vector3(old.x,old.y,old.z);
                _antTangents[k]=new Vector4(dir.x,dir.y,dir.z,old.w);
            }
        }

        private void PoseAntLegs(float phase,float gesture)
        {
            if (_antPose == null) return;
            foreach (var leg in _antLegs)
            {
                float side = Mathf.Sign(leg.Pivot.x);
                float rest=leg.Sign<0 ? (side>0?18f:-31f) : (side>0?-18f:7f);
                float flex=2f*Mathf.Sin(phase+side*.4f+leg.Sign)+14f*gesture;
                float cant=leg.Sign<0 && side>0 ? 3.5f : 0;
                SetAntJoint(leg,Quaternion.Euler(rest+leg.Sign*flex,0,cant+side*4f*gesture));
            }
            float lidTravel=.0205f+.002f*Mathf.Sin(phase)-.006f*gesture;
            foreach (var plate in _antVisor)
            {
                var displacement=new Vector3(0,-lidTravel,.007f);
                foreach (int k in plate.Indices) _antVertices[k]=_antBindVertices[k]+displacement;
            }
            foreach (var a in _antAntennae)
                SetAntJoint(a,Quaternion.Euler(-3f+2f*Mathf.Sin(phase+.2f*a.Sign),
                    0f,a.Sign*(4f+11f*gesture+.9f*Mathf.Sin(phase*2))));
            UploadAntSkin();
        }

        private void UploadAntSkin()
        {
            for (int i=0;i<_antVertices.Length;i++)
                _antRimVertices[i] = _antVertices[i]+.0031f*_antRimNormal[i];
            _antPose.vertices = _antVertices;
            _antPose.normals = _antNormals;
            if (_antTangents.Length==_antVertices.Length) _antPose.tangents=_antTangents;
            _antRim.vertices = _antRimVertices;
        }

        // This scene bundle shades the room in a custom pass. Supply a local
        // projected deck silhouette without changing any Unity global lights.
        private void BuildAntDeckShadow(Transform room,Mesh quad)
        {
            if (_antPose == null) return;
            Vector3 sun = new Vector3(MainLightDirVec.x,MainLightDirVec.y,MainLightDirVec.z);
            if (sun.y<.2f) return;
            _antShadowDirection = sun/sun.y;
            const int n=128;
            const float extent=.46f;
            var projected = new Vector2[_antBindVertices.Length];
            for (int i=0;i<projected.Length;i++)
            {
                Vector3 v=AntRest*((_antBindVertices[i]-Vector3.up*.3253f)*AntScale);
                v -= _antShadowDirection*v.y;
                projected[i] = new Vector2(v.x,-v.z)*(n/extent)+new Vector2(n/2,n/2);
            }
            var mask=new float[n*n];
            var triangles=_antPose.triangles;
            for (int i=0;i<triangles.Length;i+=3)
            {
                Vector2 a=projected[triangles[i]], b=projected[triangles[i+1]], c=projected[triangles[i+2]];
                Vector2 low=Vector2.Min(a,Vector2.Min(b,c)), high=Vector2.Max(a,Vector2.Max(b,c));
                Vector2 u=b-a,v=c-a;
                float denom=u.x*v.y-u.y*v.x;
                if(Mathf.Abs(denom)<.01f) continue;
                for (int y=Mathf.Max(0,(int)low.y);y<=high.y && y<n;y++)
                    for (int x=Mathf.Max(0,(int)low.x);x<=high.x && x<n;x++)
                    {
                        Vector2 p=new Vector2(x+.5f,y+.5f)-a;
                        float s=(p.x*v.y-p.y*v.x)/denom, t=(u.x*p.y-u.y*p.x)/denom;
                        if (s>=0f && t>=0f && s+t<=1f) mask[y*n+x]=1f;
                    }
            }
            var blurred=new float[mask.Length];
            for (int pass=0;pass<4;pass++)
            {
                int offset=pass%2==0?1:n;
                for(int i=3*n;i<mask.Length-3*n;i++)
                    blurred[i]=(mask[i]*4+2*(mask[i-offset]+mask[i+offset])+mask[i-2*offset]+mask[i+2*offset])*.1f;
                var tmp=mask; mask=blurred; blurred=tmp;
            }
            Texture2D tex=AntPattern("SunShadow",(x,y)=>mask[(int)((y+1)*.5f*n)*n+(int)((x+1)*.5f*n)]);
            _antShadow=AntMeshNode("Dinergate.DeckShadow",room,quad,
                AntMaterial("DeckShadow",tex,new Vector3(.012f,.019f,.03f),.36f,false,3001));
            _antShadow.localScale=new Vector3(extent,extent,1);
            _antShadow.localRotation=Quaternion.Euler(-90,0,0);
        }

        // The 35 s capture contains a 6.4166 s repeated motion. Each sample
        // stores seconds, rise in mm, translation along +Z in mm, and pitch.
        // These are stage coordinates. The rig does not follow a screen-space path.
        private static readonly Vector4[] AntFlight =
        {
            new Vector4(0f,    -1.7f,  0f,    0f),
            new Vector4(.67f,   6.5f, -.7f,  -4f),
            new Vector4(1.51f, -3.9f, -.4f,   1f),
            new Vector4(2.37f,  6.5f, -.7f,  -4f),
            new Vector4(3.17f, -3.9f, -.4f,   1f),
            new Vector4(4.17f,  6.5f, -.7f,  -4f),
            new Vector4(4.89f, -2.4f, -.3f,   1f),
            new Vector4(4.95f, -2.4f, -.3f,   1f),
            new Vector4(5.02f, 15.4f,  .3f,  -6f),
            new Vector4(5.095f,35.7f,  .8f, -10f),
            new Vector4(5.18f, 22.4f, 2.7f,  -7f),
            new Vector4(5.29f, -7.7f, 3.3f,   8f),
            new Vector4(5.37f,-18.9f,-1.7f,  18f),
            new Vector4(5.45f,  2.3f, 4.7f,   0f),
            new Vector4(5.56f, 41.9f,11.2f, -10f),
            new Vector4(5.625f,37.4f,21.6f,  -4f),
            new Vector4(5.70f, 39.9f,30.5f,   9f),
            new Vector4(5.78f, 13.0f,28.2f,  16f),
            new Vector4(5.86f,-14.7f,28.3f,   1f),
            new Vector4(5.96f,-12.5f,17.1f,   1f),
            new Vector4(6.08f, -7.0f, 2.7f,   2f),
            new Vector4(6.23f, -4.0f, -.8f,   1f),
            new Vector4(AntCycle*.5f,-1.7f,0f,0f)
        };

        private static Vector4 AntMotion(float time)
        {
            int i = 0;
            int last = AntFlight.Length-1;
            while (i<last-1 && AntFlight[i+1].x<time) ++i;
            var a=AntFlight[i]; var b=AntFlight[i+1];
            var p=AntFlight[i==0?last-1:i-1];
            var q=AntFlight[i+1==last?1:i+2];
            if(i==0) p.x-=AntCycle*.5f;
            if(i+1==last) q.x+=AntCycle*.5f;
            float dt=b.x-a.x, t=Mathf.Clamp01((time-a.x)/dt);
            Vector4 v0=(b-p)*(dt/(b.x-p.x));
            Vector4 v1=(q-a)*(dt/(q.x-a.x));
            return Vector4.LerpUnclamped(a,b,t*t*(3-2*t))+
                   t*(1-t)*((1-t)*v0-t*v1);
        }

        // Use the saved 16:9 composition as an absolute reference. Resizing
        // shifts the rest pivot in camera space, independently of the actual
        // hovering motion and any user adjustment of the UI receiver.
        private void FitProjector(float aspect)
        {
            if(aspect<=0f || Mathf.Abs(aspect-_antAspect)<.0001f)return;
            _antAspect=aspect;
            var right=_bridgeCamLocalRot*Vector3.right;
            var ray=_antPivot16x9-_bridgeCamLocalPos;
            var delta=right*(Vector3.Dot(ray,right)*(aspect*(9f/16f)-1f));
            var turn=Quaternion.FromToRotation(ray,ray+delta);
            AntRest=turn*_antFacing16x9;
            _antMotionBasis=turn*_antDrift16x9;
            AntOrigin=_antPivot16x9+delta-AntRest*(Vector3.up*(.3253f*AntScale));
        }

        private void TickDinergate()
        {
            if (_antBody == null || StageCamera == null || _antLift == null) return;
            // The near subject leaves the left edge around t=.22. Allow it to
            // move completely outside the frustum before suspending animation.
            bool show=HoloFlightProgress<.35f;
            if (_antBody.gameObject.activeSelf!=show) _antBody.gameObject.SetActive(show);
            if (_antShadow!=null && _antShadow.gameObject.activeSelf!=show) _antShadow.gameObject.SetActive(show);
            if (!show) return;

            FitProjector(StageCamera.aspect);
            _antClock=Mathf.Repeat(_antClock+Mathf.Min(.08f,Time.unscaledDeltaTime),AntCycle);
            float phase=_antClock*(Mathf.PI*2/AntCycle);
            Vector3 pivot=Vector3.up*(.3253f*AntScale);
            if(_optic!=null)MoveCompanion(Mathf.Min(.08f,Time.unscaledDeltaTime));
            else
            {
                float shortTime=Mathf.Repeat(_antClock,AntCycle*.5f);
                // The idle sample shows three small rises followed by two quick
                // hops, then a glance to the side. Blend into the observed period.
                Vector4 motion=AntMotion(shortTime);
                float glance=Mathf.Clamp01(motion.z/30f);
                float gesture=Mathf.Clamp01((Mathf.Abs(motion.w)-4f)/14f);
                Vector3 drift=new Vector3(Mathf.Min(0,motion.w*.16f),motion.y,motion.z)*.001f;
                Vector3 origin=AntOrigin;
                Quaternion orientation=AntRest;
                Quaternion tilt=Quaternion.Euler(motion.w,
                    -glance*2f-gesture*1.2f,-glance*1.7f+.78f*Mathf.Sin(phase*7));
                _antBody.localRotation=orientation*tilt;
                Vector3 position=origin+_antMotionBasis*drift+orientation*pivot-_antBody.localRotation*pivot;
                // Only soften the two high ascents. Use the lens centre, including
                // the movement caused by pitching the chassis, in the fixed E
                // camera basis. This keeps the display and its tracking independent.
                Vector3 lens=_antEye.localPosition*AntScale;
                Vector3 atRest=origin+_antMotionBasis*(Vector3.down*.0017f)+orientation*lens;
                Vector3 up=_bridgeCamLocalRot*Vector3.up;
                float above=Vector3.Dot(position+_antBody.localRotation*lens-atRest,up)-.011f;
                if(above>0f)position-=up*(above-.006f*(1f-Mathf.Exp(-above/.006f)));
                _antBody.localPosition=position;
                PoseAntLegs(phase*8,gesture);
            }

            Quaternion cameraRotation=StageCamera.transform.rotation;
            _antAlert.rotation=cameraRotation;
            _antAlert.localPosition=new Vector3(.249276f,.472442f+.004f*Mathf.Sin(phase*6),-.140163f);
            if (_antRing!=null) _antRing.localRotation=_antRingBase*Quaternion.Euler(0,0,phase*Mathf.Rad2Deg*5);
            _antSmallGlow.localScale=new Vector3(3.02f,2.06f,1f)*(1f+.036f*Mathf.Sin(phase*12));
            _antWideGlow.localScale=new Vector3(4.5f,4.6f,1f);
            float attention=.94f+.06f*Mathf.Sin(phase*12);
            AntTint(_antMarkMat,new Vector3(.97f,.72f,.67f),.84f*attention);
            AntTint(_antHaloMat,new Vector3(1f,.17f,.07f),.45f*attention);
            float cycle=Mathf.Repeat(phase*18/(2*Mathf.PI),1f);
            _antLift.localPosition=Vector3.up*(.028f-.093f*cycle);
            _antLift.localScale=Vector3.one*(.201f+.085f*cycle);
            _antLift.localRotation=Quaternion.Euler(90,0,0);
            AntTint(_antPulseMat,new Vector3(.62f,1.3f,1.42f),
                Mathf.Sin(cycle*Mathf.PI)*1.04f);
            _antPlume.rotation=cameraRotation;
            _antCore.rotation=cameraRotation;
            AntTint(_antLiftMat,new Vector3(.075f,.85f,.90f),.64f+.055f*Mathf.Sin(phase*18));
            AntTint(_antHotMat,new Vector3(1.09f,1.57f,1.66f),.655f+.051f*Mathf.Sin(phase*18+.32f));
            float shaft=1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.075f,.214f,HoloFlightProgress));
            AntTint(_antIdleBeam,_antIdleColor,shaft*(.16f+.024f*Mathf.Sin(phase*9)));
            if (_antShadow!=null)
            {
                Vector3 p=_antBody.localPosition+_antBody.localRotation*pivot;
                _antShadow.localPosition=p-_antShadowDirection*(p.y-.7032f);
            }

        }

        public Vector2 DinergateEyeViewport()
        {
            if (_antEye==null || StageCamera==null || !_antEye.gameObject.activeInHierarchy) return new Vector2(-1,-1);
            Vector3 p=StageCamera.WorldToViewportPoint(_antEye.position);
            return p.z>StageCamera.nearClipPlane ? new Vector2(p.x,p.y) : new Vector2(-1,-1);
        }

    }
}
