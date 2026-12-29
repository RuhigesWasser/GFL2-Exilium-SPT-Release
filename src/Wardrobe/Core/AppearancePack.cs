using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using PackIndices = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>;
using PackVertices = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<UnityEngine.Vector3>;

namespace Gfl2.Destroyer
{
    internal sealed class NativeBone
    {
        public string Name;
        public int Parent;
        public Matrix4x4 Bind;
    }

    internal sealed class MaterialInfo
    {
        public string Name, Base, Normal, Gloss;
        public byte Style;
    }

    internal sealed class OutfitPart
    {
        public Mesh Mesh;
        public Mesh FirstPersonMesh;
        public bool FirstPersonChecked;
        public int[] Bones, MaterialIds;
        public Material[] SlotMaterials;
    }

    internal struct BodySurfaceProfile
    {
        public float SkullRadius;
        public float UpperBackExtent;
        public float GluteBackExtent;
        public float PelvisRadius;
        public float UpperArmRadius;
        public float ForearmRadius;
        public float ThighRadius;
        public float CalfRadius;

        public static BodySurfaceProfile Default => new BodySurfaceProfile
        {
            SkullRadius = 0.050f,
            UpperBackExtent = 0.086f,
            GluteBackExtent = 0.115f,
            PelvisRadius = 0.084f,
            UpperArmRadius = 0.032f,
            ForearmRadius = 0.028f,
            ThighRadius = 0.068f,
            CalfRadius = 0.050f
        };
    }

    internal struct BustProfile
    {
        public bool HasBreasts;
        public float Protrusion;
        public float VolumeFactor;
        public float RigidFrontCoverFactor;
        public float FrontCoverGap;

        public static BustProfile Default => new BustProfile
        {
            HasBreasts = false,
            Protrusion = 0.095f,
            VolumeFactor = 0.75f,
            RigidFrontCoverFactor = 0f,
            FrontCoverGap = 0.050f
        };
    }

    internal struct MeshSeamEdge
    {
        public int BoneA;
        public int BoneB;
        public int Strength;
        public float RestDist;
    }

    internal sealed class Binding
    {
        public Mesh Mesh;
        public Transform[] Bones;
        internal Material[] Materials;
        internal FirstPersonHandPose Hand;
        internal float RetryHandsAt;
        internal bool CurrentHands => Hand!=null ? Hand.Valid : RetryHandsAt<=0 || Time.unscaledTime<RetryHandsAt;
    }

    internal sealed partial class AppearancePack : IDisposable
    {
        private static readonly string[] PartNames = { "Body", "Feet", "Head", "Hands" };
        private readonly string directory, commonDirectory;
        private readonly bool isEnemyPack;
        internal string PackDirectory { get { return directory; } }
        internal bool IsEnemyPack { get { return isEnemyPack; } }
        internal readonly AppearancePack MaterialOwner;
        private readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
        private Material[] gf2Materials;
        private NativeHeadLighting characterLight;
        private MountPose mountPose;
        private MountPose displayMount;
        private RigPolicy rigPolicy;
        internal RigPolicy Policy { get { return rigPolicy; } }
        private JointResponseProfile jointResponse;
        internal PresentationMotion Motion {get;private set;}
        internal SecondaryMotionLibrary SecondaryMotion {get;private set;}
        internal MascotLocomotion MascotMotion {get;private set;}
        private Rendering.NativeLibrary originalLibrary;
        internal Rendering.NativeLibrary OriginalLibrary {get{return MaterialOwner==this?originalLibrary:MaterialOwner.OriginalLibrary;}}
        internal bool EnableOriginalShaders {get;set;} = true;
        internal int ColorMaxEdgeOverride {get;set;}
        private AssetBundle headCatalog, bodyCatalog, sharedCharCatalog, sharedEnemyCatalog, sharedCommonCatalog;
        private SharedTexBindingsManifest sharedTexBindings;
        private Material portraitCoverage;

        [Serializable]
        private sealed class SharedTexBindingsManifest
        {
            public int version;
            public Dictionary<string, Dictionary<string, string>> materials;
        }
        internal Material PortraitCoverage { get {return MaterialOwner==this?portraitCoverage:MaterialOwner.PortraitCoverage;} }
        private Material irisFloor;
        internal Material IrisFloor {get{return MaterialOwner==this?irisFloor:MaterialOwner.IrisFloor;}}
        internal bool UsesNativeMaterials { get; private set; }
        private bool usesWideBoneIndices;
        private bool submeshesOptimized;
        private readonly Dictionary<string, Mesh> fallbackMeshes = new Dictionary<string, Mesh>();
        private readonly OutfitPart[] parts = new OutfitPart[4];
        private Vector3[] gearFitCinchedS0Pos, gearFitCinchedS0Nrm;
        private Vector3[] gearFitArmbandS0Pos, gearFitArmbandS0Nrm;
        private Vector3[] gearFitBothS0Pos, gearFitBothS0Nrm;
        private Vector3[] gearFitPauldronS0Pos, gearFitPauldronS0Nrm;
        private Vector3[] gearFitGorgetS0Pos, gearFitGorgetS0Nrm;
        private Vector3[] gearFitHelmetS2Pos, gearFitHelmetS2Nrm;
        private Vector3[] gearFitBalaS2Pos, gearFitBalaS2Nrm;
        private readonly Mesh[] bodyGearMeshes = new Mesh[10];
        private readonly Mesh[] headGearMeshes = new Mesh[6];
        private CommanderDynamicHeadFitter dynamicHeadFitter;
        private CommanderReverseGearMapper reverseGearMapper;
        private int headAnchorVertex = -1;
        private NativeBone[] rig;
        private SourceBone[] originalRig;
        private bool[] weightedSourceBones;
        private MaterialInfo[] descriptions;
        private float bodyChestClearance = 0.18f;
        private float bodyTorsoHalfWidth = 0.125f;
        private float bodyBootFloorY = float.PositiveInfinity;
        private float bodyHeadCrownY = float.NegativeInfinity;
        private Vector3 measuredHeadLocalCenter = new Vector3(0f, 0.075f, 0.015f);
        private float measuredHeadRadius = 0.105f;
        private Vector3 measuredMascotBodyLocalCenter = new Vector3(0f, 0.25f, 0f);
        private BodySurfaceProfile bodySurface = BodySurfaceProfile.Default;
        private BustProfile bustProfile = BustProfile.Default;
        private readonly Dictionary<long, int> seamCounts = new Dictionary<long, int>(128);
        private MeshSeamEdge[] meshSeams = Array.Empty<MeshSeamEdge>();

