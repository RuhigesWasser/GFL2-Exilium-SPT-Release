using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    // Cosmetic meshes have no colliders, item objects, gameplay scripts, audio or input.
    internal static partial class SignatureVisual
    {
        private sealed class Model
        {
            public int version;
            public string name, kind;
            public Dictionary<string,float[]> slots;
            public Piece[] objects;
            public Effect[] effects;
            public Newtonsoft.Json.Linq.JArray animations;
        }
        private sealed class Piece
        {
            public string name, slot, mesh;
            public Surface[] materials;
        }
        private sealed class Surface
        {
            public string name, @base, bump, rmo, ramp, shader, keywords;
            public int queue = -1;
            public Dictionary<string,string> maps;
            public Dictionary<string,float[]> transforms, colors;
            public Dictionary<string,float> floats;
            public Dictionary<string,int[]> samplers;
            public float[] color, st, scroll;
            public bool alpha, additive, overlay;
            public float cut, emission;
        }

        private static readonly string Root = Path.Combine(Path.GetDirectoryName(typeof(SignatureVisual).Assembly.Location), "SignatureVisual");
        private static readonly Dictionary<string,Model> Models = new Dictionary<string,Model>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Warned = new HashSet<string>();
        private static void Warn(string message)
        {
            if (Warned.Add(message)) Debug.LogWarning("[SignatureVisual] " + message);
        }
        private static Model Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            name = Path.GetFileName(name);
            if (Models.TryGetValue(name, out Model cached)) return cached;
            Model model = null;
            try
            {
                string path = Path.Combine(Root, "models", name + ".json");
                if (File.Exists(path))
                {
                    var data = JsonConvert.DeserializeObject<Model>(File.ReadAllText(path));
                    if (data != null && data.version == 1 && data.objects != null && data.objects.Length > 0 &&
                        data.slots != null && string.Equals(data.name,name,StringComparison.OrdinalIgnoreCase)) model = data;
                }
            }
            catch (Exception ex) { Warn(name + " " + ex.Message); }
            Models[name] = model;
            return model;
        }

        internal static bool Available(string model) => Find(model) != null;

        // The preview's local frame is not uniform: some families have a half-turn
        // or a quarter-turn in their prefab. The authoring axis is available on every model.
        internal static Quaternion ViewerBasis(string model)
        {
            var body = Find(model);
            if (body == null || !body.slots.TryGetValue("Sight",out var m) || m?.Length != 12)
                return Quaternion.identity;
            var up = new Vector3(m[1],m[5],m[9]);
            var forward = new Vector3(m[2],m[6],m[10]);
            return Quaternion.LookRotation(forward,up);
        }

        private static int Slot(string key)
        {
            switch (key)
            {
                case "1": case "Silencer": return 1;
                case "2": case "Sight": return 2;
                case "3": case "Grip": case "Stool": return 3;
                case "4": case "Light": return 4;
                default: return 0;
            }
        }

        internal static bool Supports(string model, int slot, string partModel)
        {
            var body = Find(model);
            if (body == null || slot < 1 || slot > 4) return false;
            if (string.IsNullOrEmpty(partModel))
            {
                foreach (var k in body.slots.Keys) if (Slot(k) == slot) return true;
                return false;
            }
            var part = Find(partModel);
            return part != null && Slot(part.kind) == slot && body.slots.ContainsKey(part.kind);
        }

        // Parent is either the unscaled preview pivot or the native Weapon animation track.
        internal static GameObject Create(Transform parent, string model, IReadOnlyDictionary<string,string> parts = null,
            bool linearTarget = false, bool held = false, bool world = false, bool firstPerson=false)
        {
            var body = Find(model);
            if (body == null || !parent) return null;
            var root = new GameObject("Signature_" + body.name) { layer = parent.gameObject.layer };
            // Awake runs before parenting, so an inactive host also receives OnDestroy.
            var lease = root.AddComponent<SignatureVisualLease>();
            lease.Held = held;
            lease.World = world;
            lease.FirstPerson = world && firstPerson;
            lease.LinearTarget = linearTarget || held;
            try
            {
                root.transform.SetParent(parent,false);
                if(lease.FirstPerson)lease.HandHull=CommanderView.BodyEnvelope(body.name);
                var hidden = new HashSet<int>();
                if (parts != null)
                {
                    foreach (var selected in parts)
                    {
                        int slot = Slot(selected.Key);
                        if (!Supports(model,slot,selected.Value) || hidden.Contains(slot)) continue;
                        if (string.IsNullOrEmpty(selected.Value)) { hidden.Add(slot); continue; }
                        var part = Find(selected.Value);
                        var node = Child(root.transform,part.name);
                        try
                        {
                            Place(node,body.slots[part.kind]);
                            Build(node,part,null,lease);
                            hidden.Add(slot);
                        }
                        catch (Exception ex)
                        {
                            node.gameObject.SetActive(false);
                            Object.Destroy(node.gameObject);
                            Warn(part.name + " " + ex.Message);
                            throw;
                        }
                    }
                }
                Build(root.transform,body,hidden,lease);
                return root;
            }
            catch (Exception ex)
            {
                Warn(body.name + " " + ex.Message);
                root.SetActive(false);
                Object.Destroy(root);
                return null;
            }
        }
        private static Transform Child(Transform parent,string name)
        {
            var go = new GameObject(name) { layer = parent.gameObject.layer };
            go.transform.SetParent(parent,false);
            return go.transform;
        }
        private static void Place(Transform t, float[] a)
        {
            var x = new Vector3(a[0],a[4],a[8]);
            var y = new Vector3(a[1],a[5],a[9]);
            var z = new Vector3(a[2],a[6],a[10]);
            t.localPosition = new Vector3(a[3],a[7],a[11]);
            t.localRotation = Quaternion.LookRotation(z,y);
            t.localScale = new Vector3(Vector3.Dot(Vector3.Cross(x,y),z) < 0 ? -x.magnitude : x.magnitude,y.magnitude,z.magnitude);
        }
        private static void Build(Transform parent, Model model, HashSet<int> hidden, SignatureVisualLease lease)
        {
            foreach (var part in model.objects)
            {
                if (hidden != null && hidden.Contains(Slot(part.slot))) continue;
                var node = Child(parent,part.name);
                var filter=node.gameObject.AddComponent<MeshFilter>();
                bool pane=lease.FirstPerson && (model.kind=="Sight" || part.slot=="Sight") && PaneByMesh.ContainsKey(part.mesh);
                string region=string.IsNullOrEmpty(part.slot)?model.kind:part.slot;
                bool nearby=region=="Grip" || region=="Light" || region=="Stool";
                filter.sharedMesh = MeshAsset(part.mesh,lease,false,pane,model.name,nearby?parent:null,region=="Grip");
                if (pane) BindPane(part.mesh,filter,lease);
                if (lease.World && (part.slot=="Silencer" || model.kind=="Silencer"))
                    lease.EndPieces.Add(filter);
                if (lease.World && (part.slot=="Grip" || model.kind=="Grip"))
                    lease.HandShapes.Add(filter);
                var materials = Array.ConvertAll(part.materials,s => MaterialAsset(s,lease));
                // A glass accessory must not change the playback of unrelated
                // body emitters. Only remember a shell on the main body itself.
                if (lease.Held && parent==lease.transform && string.IsNullOrEmpty(part.slot) &&
                    Array.Exists(materials,m=>m && m.shader && m.shader.name=="GFL2Refit/HeldPremul"))
                    lease.HasLayeredBody=true;
                var renderer = node.gameObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = materials;
                if (pane && filter==lease.ViewFilter) lease.PaneMaterials=materials;
                if (lease.FirstPerson && (model.kind=="Sight" || part.slot=="Sight"))
                {
                    if (filter==lease.ViewFilter)
                    {
                        for(int i=0;i<materials.Length;i++)
                            if (part.materials[i].alpha && materials[i] && materials[i].HasProperty("_BaseColor"))
                            {
                                lease.GlassSurface=materials[i];
                                lease.PaneTint=materials[i].GetVector("_BaseColor");
                                lease.GlassEmission=materials[i].GetVector("_FinalTint");
                                break;
                            }
                    }
                    else if (part.mesh=="dc7a9acd83557cee34bca5783f860862cb0fd404adb9a5c1cd7416fda07f2a7d")
                        lease.OverlayPane=renderer;
                }
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                if (lease.World && !lease.MovingSection && materials.Length>0 &&
                    lease.Meshes.TryGetValue("section:"+part.mesh,out var section))
                {
                    var insert=lease.MovingSection=Child(node,"Refit animated section");
                    insert.gameObject.AddComponent<MeshFilter>().sharedMesh=section;
                    var sectionRenderer=insert.gameObject.AddComponent<MeshRenderer>();
                    sectionRenderer.sharedMaterial=materials[0];
                    sectionRenderer.shadowCastingMode=ShadowCastingMode.Off;
                    sectionRenderer.receiveShadows=false;
                    lease.SectionCenter=section.bounds.center;
                }
            }
            if (model.effects != null) PlayEffects(parent,model.effects,hidden,lease);
            if (model.animations != null) PlayAnimations(parent,model.animations);
        }

        private static BinaryReader Open(string kind,string id)
        {
            if (id == null || id.Length != 64 || !IsDigest(id)) throw new InvalidDataException("Invalid asset ID");
            return new BinaryReader(File.OpenRead(Path.Combine(Root,kind,id)));
        }
        private static bool IsDigest(string id)
        {
            foreach (char c in id) if (!((c >= 'a' && c <= 'f') || (c >= '0' && c <= '9'))) return false;
            return true;
        }


        // Only the central strip of the solid body matters here. A fork on
        // either side, a glow mesh or a separate decoration is not a ceiling.
        // Clip triangle edges to this strip while the imported vertices exist.
        // This runs at creation, never while following the camera.
        private static float BodyRidge(float high,Vector3[] positions,int[] indices,Quaternion basis)
        {
            const float half=.001f;
            Vector3 up=basis*Vector3.up, side=basis*Vector3.forward;
            for(int i=0;i<indices.Length;i+=3)
            {
                var a=positions[indices[i]];
                var b=positions[indices[i+1]];
                var c=positions[indices[i+2]];
                float ha=Vector3.Dot(a,up),hb=Vector3.Dot(b,up),hc=Vector3.Dot(c,up);
                if(ha<=high && hb<=high && hc<=high) continue;
                float sa=Vector3.Dot(a,side),sb=Vector3.Dot(b,side),sc=Vector3.Dot(c,side);
                if((sa>half && sb>half && sc>half)||(sa< -half && sb< -half && sc< -half))continue;
                high=RidgeEdge(high,ha,sa,hb,sb,half);
                high=RidgeEdge(high,hb,sb,hc,sc,half);
                high=RidgeEdge(high,hc,sc,ha,sa,half);
            }
            return high;
        }

        private static float RidgeEdge(float high,float a,float x,float b,float y,float half)
        {
            // Walk from the higher endpoint. The first point inside the
            // strip is the highest possible point on this edge.
            if(b>a){float h=a;a=b;b=h;float t=x;x=y;y=t;}
            if(a<=high)return high;
            if(Mathf.Abs(x)<=half)return a;
            if((x>half && y>half)||(x< -half && y< -half))return high;
            float bound=x>0?half:-half;
            return Mathf.Max(high,a+(b-a)*((bound-x)/(y-x)));
        }

        // Keep the raw span out of Stream.Read(Span)'s implicit, uncleared pool fallback.
        private static void ReadSignatureBytes(BinaryReader r, byte[] data, int count, string error)
        {
            for (int offset=0;offset<count;)
            {
                int n=r.Read(data,offset,count-offset);
                if (n<=0 || n>count-offset) throw new InvalidDataException(error);
                offset+=n;
            }
        }

        // One reclaimable exact-length scratch per size class, never a cached asset.
        [ThreadStatic] private static WeakReference<byte[]>[] uploadScratch;
        private static void ReadSignatureTexture(BinaryReader r, Texture2D tex)
        {
            long size=r.BaseStream.Length-24;
            if (size<=0 || size>67108864-24) throw new InvalidDataException("Truncated texture payload");
            int length=(int)size;
            WeakReference<byte[]> slot=null;
            byte[] bytes=null;
            if (length>=65536 && length<8388608)
            {
                int bucket=System.Numerics.BitOperations.Log2((uint)length)-16;
                var cache=uploadScratch ??= new WeakReference<byte[]>[7];
                slot=cache[bucket] ??= new WeakReference<byte[]>(null);
                if (slot.TryGetTarget(out bytes)) slot.SetTarget(null); // Nested loads cannot borrow our buffer.
            }
            if (bytes==null || bytes.Length!=length) bytes=GC.AllocateUninitializedArray<byte>(length);
            try
            {
                ReadSignatureBytes(r,bytes,length,"Truncated texture payload");
                Gfl2Bool.LoadRawTextureData(tex,bytes); // Pins precisely bytes.Length for the synchronous call.
            }
            finally
            {
                Array.Clear(bytes,0,length);
                slot?.SetTarget(bytes);
            }
        }

        private static void ReadSignatureVertices(BinaryReader r, int stride, Vector3[] positions, Vector3[] normals,
            Vector2[] uv, Vector4[] tangents, Vector2[] uv2, Color[] colors)
        {
            int width=stride*4, block=Math.Min(positions.Length,65536/width);
            var bytes=System.Buffers.ArrayPool<byte>.Shared.Rent(block*width);
            try
            {
                for (int start=0;start<positions.Length;start+=block)
                {
                    int end=Math.Min(start+block,positions.Length), length=(end-start)*width;
                    ReadSignatureBytes(r,bytes,length,"Truncated mesh vertices");
                    var f=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,float>(new ReadOnlySpan<byte>(bytes,0,length));
                    for (int i=start,j=0;i<end;i++,j+=stride)
                    {
                        positions[i] = new Vector3(f[j],f[j+1],f[j+2]);
                        normals[i] = new Vector3(f[j+3],f[j+4],f[j+5]);
                        uv[i] = new Vector2(f[j+6],f[j+7]);
                        tangents[i] = new Vector4(f[j+8],f[j+9],f[j+10],f[j+11]);
                        if (uv2!=null)
                        {
                            uv2[i] = new Vector2(f[j+12], f[j+13]);
                            colors[i] = new Color(f[j+14],f[j+15],f[j+16],f[j+17]);
                        }
                    }
                }
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(bytes,clearArray:true); }
        }

        private static void ReadSignatureIndices(BinaryReader r, int[] indices)
        {
            const string error="Truncated mesh indices";
            if (indices.Length==0) return;
            var streamType=r.BaseStream.GetType();
            if (r.GetType()==typeof(BinaryReader) && (streamType==typeof(FileStream) || streamType==typeof(MemoryStream)))
            {
                var remaining=System.Runtime.InteropServices.MemoryMarshal.AsBytes(indices.AsSpan());
                while (!remaining.IsEmpty)
                {
                    int n=r.Read(remaining);
                    if (n<=0 || n>remaining.Length) throw new InvalidDataException(error);
                    remaining=remaining.Slice(n);
                }
                return;
            }
            int length=indices.Length*4;
            var bytes=System.Buffers.ArrayPool<byte>.Shared.Rent(Math.Min(65536,length));
            try
            {
                for (int offset=0;offset<length;)
                {
                    int count=Math.Min(65536,length-offset);
                    ReadSignatureBytes(r,bytes,count,error);
                    Buffer.BlockCopy(bytes,0,indices,offset,count);
                    offset+=count;
                }
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(bytes,clearArray:true); }
        }
        private static Mesh MeshAsset(string id, SignatureVisualLease lease, bool keepReadable = false,bool pane=false,string owner=null,Transform contactPart=null,bool separate=false)
        {
            string cacheKey = keepReadable ? "fx:" + id : id;
            if (lease.Meshes.TryGetValue(cacheKey,out Mesh cached)) return cached;
            using (var r = lease.SceneTextures == null ? Open("meshes",id) : SceneTexture(lease.SceneTextures,id, true))
            {
                int version = r.ReadInt32(), count = r.ReadInt32(), groups = r.ReadInt32();
                int stride = version == 2 ? 18 : 12;
                if ((version != 1 && version != 2) || count < 1 || count > 1000000 || groups < 1 || groups > 256 ||
                    count * stride * 4L > r.BaseStream.Length - 12) throw new InvalidDataException("Bad mesh");
                if (lease.World && !lease.FirstPerson) lease.PayloadBytes501+=r.BaseStream.Length;
                var positions = new Vector3[count];
                var normals = new Vector3[count];
                var uv = new Vector2[count];
                var tangents = new Vector4[count];
                var uv2 = version == 2 ? new Vector2[count] : null;
                var colors = version == 2 ? new Color[count] : null;
                ReadSignatureVertices(r,stride,positions,normals,uv,tangents,uv2,colors);
                var mesh = new Mesh { name = "Signature_" + id.Substring(0,12) };
                lease.Meshes.Add(cacheKey,mesh);
                if (count > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.vertices = positions;
                mesh.normals = normals;
                mesh.uv = uv;
                mesh.tangents = tangents;
                if (version == 2)
                {
                    mesh.uv2=uv2;
                    // The host's CPU mesh-particle batcher consumes packed RGBA8
                    // (source vertex stream R8G8B8A8_UNORM). Supplying float4 white
                    // yielded 00 00 80 3f in the colour stream of the electric arcs.
                    if (keepReadable) mesh.colors32=Array.ConvertAll(colors,c=>(Color32)c);
                    else mesh.colors=colors;
                }
                var handHull=lease.FirstPerson && !keepReadable ? lease.HandHull : null;
                if(handHull!=null && !handHull.BeginPart(id,positions,contactPart,lease.transform,separate))
                    handHull=null;
                Surface[] bodySurfaces=null;
                if(lease.FirstPerson && !keepReadable && !pane && owner!=null)
                {
                    var body=Find(owner);
                    if(body!=null && string.IsNullOrEmpty(body.kind))
                        foreach(var piece in body.objects)
                            if(piece.mesh==id && string.IsNullOrEmpty(piece.slot))
                            {
                                bodySurfaces=piece.materials;
                                break;
                            }
                }
                mesh.subMeshCount = groups;
                for (int i=0;i<groups;i++)
                {
                    int n = r.ReadInt32();
                    if (n<0 || n%3!=0 || n>6000000 || n*4L > r.BaseStream.Length-r.BaseStream.Position)
                        throw new InvalidDataException("Bad indices");
                    var indices = new int[n];
                    ReadSignatureIndices(r,indices);
                    for (int k = 0; k < n; k++)
                        if ((uint)indices[k] >= (uint)count)
                            throw new InvalidDataException("Mesh index out of vertex bounds");
                    mesh.SetTriangles(indices,i,false);
                    if(bodySurfaces!=null && i<bodySurfaces.Length)
                    {
                        var surface=bodySurfaces[i];
                        if(surface!=null && !surface.alpha && !surface.additive && !surface.overlay)
                            lease.SolidRidge=BodyRidge(lease.SolidRidge,positions,indices,ViewerBasis(owner));
                    }
                    handHull?.Add(indices);
                }
                handHull?.Complete();
                mesh.RecalculateBounds();
                if (lease.World && !keepReadable && Sections.TryGetValue(id,out var track))
                {
                    var original=mesh.GetTriangles(0);
                    if (track.start>=0 && track.count>0 && track.start+track.count<=original.Length)
                    {
                        // Split only the verified index range. Keep UVs, normals,
                        // materials and the original fitting bounds unchanged.
                        var moving=new int[track.count];
                        var fixedPart=new int[original.Length-track.count];
                        Array.Copy(original,track.start,moving,0,moving.Length);
                        Array.Copy(original,fixedPart,track.start);
                        Array.Copy(original,track.start+track.count,fixedPart,track.start,fixedPart.Length-track.start);
                        var insert=UnityEngine.Object.Instantiate(mesh);
                        lease.Meshes.Add("section:"+id,insert);
                        insert.subMeshCount=1;
                        insert.SetTriangles(moving,0,true);
                        var b=new Bounds(positions[moving[0]],Vector3.zero);
                        foreach (var n in moving) b.Encapsulate(positions[n]);
                        insert.bounds=b;
                        insert.UploadMeshData(true);
                        mesh.SetTriangles(fixedPart,0,false);
                    }
                }
                mesh.UploadMeshData(!keepReadable && !pane);
                return mesh;
            }
        }

        private static Texture2D TextureAsset(string id, SignatureVisualLease lease)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (lease.Textures.TryGetValue(id,out Texture2D cached)) return cached;
            using (var r = lease.SceneTextures == null ? Open("textures",id) : SceneTexture(lease.SceneTextures,id))
            {
                int version = r.ReadInt32(), w = r.ReadInt32(), h = r.ReadInt32(), format = r.ReadInt32();
                int levels = r.ReadInt32(), linear = r.ReadInt32();
                if (version != 1 || w<=0 || h<=0 || w>8192 || h>8192 || levels<1 || levels>14 ||
                    r.BaseStream.Length > 67108864) throw new InvalidDataException("Bad texture");
                var tex = new Texture2D(w,h,(TextureFormat)format,levels,linear!=0);
                lease.Textures.Add(id,tex);
                tex.name = "Signature_" + id.Substring(0,12);
                ReadSignatureTexture(r,tex);
                if (lease.World && !lease.FirstPerson) lease.PayloadBytes501+=r.BaseStream.Length;
                tex.Apply(false,true);
                return tex;
            }
        }

        private static Color Tint(float[] c) => c != null && c.Length == 4 ? new Color(c[0],c[1],c[2],c[3]) : Color.white;

        private static void MainTexture(Material mat, Surface data, SignatureVisualLease lease)
        {
            if (data.@base == null) return;
            mat.mainTexture = TextureAsset(data.@base,lease);
            if (data.st == null) return;
            mat.mainTextureScale = new Vector2(data.st[0],data.st[1]);
            mat.mainTextureOffset = new Vector2(data.st[2],data.st[3]);
        }

        private static Material MaterialAsset(Surface data, SignatureVisualLease lease)
        {
            if (data.overlay) return EffectSurface(data, lease);
            var native = StudioSurface(data,lease);
            if (native != null) return native;
            // Old R1 folders retain their packed Standard maps until their asset update arrives.
            var shader = Shader.Find("Standard") ?? Shader.Find(data.alpha ? "Unlit/Transparent" : "Unlit/Texture") ?? Shader.Find("Sprites/Default");
            if (!shader) throw new InvalidOperationException("No compatible preview shader");
            var mat = lease.Own(new Material(shader) { name = data.name });
            MainTexture(mat,data,lease);
            if (mat.HasProperty("_Color")) mat.color = Tint(data.color);
            if (shader.name != "Standard") return mat;
            if (data.bump != null)
            {
                mat.SetTexture("_BumpMap",TextureAsset(data.bump,lease));
                mat.EnableKeyword("_NORMALMAP");
            }
            if (data.rmo != null && data.maps == null)
            {
                var spec = TextureAsset(data.rmo,lease);
                mat.SetTexture("_MetallicGlossMap",spec);
                mat.SetTexture("_OcclusionMap",spec);
                mat.SetFloat("_GlossMapScale",0.75f);
                mat.EnableKeyword("_METALLICGLOSSMAP");
            }
            if (data.alpha || data.cut > 0)
            {
                mat.SetFloat("_Mode",data.alpha ? 2 : 1);
                mat.SetInt("_SrcBlend",data.alpha ? (int)BlendMode.SrcAlpha : (int)BlendMode.One);
                mat.SetInt("_DstBlend",data.alpha ? (int)BlendMode.OneMinusSrcAlpha : (int)BlendMode.Zero);
                mat.SetInt("_ZWrite",data.alpha ? 0 : 1);
                mat.SetFloat("_Cutoff",data.cut);
                mat.EnableKeyword(data.alpha ? "_ALPHABLEND_ON" : "_ALPHATEST_ON");
                mat.renderQueue = data.alpha ? 3000 : 2450;
            }
            return mat;
        }
    }

    internal sealed class SignatureVisualLease : MonoBehaviour
    {
        public SignatureVisualLease(IntPtr ptr) : base(ptr) { }
        internal long PayloadBytes501;
        internal bool LinearTarget, Held, World, FirstPerson;
        internal string SceneTextures;
        internal bool HasLayeredBody;
        internal HandEnvelope HandHull;
        internal Transform MovingSection;
        internal MeshFilter ViewFilter;
        internal Mesh ClosedPane,OpenPane;
        internal Vector3 ViewLocal,ViewRight,ViewUp;
        internal bool ViewPunch;
        internal int ViewShape,ViewMotif;
        internal Vector2[] ViewContour;
        internal Vector3 ViewFrontOffset;
        internal Material[] PaneMaterials;
        internal Mesh ViewSurface;
        internal Material ViewImage;
        internal Material GlassSurface;
        internal Vector4 PaneTint,GlassEmission;
        internal MeshRenderer OverlayPane;
        internal Vector3 SectionCenter;
        internal float SolidRidge=float.NegativeInfinity;
        internal readonly List<MeshFilter> HandShapes = new List<MeshFilter>(1);
        internal readonly List<MeshFilter> EndPieces = new List<MeshFilter>(1);
        internal readonly Dictionary<string,Mesh> Meshes = new Dictionary<string,Mesh>();
        internal readonly Dictionary<string,Texture2D> Textures = new Dictionary<string,Texture2D>();
        private readonly List<Material> materials = new List<Material>();
        internal Material Own(Material mat) { materials.Add(mat); return mat; }
        private void Awake() { }
        private void OnDestroy()
        {
            foreach (var mat in materials) if (mat) Destroy(mat);
            foreach (var mesh in Meshes.Values) if (mesh) Destroy(mesh);
            foreach (var tex in Textures.Values) if (tex) Destroy(tex);
            materials.Clear();
            Meshes.Clear();
            Textures.Clear();
        }
    }
}
