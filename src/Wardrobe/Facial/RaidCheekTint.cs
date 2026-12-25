using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer
{
    // Local hue at matched skin luminance, measured below each original lid. The geometry
    // is the actor's original face surface in UV space, not a decal on the head.
    // A target exists only for the duration of the cue. No GPU readback.
    internal sealed class RaidCheekTint
    {
        struct Binding
        {
            public Material Mat;
            public int Slot;
        }
        static readonly Dictionary<int,RaidCheekTint> active=new Dictionary<int,RaidCheekTint>();
        static readonly int Albedo=Shader.PropertyToID("_BaseMap");
        static readonly int MainTex=Shader.PropertyToID("_MainTex");
        static readonly int Gain=Shader.PropertyToID("_Color");
        readonly List<Binding> copies=new List<Binding>(3);
        SkinnedMeshRenderer subject;
        Mesh geometry,chart;
        Material grade;
        RenderTexture composite;
        Texture original;
        int id,requestAt=-10,desired,drawn=-1;
        bool failed;
        internal int LastDrawFrame { get; private set; }=-1;
        internal int Width => composite==null?0:composite.width;
        internal int SurfaceIndex { get; private set; }

        static Mesh Chart(string packed)
        {
            using(var source=new MemoryStream(Convert.FromBase64String(packed),false))
            using(var stream=new DeflateStream(source,CompressionMode.Decompress))
            using(var reader=new BinaryReader(stream))
            {
                int n=reader.ReadUInt16(),m=reader.ReadUInt16();
                if(n<3 || n>2048 || m<3 || m>12288 || m%3!=0)throw new InvalidDataException("Skin triangles");
                var vertex=new Vector3[n];
                var delta=new Color32[n];
                var index=new int[m];
                for(int i=0;i<n;++i)
                {
                    vertex[i]=new Vector3(reader.ReadUInt16()/65535f,reader.ReadUInt16()/65535f,0);
                    delta[i]=new Color32(reader.ReadByte(),reader.ReadByte(),reader.ReadByte(),reader.ReadByte());
                }
                for(int i=0;i<m;++i)
                    if((index[i]=reader.ReadUInt16())>=n)throw new InvalidDataException("Skin index");
                if(stream.ReadByte()!=-1)throw new InvalidDataException("Skin length");
                var mesh=new Mesh { name="GF2 skin sampling",hideFlags=HideFlags.HideAndDontSave };
                mesh.vertices=vertex;
                mesh.colors32=delta;
                mesh.triangles=index;
                mesh.UploadMeshData(true);
                return mesh;
            }
        }

        internal void Request(SkinnedMeshRenderer face,string model,float strength)
        {
            int next=Mathf.RoundToInt(Mathf.Clamp01(strength)*160f);
            if(next==0 || face==null || face.sharedMesh==null || !face.enabled)
            { if(id!=0)Reset();return; }
            if(subject!=face || geometry!=face.sharedMesh)
            {
                Reset();
                var g=face.sharedMesh;
                var data=RaidSkinResponse.Lookup(model,g.vertexCount,g.blendShapeCount,out int slot);
                if(data==null || slot==0)return;
                subject=face;geometry=g;id=face.GetInstanceID();
                try
                {
                    chart=Chart(data);
                    SurfaceIndex=slot;
                    active[id]=this;
                }
                catch(Exception ex){Disable(ex);}
            }
            desired=next;requestAt=Time.frameCount;
        }

        // Called only for the render system's per-camera copies. Never edit a
        // shared skin material. Each source is restored when the cue is gone.
        internal static void BindCamera(int instanceId,SkinnedMeshRenderer face,Material mat,Material source)
        {
            if(active.Count==0 || !active.TryGetValue(instanceId,out var owner) || owner.failed)return;
            if(owner.subject!=face || face==null || face.sharedMesh!=owner.geometry ||
                Time.frameCount-owner.requestAt>2)
            { owner.Reset();return; }
            if(mat==null || source==null || mat==source ||
                !RaidSkinResponse.MatchesFace(owner.SurfaceIndex,source.name))return;
            try { owner.Attach(mat); }
            catch(Exception ex){owner.Disable(ex);}
        }

        void Allocate(Texture src)
        {
            if(src.dimension!=TextureDimension.Tex2D || src.width<128 || src.height<128 ||
                src.width>2048 || src.height>2048)throw new InvalidDataException("Face albedo dimensions");
            var shader=Shader.Find("Hidden/Internal-Colored");
            if(shader==null || !shader.isSupported)throw new InvalidOperationException("Skin grade material");
            grade=new Material(shader){hideFlags=HideFlags.HideAndDontSave,name="GF2 skin response"};
            // dst * (1 + rgb - a). Positive and negative responses share a
            // linear-light balance. Alpha passes unchanged, black stays black.
            grade.SetInt("_SrcBlend",(int)BlendMode.DstColor);
            grade.SetInt("_DstBlend",(int)BlendMode.OneMinusSrcAlpha);
            grade.SetInt("_Cull",(int)CullMode.Off);
            grade.SetInt("_ZTest",(int)CompareFunction.Always);
            grade.SetInt("_ZWrite",0);
            original=src;
            SetupTarget(src);
        }
        CommandBuffer commands;
        void SetupTarget(Texture src)
        {
            // NativeLibrary stores decoded linear-light faces in a private RT
            // even on the gamma player. Keep its precision and authored mip limit.
            if(src is RenderTexture view)
            {
                var d=view.descriptor;
                d.depthBufferBits=0;
                d.autoGenerateMips=false;
                d.msaaSamples=1;
                composite=new RenderTexture(d);
            }
            else
            {
                var space=GraphicsFormatUtility.IsSRGBFormat(src.graphicsFormat)
                    ?RenderTextureReadWrite.sRGB:RenderTextureReadWrite.Linear;
                composite=new RenderTexture(src.width,src.height,0,RenderTextureFormat.ARGB32,space)
                    { useMipMap=src.mipmapCount>1,autoGenerateMips=false };
            }
            composite.hideFlags=HideFlags.HideAndDontSave;
            composite.name="GF2 skin colour";
            composite.filterMode=src.filterMode;
            composite.wrapModeU=src.wrapModeU;
            composite.wrapModeV=src.wrapModeV;
            composite.anisoLevel=src.anisoLevel;
            composite.mipMapBias=src.mipMapBias;
            if(!composite.Create())throw new InvalidOperationException("Skin target");
            commands=new CommandBuffer {name="GF2 face chroma"};
        }
        void Record()
        {
            commands.Clear();
            var src=original;
            if(src is RenderTexture)
                commands.CopyTexture(src,0,0,composite,0,0);
            else
                commands.Blit(src,composite);
            commands.SetRenderTarget(composite,0);
            commands.SetViewport(new Rect(0,0,src.width,src.height));
            commands.SetViewProjectionMatrices(Matrix4x4.identity,Projection());
            commands.DrawMesh(chart,Matrix4x4.identity,grade,0,0);
            if(composite.useMipMap)commands.GenerateMips(composite);
            var cam=Camera.current;
            if(cam!=null)commands.SetViewProjectionMatrices(cam.worldToCameraMatrix,cam.projectionMatrix);
        }
        static Matrix4x4 Projection() => Matrix4x4.Ortho(0,1,0,1,-2,2);
        void UpdateAlbedo()
        {
            if(!composite.IsCreated()&&!composite.Create())
                throw new InvalidOperationException("Skin recreation");
            var old=RenderTexture.active;
            try
            {
                float f=desired/160f;
                grade.SetVector(Gain,new Vector4(f,f,f,f));
                Record();
                Graphics.ExecuteCommandBuffer(commands);
                drawn=desired;
            }
            finally {RenderTexture.active=old;}
        }

        void Attach(Material material)
        {
            int slot=material.HasProperty(Albedo)?Albedo:MainTex;
            if(!material.HasProperty(slot))return;
            var src=material.GetTexture(slot);
            if(src==null)return;
            if(composite==null)Allocate(src);
            if(src!=original && src!=composite)return;
            if(drawn!=desired || !composite.IsCreated())UpdateAlbedo();
            if(src!=composite)
            {
                bool known=false;
                for(int i=copies.Count-1;i>=0;--i)
                {
                    var c=copies[i];
                    if(c.Mat==null)copies.RemoveAt(i);
                    else if(c.Mat==material && c.Slot==slot)known=true;
                }
                if(!known)copies.Add(new Binding {Mat=material,Slot=slot});
                material.SetTexture(slot,composite);
            }
            LastDrawFrame=Time.frameCount;
        }

        void Disable(Exception ex)
        {
            Release();
            failed=true;
            Debug.LogWarning("GF2 skin response skipped: "+ex.Message);
        }
        void Release()
        {
            if(id!=0 && active.TryGetValue(id,out var x) && ReferenceEquals(x,this))active.Remove(id);
            for(int i=0;i<copies.Count;i++)
            {
                var target=copies[i];
                if(target.Mat!=null && original!=null && target.Mat.GetTexture(target.Slot)==composite)
                    target.Mat.SetTexture(target.Slot,original);
            }
            copies.Clear();
            if(commands!=null){commands.Release();commands=null;}
            if(composite!=null) { composite.Release();Object.Destroy(composite); }
            if(grade!=null)Object.Destroy(grade);
            if(chart!=null)Object.Destroy(chart);
            original=null;chart=null;grade=null;composite=null;
            SurfaceIndex=0;drawn=LastDrawFrame=-1;
        }
        internal void Reset()
        {
            Release();
            id=desired=0;requestAt=-10;
            subject=null;geometry=null;failed=false;
        }
    }
}