        private void ValidateJointFrame(JointResponse response)
        {
            int driver=Array.FindIndex(originalRig,b=>b.Name==response.driver),bone=Array.FindIndex(originalRig,b=>b.Name==response.bone);
            if(driver<0||bone<0||originalRig[bone].Parent<0||originalRig[driver].Parent<0)
                throw new InvalidDataException("Joint response hierarchy does not match the geometry.");
            var driverRest=originalRig[originalRig[driver].Parent].Bind*originalRig[driver].Rest;
            var boneRest=originalRig[driver].Bind*originalRig[bone].Rest;
            var p=response.restPosition;
            if(p==null||p.Length!=3||Array.Exists(p,x=>float.IsNaN(x)||float.IsInfinity(x))||
               Vector3.Distance(new Vector3(p[0],p[1],p[2]),boneRest.GetColumn(3))>.0001f||
               Quaternion.Angle(ResponseRotation(response.driverRestRotation),driverRest.rotation)>.2f||
               Quaternion.Angle(ResponseRotation(response.restRotation),boneRest.rotation)>.2f)
                throw new InvalidDataException("Joint response coordinate frame does not match the geometry: "+response.bone);
        }
        private void ValidateCollarRange(CollarRange range)
        {
            if(range==null||range.axis==null||range.axis.Length!=3||range.up==null||range.up.Length!=3)
                throw new InvalidDataException("Invalid directional shoulder frame.");
            var numbers=new[]{range.axis[0],range.axis[1],range.axis[2],range.up[0],range.up[1],range.up[2],range.yawMin,range.yawMax,range.pitchMin,range.pitchMax};
            if(Array.Exists(numbers,x=>float.IsNaN(x)||float.IsInfinity(x))||range.yawMin>0||range.yawMax<0||range.pitchMin>0||range.pitchMax<0||range.yawMin<=-180||range.yawMax>=180||range.pitchMin<=-90||range.pitchMax>=90)
                throw new InvalidDataException("Invalid directional shoulder limits.");
            int bone=Array.FindIndex(originalRig,b=>b.Name==range.bone),child=Array.FindIndex(originalRig,b=>b.Name==range.child);
            if(bone<0||child<0||originalRig[child].Parent!=bone||originalRig[bone].Parent<0)
                throw new InvalidDataException("Shoulder constraint hierarchy does not match the geometry.");
            var axis=new Vector3(range.axis[0],range.axis[1],range.axis[2]);var up=new Vector3(range.up[0],range.up[1],range.up[2]);
            var parent=originalRig[originalRig[bone].Parent].Bind;
            Vector3 expected=(parent*originalRig[child].Rest).GetColumn(3)-(parent*originalRig[bone].Rest).GetColumn(3);
            if(Mathf.Abs(axis.sqrMagnitude-1)>.001f||Mathf.Abs(up.sqrMagnitude-1)>.001f||Mathf.Abs(Vector3.Dot(axis,up))>.001f||Vector3.Angle(axis,expected)>.2f)
                throw new InvalidDataException("Shoulder constraint axes do not match the geometry.");
        }
        private static Quaternion ResponseRotation(float[] q)
        {
            if(q==null||q.Length!=4||Array.Exists(q,x=>float.IsNaN(x)||float.IsInfinity(x)))
                throw new InvalidDataException("Invalid joint response coordinate rotation.");
            var value=new Quaternion(q[0],q[1],q[2],q[3]);
            if(Mathf.Abs(Quaternion.Dot(value,value)-1f)>.001f)throw new InvalidDataException("Nonunit joint response coordinate rotation.");
            return value;
        }

        private AssetBundle LoadLibrary(string part)
        {
            string file = Path.Combine(directory, "Materials", "destroyer-29186-" + part + ".bundle");
            var bundle = BundleLease.OpenOutfit(file);
            if (bundle == null) throw new InvalidDataException("Could not load " + file);
            return bundle;
        }

