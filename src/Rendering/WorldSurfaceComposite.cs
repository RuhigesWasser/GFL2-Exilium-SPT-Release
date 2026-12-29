using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Tarkov.CharacterRendering
{
    // Input colour is straight, scene-linear RGB. Coverage is the visible surface alpha
    // after the host depth test. Transparent world geometry and all camera effects follow.
    public sealed class WorldSurfaceComposite : IDisposable
    {
        public const CameraEvent IntegrationEvent=CameraEvent.AfterForwardOpaque;
        private readonly Material original;
        private Material material,contour;
        private readonly MaterialPropertyBlock properties=new MaterialPropertyBlock();
        private static int _hasScissorIcall=-1;
        private static bool HasCbScissorRect
        {
            get
            {
                if(_hasScissorIcall<0)
                {
                    _hasScissorIcall=
                        Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.Rendering.CommandBuffer::EnableScissorRect_Injected")!=IntPtr.Zero &&
                        Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.Rendering.CommandBuffer::DisableScissorRect_Injected")!=IntPtr.Zero
                        ? 1 : 0;
                }
                return _hasScissorIcall!=0;
            }
        }
        public WorldSurfaceComposite(SharedRenderShaders shaders){material=original=new Material(shaders.WorldComposite);}

        // A verified client can opt into a material-aware variant of this same
        // final draw. Never retain a tag texture for a different camera or frame.
        public void BindContour(Shader shader,RenderTexture visible)
        {
            if (!shader || !visible)
            {
                if (material!=original) properties.Clear();
                material=original;
                return;
            }
            if (!contour || contour.shader!=shader)
            {
                if (contour) Object.Destroy(contour);
                contour=new Material(shader);
            }
            material=contour;
            properties.SetTexture("_DstSubjectColour",visible);
            properties.SetTexture("_DstSubjectDepth",visible,RenderTextureSubElement.Depth);
        }
        public void Record(CommandBuffer buffer,Camera camera,RenderTexture color,RenderTexture coverage){Record(buffer,camera,color,coverage,Vector2.zero,false,default);}
        public void Record(CommandBuffer buffer,Camera camera,RenderTexture color,RenderTexture coverage,Vector2 highlightRange){Record(buffer,camera,color,coverage,highlightRange,false,default);}
        public void Record(CommandBuffer buffer,Camera camera,RenderTexture color,RenderTexture coverage,Vector2 highlightRange,bool useScissor,Rect scissorRect)
        {
            if(color.width!=coverage.width || color.height!=coverage.height)throw new ArgumentException("Colour and coverage must share a viewport.");
            if(useScissor && !HasCbScissorRect) useScissor=false;
            properties.SetTexture("_MainTex",color);properties.SetTexture("_Specularmap",coverage);
            properties.SetVector("_FinalTint",new Vector4(QualitySettings.activeColorSpace==ColorSpace.Gamma?1:0,highlightRange.x,highlightRange.y,0));
            buffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);buffer.SetViewport(camera.pixelRect);
            if(useScissor)buffer.EnableScissorRect(scissorRect);
            buffer.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3,1,properties);
            if(useScissor)buffer.DisableScissorRect();
        }
        public void Record(CommandBuffer buffer,Camera camera,RenderTexture color,RenderTexture coverage,Vector2 highlightRange,IReadOnlyList<Rect> disjointScissorRects)
        {
            if(!HasCbScissorRect || disjointScissorRects==null || disjointScissorRects.Count==0)
            {
                Record(buffer,camera,color,coverage,highlightRange,false,default);
                return;
            }
            if(color.width!=coverage.width || color.height!=coverage.height)throw new ArgumentException("Colour and coverage must share a viewport.");
            properties.SetTexture("_MainTex",color);properties.SetTexture("_Specularmap",coverage);
            properties.SetVector("_FinalTint",new Vector4(QualitySettings.activeColorSpace==ColorSpace.Gamma?1:0,highlightRange.x,highlightRange.y,0));
            buffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);buffer.SetViewport(camera.pixelRect);
            for(int i=0;i<disjointScissorRects.Count;i++)
            {
                buffer.EnableScissorRect(disjointScissorRects[i]);
                buffer.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3,1,properties);
                buffer.DisableScissorRect();
            }
        }
        public void Dispose(){if(contour)Object.Destroy(contour);Object.Destroy(original);}
    }
}
