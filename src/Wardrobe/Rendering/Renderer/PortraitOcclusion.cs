using System.Collections.Generic;
using UnityEngine;
using AO = UnityStandardAssets.CinematicEffects.AmbientOcclusion;

namespace Gfl2.Destroyer.Rendering
{
    // Inventory AO works in screen space. Its PMC radius covers much of an iris
    // when this character is zoomed in. Keep the adjustment local to that portrait.
    internal static class PortraitOcclusion
    {
        private sealed class View
        {
            internal AO Effect;
            internal AO.Settings Original;
            internal readonly AO.Settings Local = new AO.Settings();
        }

        private static readonly Dictionary<Camera,View> views = new Dictionary<Camera,View>();

        internal static void Update(Camera cam, float eyeWidth)
        {
            View v;
            views.TryGetValue(cam,out v);
            if(eyeWidth<=0f)
            {
                if(v!=null){Restore(v);views.Remove(cam);}
                return;
            }
            var effect=v!=null && v.Effect!=null ? v.Effect : cam.GetComponent<AO>();
            if(effect==null || !effect.enabled || effect.settings==null)
            {
                if(v!=null){Restore(v);views.Remove(cam);}
                return;
            }
            if(v==null)
            {
                v=new View{Effect=effect, Original=effect.settings};
                views.Add(cam,v);
            }
            if(effect.settings!=v.Local)v.Original=effect.settings;
            // Clone the inspector settings instead of editing a settings object
            // shared with another camera or the player's graphics preferences.
            var src=v.Original;var dst=v.Local;
            float close=Mathf.InverseLerp(.045f,.19f,eyeWidth);
            dst.intensity=src.intensity*Mathf.Lerp(.80f,.40f,close);
            dst.radius=src.radius*Mathf.Lerp(.85f,.54f,close);
            dst.cutOffDistance=src.cutOffDistance;dst.sampleCount=src.sampleCount;
            dst.sampleCountValue=src.sampleCountValue;dst.downsampling=src.downsampling;
            dst.ambientOnly=src.ambientOnly;dst.occlusionSource=src.occlusionSource;dst.debug=src.debug;
            effect.settings=dst;
        }

        private static void Restore(View v)
        {
            if(v.Effect!=null && v.Effect.settings==v.Local)v.Effect.settings=v.Original;
        }

        internal static void Reset()
        {
            foreach(var v in views.Values)Restore(v);
            views.Clear();
        }
        internal static void Release(Camera camera){
            if(ReferenceEquals(camera,null))return;
            if(camera==null){PruneDead();return;}
            if(views.TryGetValue(camera,out var view)){Restore(view);views.Remove(camera);}
        }
        internal static void PruneDead(){
            EftSceneBridge.PruneDeadKeys(views,Restore);
        }
    }
}