        internal bool IsValidSlotMesh(int slot, Mesh m)
        {
            if (m == null || slot < 0 || slot >= parts.Length || parts[slot] == null) return false;
            if (m == parts[slot].Mesh || (ActivePresentation != null && m == ActivePresentation.MeshAt(slot))) return true;
            // The source hand mesh and the compatible remap both belong to this outfit.
            if (slot == 3) return m==handShape?.Mesh || fallbackMeshes.ContainsValue(m);
            if (slot == 0)
            {
                for (int i = 0; i < bodyGearMeshes.Length; i++)
                    if (bodyGearMeshes[i] != null && m == bodyGearMeshes[i]) return true;
            }
            if (slot == 1 && m == parts[1].FirstPersonMesh) return true;
            if (slot == 2)
            {
                for (int i = 0; i < headGearMeshes.Length; i++)
                    if (headGearMeshes[i] != null && m == headGearMeshes[i]) return true;
                if (dynamicHeadFitter != null && dynamicHeadFitter.OwnsMesh(m)) return true;
            }
            return false;
        }

        public string Summary()
        {
            string[] counts = new string[parts.Length];
            for (int i = 0; i < counts.Length; ++i) counts[i] = PartNames[i] + "=" + parts[i].Mesh.vertexCount;
            return string.Join(", ", counts);
        }

        public OriginalRig CreateOriginalRig(
            Dictionary<string,Transform> lookup,
            bool portrait=false,
            EFT.Player ownerPlayer=null,
            int bodyId=0,
            EFT.NextObservedPlayer.ObservedPlayerView ownerObserved=null,
            global::MenuPlayerPoser ownerPoser=null)
        {
            float resolvedBootFloor = float.IsInfinity(bodyBootFloorY) ? 0.0887f : bodyBootFloorY;
            PrepareHairContacts();
            var instance = new OriginalRig(
                originalRig, rig, lookup, mountPose, Motion, portrait, rigPolicy, jointResponse,
                ownerPlayer, bodyId, ownerObserved, ownerPoser, bodyChestClearance, bodyTorsoHalfWidth,
                resolvedBootFloor, bodySurface, meshSeams, SecondaryMotion, bodyHeadCrownY, bustProfile,
                weightedSourceBones, measuredHeadLocalCenter, measuredHeadRadius, measuredMascotBodyLocalCenter, MascotMotion, isEnemyPack ? this : null);
            if (hairContacts != null) instance.ConfigureOrnaments(hairContacts, bodyPaletteLength);
            // Equipped squad portraits also run the free-arm solver.
            // The contact arrays are read only by that pose, never by
            // refit clips, resident idles or ordinary menu poses.
            if (!isEnemyPack)
            {
                instance.HipSurface = hipPoints;
                instance.HandContactWeights = weightedSourceBones;
            }
            return instance;
        }

        public Binding Bind(int slot, Dictionary<string, Transform> lookup, OriginalRig original)
        {
            EnsureMaterialsReady();
            OutfitPart piece = parts[slot];
            if(slot!=3) return original==null?null:new Binding{Mesh=piece.Mesh,Bones=original.RenderPalette(slot,piece.Bones)};
            var targets = new Transform[piece.Bones.Length];
            var selected = new int[targets.Length];
            bool fallback = false;
            for (int i = 0; i < targets.Length; ++i)
            {
                int wanted = piece.Bones[i], actual = wanted;
                Transform value = null;
                for (int step = 0; actual >= 0 && step < rig.Length; ++step)
                {
                    if (lookup.TryGetValue(rig[actual].Name, out value) && value != null) break;
                    value = null; actual = rig[actual].Parent;
                }
                if (value == null) return null;
                selected[i] = actual; targets[i] = value; fallback |= actual != wanted;
            }
            Mesh mesh = piece.Mesh;
            if (fallback)
            {
                string signature = slot + ":" + string.Join(",", Array.ConvertAll(selected, id => id.ToString()));
                if (!fallbackMeshes.TryGetValue(signature, out mesh))
                {
                    mesh = UnityEngine.Object.Instantiate(piece.Mesh);
                    mesh.name = piece.Mesh.name + "_compatibleRig";
                    mesh.bindposes = Array.ConvertAll(selected, id => rig[id].Bind);
                    fallbackMeshes.Add(signature, mesh);
                }
            }
            return new Binding { Mesh = mesh, Bones = targets };
        }

