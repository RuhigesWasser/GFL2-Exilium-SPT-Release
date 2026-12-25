using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    internal sealed partial class CommanderView
    {
        private Mesh insertArt;
        private Material insertMaterial;
        private Matrix4x4 insertPose;
        private bool insertReady;
        private static Color Swatch(uint rgb)
        {
            return new Color(((rgb>>16)&255)/255f,((rgb>>8)&255)/255f,(rgb&255)/255f,1);
        }

        // A relief shares this appearance's existing lighting table. All model
        // resources are owned by its lease. No shared game material is edited.
        private Material Paint(int id,string key,out int style)
        {
            if (!SignatureArtPalette.TryGet(id,out var paint,out var edge,out var accent,out style))
            {paint=0x485065;edge=0xC9CDD6;accent=0x64DDE8;style=0;}
            bool chapel=style==5;
            var shell=Swatch(paint);
            var rim=Swatch(edge);
            var jewel=Swatch(accent);
            var ink=Color.Lerp(new Color(.045f,.052f,.079f),shell,.14f);
            var pearl=Color.Lerp(Color.white,rim,.47f);
            var colors=new[]{ink,shell,rim,jewel,chapel ? Swatch(0x5135D6) : Color.Lerp(jewel,shell,.3f),
                chapel ? Swatch(0x86D5FF) : Color.Lerp(jewel,Color.white,.42f),
                chapel ? Swatch(0xFFD8ED) : rim,Color.Lerp(ink,shell,.36f),pearl,jewel};
            float[] glow=chapel ? new[]{0,.48f,.18f,.26f,1.4f,1.8f,1.35f,.02f,.41f,1.1f} :
                new[]{0,.09f,.13f,.30f,.22f,.60f,.16f,.01f,.13f,.82f};
            var mat=movingLease.Own(new Material(surfaces[0]){name="Refit "+key,hideFlags=HideFlags.HideAndDontSave});
            mat.shader=SignatureVisual.RefitShader("HeldTwoSided");
            mat.renderQueue=2000;
            var albedo=new Texture2D(16,1,TextureFormat.RGBA32,false,true){
                name="Refit "+key+" enamel",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
            var rmo=new Texture2D(16,1,TextureFormat.RGBA32,false,true){
                name="Refit "+key+" finish",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
            movingLease.Textures.Add("paint:"+key,albedo);
            movingLease.Textures.Add("finish:"+key,rmo);
            bool gamma=mat.GetVector("_InsideBaseColor").w>.5f;
            for(int i=0;i<colors.Length;i++)
            {
                albedo.SetPixel(i,0,gamma ? colors[i] : colors[i].linear);
                bool metal=i==2||i==3||i==8;
                rmo.SetPixel(i,0,new Color(metal ? .26f:.45f,metal ? .62f:.23f,1,glow[i]/2));
            }
            albedo.Apply(false,true);rmo.Apply(false,true);
            mat.SetTexture("_BaseMap",albedo);
            mat.SetTexture("_RMOTex",rmo);
            mat.SetTexture("_SourceIrradiance",sceneLightData);
            mat.SetVector("_BaseMap_ST",new Vector4(1,1,0,0));
            mat.SetVector("_RMOTex_ST",new Vector4(1,1,0,0));
            mat.SetVector("_BaseColor",Vector4.one);
            mat.SetVector("_FinalTint",Vector4.one);
            mat.SetVector("_StockingFalloffColor",new Vector4(0,1,0,3));
            mat.SetVector("_AoeSelectColor",Vector4.zero);
            mat.SetFloat("_UseRampMap",0);
            mat.SetFloat("_EmissiveIntensity",2);
            surfaces.Add(mat);
            return mat;
        }

        private Mesh OwnRelief(string key,Mesh mesh)
        {
            movingLease.Meshes.Add("refit:"+key,mesh);
            return mesh;
        }

        private void PrepareViewArt()
        {
            if (!movingLease || surfaces.Count==0 || !SignatureVisual.RefitShader("HeldTwoSided")) return;
            if (!movingLease.MovingSection)
            {
                insertMaterial=Paint(look.skin,"inlay",out var type);
                insertArt=OwnRelief("insert",new SignatureRelief(type).Insert());
            }
        }

        private void FitInsertArt()
        {
            insertReady=false;
            if (!separatePart || !insertArt || !displayReference || !displayDriver ||
                !displayReference.gameObject.activeInHierarchy || !displayReference.transform.IsChildOf(displayDriver))return;
            var b=displayReference.localBounds;
            if (!(b.size.sqrMagnitude>.00001f && b.size.sqrMagnitude<1f))return;
            insertPose=displayReference.localToWorldMatrix*Matrix4x4.TRS(b.center,Quaternion.identity,b.size);
            insertReady=true;
        }

        private void RecordViewArt(CommandBuffer cb,int phase)
        {
            if (phase!=1 && phase!=-1)return;
            int pass=phase<0 ? 1:0;
            if (insertReady && insertMaterial && insertMaterial.passCount>pass)
                cb.DrawMesh(insertArt,insertPose,insertMaterial,0,pass);
        }
    }
}