        private Texture2D Texture(string name, bool linear)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Texture2D tex;
            if (textures.TryGetValue(name, out tex)) return tex;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains("..") || name.Contains("/"))
                throw new InvalidDataException("Invalid texture name.");
            tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
            tex.name = "Destroyer_" + name;
            tex.wrapMode = TextureWrapMode.Repeat; tex.filterMode = FilterMode.Trilinear; tex.anisoLevel = 4;
            try
            {
                if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(Path.Combine(directory, "Textures", name + ".png")), true))
                    throw new InvalidDataException("Could not decode " + name);
                textures.Add(name, tex);
            }
            catch { UnityEngine.Object.Destroy(tex); throw; }
            return tex;
        }

        private void LoadSharedTexBindingsIfPresent()
        {
            string bindPath = Path.Combine(directory, "Materials", "shared-tex-bindings.json");
            if (!File.Exists(bindPath)) return;
            sharedTexBindings = Newtonsoft.Json.JsonConvert.DeserializeObject<SharedTexBindingsManifest>(File.ReadAllText(bindPath));
            if (sharedTexBindings?.materials == null || sharedTexBindings.materials.Count == 0) return;

            bool needChar = false, needEnemy = false, needCommon = false;
            foreach (var matSlots in sharedTexBindings.materials.Values)
            {
                if (matSlots == null) continue;
                foreach (var tok in matSlots.Values)
                {
                    if (string.IsNullOrEmpty(tok)) continue;
                    if (tok.StartsWith("char:", StringComparison.Ordinal)) needChar = true;
                    else if (tok.StartsWith("enemy:", StringComparison.Ordinal)) needEnemy = true;
                    else if (tok.StartsWith("common:", StringComparison.Ordinal)) needCommon = true;
                }
            }

            if (needChar)
            {
                string charParent = Path.GetDirectoryName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                string p = Path.Combine(charParent, "shared-textures.bundle");
                if (File.Exists(p)) sharedCharCatalog = BundleLease.OpenOutfit(p);
            }
            if (needEnemy)
            {
                string p = Path.Combine(commonDirectory, "Enemies", "shared-enemy-textures.bundle");
                if (File.Exists(p)) sharedEnemyCatalog = BundleLease.OpenPinned(p);
            }
            if (needCommon)
            {
                string p = Path.Combine(commonDirectory, "Materials", "shared-common-textures.bundle");
                if (File.Exists(p)) sharedCommonCatalog = BundleLease.OpenPinned(p);
            }
        }

        private void ApplySharedTextures(Material mat, string materialName)
        {
            if (mat == null || sharedTexBindings?.materials == null) return;
            Dictionary<string, string> slots = null;
            if (!sharedTexBindings.materials.TryGetValue(materialName, out slots))
            {
                foreach (var kv in sharedTexBindings.materials)
                {
                    if (string.Equals(kv.Key, materialName, StringComparison.OrdinalIgnoreCase))
                    {
                        slots = kv.Value;
                        break;
                    }
                }
            }
            if (slots == null) return;
            foreach (var kv in slots)
            {
                string tok = kv.Value;
                if (string.IsNullOrEmpty(tok)) continue;
                AssetBundle srcBundle = null;
                string assetPath = null;
                if (tok.StartsWith("char:", StringComparison.Ordinal)) { srcBundle = sharedCharCatalog; assetPath = tok.Substring(5); }
                else if (tok.StartsWith("enemy:", StringComparison.Ordinal)) { srcBundle = sharedEnemyCatalog; assetPath = tok.Substring(6); }
                else if (tok.StartsWith("common:", StringComparison.Ordinal)) { srcBundle = sharedCommonCatalog; assetPath = tok.Substring(7); }
                if (srcBundle == null || string.IsNullOrEmpty(assetPath)) continue;
                var tex = srcBundle.LoadAsset<Texture2D>(assetPath);
                if (tex != null)
                    mat.SetTexture(kv.Key, tex);
            }
        }

        private Material CreateSurface(MaterialInfo info)
        {
            if (UsesNativeMaterials)
            {
                string path = "assets/destroyer/" + info.Name.ToLowerInvariant() + ".mat";
                var asset = (Gfl2Bool.AssetBundleContains(headCatalog, path) ? headCatalog : bodyCatalog).LoadAsset<Material>(path);
                if (asset == null || asset.shader == null || !asset.shader.isSupported || asset.passCount == 0)
                    throw new InvalidDataException("Unsupported native combat material " + info.Name);
                var nativeMat = new Material(asset) { name = info.Name };
                ApplySharedTextures(nativeMat, info.Name);
                return nativeMat;
            }
            if (info.Style==4 || info.Style==6 || info.Style==7)
            {
                var transparent=Shader.Find("Sprites/Default");
                if(transparent==null || !transparent.isSupported)throw new InvalidDataException("Native transparent decal pass unavailable.");
                var decal=new Material(transparent);
                decal.name="Destroyer "+info.Name;
                decal.mainTexture=Texture(info.Style==6?"iris_glint":info.Base,false);
                decal.color=Color.white;decal.renderQueue=info.Style==6?3002:3001;
                return decal;
            }
            if(characterLight==null)
                characterLight=new NativeHeadLighting(Path.Combine(directory,"Materials","destroyer-standard.bundle"));
            bool equipment=info.Style==0;
            int role=equipment?3:info.Name=="hair"?1:info.Name=="eyes"?2:0;
            var m=characterLight.Create(info.Name,Texture(info.Base,false),role);
            if(info.Normal.Length>0)
            {
                m.SetTexture("_BumpMap",Texture(info.Normal,true));
                m.SetFloat("_BumpScale",equipment?.72f:.28f);m.EnableKeyword("_NORMALMAP");
            }
            if(equipment || info.Name=="skin" || info.Name=="hair")
            {
                var channelMap=Texture(info.Gloss,true);
                m.SetTexture("_MetallicGlossMap",channelMap);m.SetFloat("_GlossMapScale",1f);
                m.SetTexture("_OcclusionMap",channelMap);m.SetFloat("_OcclusionStrength",.52f);
                m.EnableKeyword("_METALLICGLOSSMAP");m.SetFloat("_Metallic",1f);
            }
            return m;
        }

        internal Material FindMaterialByName(string name)
        {
            var owner = MaterialOwner ?? this;
            owner.Materials(0);
            if (owner.gf2Materials == null || owner.descriptions == null) return null;
            for (int i = 0; i < owner.descriptions.Length && i < owner.gf2Materials.Length; i++)
                if (string.Equals(owner.descriptions[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    owner.OriginalLibrary?.PrepareNamed501(owner.gf2Materials[i]);
                    return owner.gf2Materials[i];
                }
            return null;
        }

        // Include all potential slots in this mesh, not only the camera's current visible subset.
        // Unknown, dynamic or inconsistent geometry keeps the existing eager policy.
        private bool[] ColorMaterialUsage501(int count)
        {
            if (!UsesNativeMaterials || count <= 0 || parts == null || parts.Length != 4 ||
                (rigPolicy != null && rigPolicy.wearTarkovGear)) return null;
            try
            {
                var mask = new bool[count];
                int marked = 0;
                foreach (var part in parts)
                {
                    if (part == null || part.Mesh == null || part.MaterialIds == null ||
                        part.SlotMaterials != null || part.Mesh.subMeshCount != part.MaterialIds.Length) return null;
                    for (int i = 0; i < part.MaterialIds.Length; ++i)
                    {
                        int id = part.MaterialIds[i];
                        if ((uint)id >= (uint)count) return null;
                        if (mask[id] || part.Mesh.GetIndexCount(i) == 0) continue;
                        mask[id] = true;
                        ++marked;
                    }
                }
                return marked == 0 || marked == count ? null : mask;
            }
            catch (Exception) { return null; }
        }

        private void EnsureMaterialsReady()
        {
            if (MaterialOwner != this)
            {
                MaterialOwner.EnsureMaterialsReady();
                if (!submeshesOptimized)
                {
                    var lib = MaterialOwner.OriginalLibrary;
                    if (lib != null && MaterialOwner.gf2Materials != null)
                        lib.PrepareMesh501(MaterialOwner.gf2Materials, ColorMaterialUsage501(MaterialOwner.gf2Materials.Length));
                    submeshesOptimized = true;
                    OptimizePackSubmeshesAndShadows();
                }
                return;
            }
            if (gf2Materials == null)
            {
                if (UsesNativeMaterials && headCatalog == null)
                {
                    var head = LoadLibrary("head");
                    try
                    {
                        bodyCatalog = LoadLibrary("body");
                        LoadSharedTexBindingsIfPresent();
                    }
                    catch
                    {
                        BundleLease.Close(head);
                        if (bodyCatalog != null) { BundleLease.Close(bodyCatalog); bodyCatalog = null; }
                        if (sharedCharCatalog != null) { BundleLease.Close(sharedCharCatalog); sharedCharCatalog = null; }
                        if (sharedEnemyCatalog != null) { BundleLease.Close(sharedEnemyCatalog); sharedEnemyCatalog = null; }
                        if (sharedCommonCatalog != null) { BundleLease.Close(sharedCommonCatalog); sharedCommonCatalog = null; }
                        throw;
                    }
                    headCatalog = head;
                }
                var set = new Material[descriptions.Length];
                try { for (int i = 0; i < set.Length; i++) set[i] = CreateSurface(descriptions[i]); }
                catch { foreach (var m in set) if (m != null) UnityEngine.Object.Destroy(m); throw; }
                try
                {
                    if (UsesNativeMaterials && Gfl2Bool.AssetBundleContains(headCatalog, "assets/destroyer/portraitcoverage.shader"))
                        PrepareAppearancePasses(set);
                }
                catch
                {
                    foreach (var m in set) if (m != null) UnityEngine.Object.Destroy(m);
                    throw;
                }
                gf2Materials = set;
                bool hasOriginal = File.Exists(Path.Combine(directory, "Materials", "original-d3d11.bundle"));
                bool hasCharNative = !hasOriginal && File.Exists(Path.Combine(directory, "Materials", "character-native.json"));
                bool hasEnemyNative = !hasOriginal && !hasCharNative && File.Exists(Path.Combine(directory, "Materials", "enemy-native.json"));
                if (UsesNativeMaterials && EnableOriginalShaders && (hasOriginal || hasCharNative || hasEnemyNative))
                {
                    try
                    {
                        originalLibrary = Rendering.NativeLibrary.AcquireForMesh501(
                            Path.Combine(commonDirectory, "Materials"), Path.Combine(directory, "Materials"),
                            set, isEnemyPack, ColorMaxEdgeOverride, ColorMaterialUsage501(set.Length));
                    }
                    catch (Exception e) { Rendering.Plugin.Log.LogWarning("This client will use the compatible EFT renderer: " + e); }
                }
                if (UsesNativeMaterials) Rendering.Plugin.Log.LogInfo("Bound " + set.Length + " Destroyer material sets.");
            }
            if (!submeshesOptimized)
            {
                submeshesOptimized = true;
                OptimizePackSubmeshesAndShadows();
            }
        }

        // Mesh.GetTriangles returns an independent snapshot. Keep it for unchanged groups.
        // Only concatenate when more than one submesh contributes, in original encounter order.
        private struct PackedTriangles
        {
            internal PackIndices Values;
            private List<PackIndices> extra;
            internal int Count => Values.Length;

            internal void AddRange(PackIndices next)
            {
                (extra ??= new List<PackIndices>(2)).Add(next);
            }

            internal void Seal()
            {
                if (extra == null) return;
                int total = Count;
                foreach (var item in extra) total = checked(total + item.Length);
                var joined = new PackIndices(total);
                int offset = Count;
                CopyTo(0, joined, 0, offset);
                foreach (var item in extra)
                {
                    item.AsSpan().CopyTo(joined.AsSpan().Slice(offset));
                    offset += item.Length;
                }
                GC.KeepAlive(extra);
                extra = null;
                Values = joined;
            }

            internal void CopyTo(int start, PackIndices dest, int at, int count)
            {
                Values.AsSpan().Slice(start, count).CopyTo(dest.AsSpan().Slice(at));
                GC.KeepAlive(Values);
                GC.KeepAlive(dest);
            }
        }

        private static bool IsMicroShadow(PackVertices vertices, PackIndices indices)
        {
            const float limit = 0.0025f;
            var verts = vertices.AsSpan();
            var tris = indices.AsSpan();
            float sum = 0f;
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length) continue;
                Vector3 a = verts[i0];
                Vector3 ab = verts[i1] - a;
                Vector3 ac = verts[i2] - a;
                sum += Vector3.Cross(ab, ac).magnitude * 0.5f;
                // Subsequent terms are nonnegative or NaN. Neither can restore a true result.
                if (!(sum < limit)) break;
            }
            GC.KeepAlive(vertices);
            GC.KeepAlive(indices);
            return sum > 0f && sum < limit;
        }
        private sealed class MergedSubmeshGroup
        {
            public int MatId;
            public Material SupportMat;
            public Rendering.NativeLibrary.Surface Surface;
            public PackedTriangles Triangles;
            public bool IsMicroNoShadow;
            public bool FoldedIntoConsolidated;
        }

        private static bool IsProtectedBodyPartName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("fringe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("skin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("leg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("foot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("boot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0;
        }


        // P3-1 + P3-2: Zero-vertex-change load-time submesh compaction, micro-accessory NoShadowCaster,
        // and single-draw-call opaque shadow/coverage consolidation.
        // Vertex buffers, vertex indices (0..vertexCount-1), and all facial BlendShapes remain 100% untouched.
        // Male Commander (wearTarkovGear) is exempted to preserve 495-item dynamic gear-fit submesh rules.
        private void OptimizePackSubmeshesAndShadows()
        {
            if (!UsesNativeMaterials) return;
            if (rigPolicy != null && rigPolicy.wearTarkovGear) return;
            var owner = MaterialOwner ?? this;
            var mats = owner.gf2Materials;
            var lib = OriginalLibrary;
            if (mats == null || lib == null) return;

            int origColorSubs = 0, mergedColorSubs = 0, origShadowSubs = 0, finalShadowSubs = 0, microShadowOff = 0;
            bool anySlotOptimized = false;

            for (int slot = 0; slot < parts.Length; slot++)
            {
                var part = parts[slot];
                if (part?.Mesh == null || part.MaterialIds == null || part.MaterialIds.Length == 0) continue;
                var mesh = part.Mesh;
                int oldSubCount = Mathf.Min(mesh.subMeshCount, part.MaterialIds.Length);
                if (oldSubCount <= 0) continue;

                var merged = new List<MergedSubmeshGroup>(oldSubCount);
                var sameMatGroup = new Dictionary<int, int>(oldSubCount);
                var sigGroup = new Dictionary<string, int>(oldSubCount, StringComparer.Ordinal);
                bool topologyChanged = false;

                for (int g = 0; g < oldSubCount; g++)
                {
                    int mid = part.MaterialIds[g];
                    if ((uint)mid >= (uint)mats.Length || mats[mid] == null) { topologyChanged = true; continue; }
                    origColorSubs++;
                    var tris = mesh.GetTriangles(g);
                    if (tris == null || tris.Length < 3)
                    {
                        topologyChanged = true; // Drop empty pruned submesh
                        continue;
                    }
                    var supportMat = mats[mid];
                    lib.Surfaces.TryGetValue(supportMat, out var surf);
                    if (surf == null || !surf.NoShadowCaster) origShadowSubs++;

                    int targetIdx = -1;
                    if (sameMatGroup.TryGetValue(mid, out int existingSame))
                    {
                        targetIdx = existingSame;
                    }
                    else
                    {
                        string sig = lib.GetCanonicalMergeSignature(supportMat);
                        if (!string.IsNullOrEmpty(sig) && sigGroup.TryGetValue(sig, out int existingSig))
                            targetIdx = existingSig;
                    }

                    if (targetIdx >= 0)
                    {
                        merged[targetIdx].Triangles.AddRange(tris);
                        topologyChanged = true;
                    }
                    else
                    {
                        int newIdx = merged.Count;
                        var triList = new PackedTriangles { Values = tris };
                        merged.Add(new MergedSubmeshGroup
                        {
                            MatId = mid,
                            SupportMat = supportMat,
                            Surface = surf,
                            Triangles = triList
                        });
                        sameMatGroup[mid] = newIdx;
                        string sig = lib.GetCanonicalMergeSignature(supportMat);
                        if (!string.IsNullOrEmpty(sig) && !sigGroup.ContainsKey(sig))
                            sigGroup[sig] = newIdx;
                    }
                }

                if (merged.Count == 0) continue;
                mergedColorSubs += merged.Count;
                for (int i = 0; i < merged.Count; ++i) merged[i].Triangles.Seal();

                // P3-2a: Disable shadows on tiny isolated decorative submeshes (< 25 cm^2, e.g. pins/earrings/buttons)
                PackVertices verts = slot <= 2 ? mesh.vertices : null;
                if (verts != null && verts.Length > 0)
                {
                    for (int i = 0; i < merged.Count; i++)
                    {
                        var g = merged[i];
                        if (g.Surface == null || g.Surface.NoShadowCaster || g.Surface.MergeExempt) continue;
                        if (IsProtectedBodyPartName(g.SupportMat.name)) continue;
                        if (IsMicroShadow(verts, g.Triangles.Values))
                        {
                            g.IsMicroNoShadow = true;
                            microShadowOff++;
                        }
                    }
                }

                // P3-1b + P3-2b: Consolidate >=2 opaque non-AlphaTest shadow casters per cull mode into 1 DrawCall
                List<int> backFold = null, offFold = null;
                if (slot <= 2)
                {
                    for (int i = 0; i < merged.Count; i++)
                    {
                        var g = merged[i];
                        var s = g.Surface;
                        if (s == null || s.NoShadowCaster || g.IsMicroNoShadow) continue;
                        if (s.Transparent || s.NeedsSurfaceDepth || s.IsAlphaTest) continue;
                        if (s.CullOff)
                        {
                            if (offFold == null) offFold = new List<int>(8);
                            offFold.Add(i);
                        }
                        else
                        {
                            if (backFold == null) backFold = new List<int>(16);
                            backFold.Add(i);
                        }
                    }
                }

                Material sampleAdapter = merged[0].SupportMat;
                Material consBackMat = backFold != null && backFold.Count >= 2 ? lib.GetConsolidatedShadowSupport(sampleAdapter, false) : null;
                Material consOffMat = offFold != null && offFold.Count >= 2 ? lib.GetConsolidatedShadowSupport(sampleAdapter, true) : null;
                bool consolidateBack = consBackMat != null;
                bool consolidateOff = consOffMat != null;
                int extraSubs = (consolidateBack ? 1 : 0) + (consolidateOff ? 1 : 0);
                if (extraSubs > 0) topologyChanged = true;

                PackIndices backTris = null, offTris = null;
                if (consolidateBack)
                {
                    int totalIdx = 0;
                    for (int k = 0; k < backFold.Count; k++) totalIdx += merged[backFold[k]].Triangles.Count;
                    backTris = new PackIndices(totalIdx);
                    int dst = 0;
                    for (int k = 0; k < backFold.Count; k++)
                    {
                        var g = merged[backFold[k]];
                        g.FoldedIntoConsolidated = true;
                        g.Triangles.CopyTo(0, backTris, dst, g.Triangles.Count);
                        dst += g.Triangles.Count;
                    }
                }
                if (consolidateOff)
                {
                    int totalIdx = 0;
                    for (int k = 0; k < offFold.Count; k++) totalIdx += merged[offFold[k]].Triangles.Count;
                    offTris = new PackIndices(totalIdx);
                    int dst = 0;
                    for (int k = 0; k < offFold.Count; k++)
                    {
                        var g = merged[offFold[k]];
                        g.FoldedIntoConsolidated = true;
                        g.Triangles.CopyTo(0, offTris, dst, g.Triangles.Count);
                        dst += g.Triangles.Count;
                    }
                }

                int totalSubs = merged.Count + extraSubs;
                var newMatIds = new int[totalSubs];
                var newSlotMats = new Material[totalSubs];
                for (int i = 0; i < merged.Count; i++)
                {
                    var g = merged[i];
                    newMatIds[i] = g.MatId;
                    if (g.FoldedIntoConsolidated)
                    {
                        newSlotMats[i] = lib.GetOrCreateNoShadowSupportClone(g.SupportMat, true);
                    }
                    else if (g.IsMicroNoShadow)
                    {
                        newSlotMats[i] = lib.GetOrCreateNoShadowSupportClone(g.SupportMat, false);
                    }
                    else
                    {
                        newSlotMats[i] = g.SupportMat;
                        if (g.Surface == null || !g.Surface.NoShadowCaster) finalShadowSubs++;
                    }
                }

                int appendAt = merged.Count;
                if (consolidateBack)
                {
                    newMatIds[appendAt] = -1;
                    newSlotMats[appendAt] = consBackMat;
                    appendAt++;
                    finalShadowSubs++;
                }
                if (consolidateOff)
                {
                    newMatIds[appendAt] = -1;
                    newSlotMats[appendAt] = consOffMat;
                    appendAt++;
                    finalShadowSubs++;
                }

                if (topologyChanged)
                {
                    mesh.subMeshCount = totalSubs;
                    for (int i = 0; i < merged.Count; i++)
                        mesh.SetTriangles(merged[i].Triangles.Values, i, false);
                    int subAt = merged.Count;
                    if (consolidateBack) mesh.SetTriangles(backTris, subAt++, false);
                    if (consolidateOff) mesh.SetTriangles(offTris, subAt++, false);
                    mesh.RecalculateBounds();
                    anySlotOptimized = true;
                }
                else if (microShadowOff > 0)
                {
                    anySlotOptimized = true;
                }

                part.MaterialIds = newMatIds;
                part.SlotMaterials = newSlotMats;
            }

            if (anySlotOptimized && (origColorSubs != mergedColorSubs || origShadowSubs != finalShadowSubs))
            {
                string label = rigPolicy?.model ?? Path.GetFileName(directory);
                Rendering.Plugin.Log.LogInfo(
                    "[P3-1/2] Optimized " + label +
                    ": colorSubs " + origColorSubs + "->" + mergedColorSubs +
                    ", shadowCasters " + origShadowSubs + "->" + finalShadowSubs +
                    (microShadowOff > 0 ? " (microNoShadow=" + microShadowOff + ")" : ""));
            }
        }

        public Material[] Materials(int slot)
        {
            EnsureMaterialsReady();
            var part = parts[slot];
            if (part.SlotMaterials != null) return part.SlotMaterials;
            var owner = MaterialOwner ?? this;
            return Array.ConvertAll(part.MaterialIds, i => owner.gf2Materials[i]);
        }

        private void PrepareAppearancePasses(Material[] materials)
        {
            var coverageShader=headCatalog.LoadAsset<Shader>("assets/destroyer/portraitcoverage.shader");
            if(coverageShader==null || !coverageShader.isSupported)
                throw new InvalidDataException("The native portrait pass could not be loaded.");
            portraitCoverage=new Material(coverageShader){name="Destroyer opaque portrait coverage"};
            var eyeShader=headCatalog.LoadAsset<Shader>("assets/destroyer/irisfloor.shader");
            var eye=Array.Find(materials,m=>m!=null && (m.name.EndsWith("_eyenew",StringComparison.OrdinalIgnoreCase) || (m.shader!=null && m.shader.name.EndsWith("/Eye",StringComparison.OrdinalIgnoreCase))));
            if(eyeShader!=null && eyeShader.isSupported && eye!=null)
            {
                var floor=new Material(eyeShader) {name="Destroyer visible iris pigment"};
                floor.SetTexture("_MainTex",eye.GetTexture("_MainTex"));
                floor.SetTextureScale("_MainTex",eye.GetTextureScale("_MainTex"));
                floor.SetTextureOffset("_MainTex",eye.GetTextureOffset("_MainTex"));
                floor.SetFloat("_GF2Multiply",1f);
                floor.SetFloat("_SpecularIntensity",1f);
                floor.SetColor("_MainColor",new Color(.43f,.43f,.43f,1f));
                irisFloor=floor;
            }
        }



        internal bool HasExternalNativeReferences()
        {
            return originalLibrary != null && gf2Materials != null && originalLibrary.AnyAdapterReferencedByLayer(gf2Materials);
        }

        public void Dispose()
        {
            if(originalLibrary!=null){originalLibrary.DetachPack(gf2Materials);originalLibrary=null;}
            for (int i = 0; i < bodyGearMeshes.Length; i++)
                if (bodyGearMeshes[i] != null) { UnityEngine.Object.Destroy(bodyGearMeshes[i]); bodyGearMeshes[i] = null; }
            for (int i = 0; i < headGearMeshes.Length; i++)
                if (headGearMeshes[i] != null) { UnityEngine.Object.Destroy(headGearMeshes[i]); headGearMeshes[i] = null; }
            if (dynamicHeadFitter != null) { dynamicHeadFitter.Dispose(); dynamicHeadFitter = null; }
            if (reverseGearMapper != null) { reverseGearMapper.Dispose(); reverseGearMapper = null; }
            foreach (var p in parts)
            {
                if (p != null)
                {
                    if (p.Mesh != null) UnityEngine.Object.Destroy(p.Mesh);
                    if (p.FirstPersonMesh != null) UnityEngine.Object.Destroy(p.FirstPersonMesh);
                }
            }
            if(handShape?.Mesh!=null)UnityEngine.Object.Destroy(handShape.Mesh);
            handShape=null;
            foreach (var m in fallbackMeshes.Values) if (m != null) UnityEngine.Object.Destroy(m);
            if (gf2Materials!=null) foreach (var m in gf2Materials) if (m != null) UnityEngine.Object.Destroy(m);
            foreach (var t in textures.Values) if (t != null) UnityEngine.Object.Destroy(t);
            if(characterLight!=null)characterLight.Dispose();
            if(portraitCoverage!=null) UnityEngine.Object.Destroy(portraitCoverage);
            if(irisFloor!=null) UnityEngine.Object.Destroy(irisFloor);
            if (headCatalog != null) BundleLease.Close(headCatalog);
            if (bodyCatalog != null) BundleLease.Close(bodyCatalog);
            if (sharedCharCatalog != null) BundleLease.Close(sharedCharCatalog);
            if (sharedEnemyCatalog != null) BundleLease.Close(sharedEnemyCatalog);
            if (sharedCommonCatalog != null) BundleLease.Close(sharedCommonCatalog);
            textures.Clear(); fallbackMeshes.Clear();
        }
    }
}
