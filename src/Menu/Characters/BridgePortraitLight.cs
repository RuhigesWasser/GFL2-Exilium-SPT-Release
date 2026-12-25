using System;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        public bool PortraitLightEnabled {get;set;}=true;
        private static BridgeSceneStage _portraitOwner;
        private static object _litSubject;
        private static FieldInfo _subjectAnchor,_sunDir,_shadowDir,_sunColor,_keyColor,_coefficients,_decode;
        private static FieldInfo _lampPos,_lampColor,_lampCone,_lampAxis,_chosen;
        private static Func<SphericalHarmonicsL2,Quaternion,SphericalHarmonicsL2> _rotateLight;
        private static bool _studioFailed;
        private int _portraitFrames,_lampFrames;

        // The wardrobe owns the portrait pipeline. Adjust only its per-subject
        // buffers for our current stage camera and exactly the displayed rig.
        internal static void InstallPortrait(Harmony harmony)
        {
            if(!IL2CPPChainloader.Instance.Plugins.TryGetValue("local.gfl2.destroyerappearance",out var info) || info.Instance==null)return;
            var assembly=info.Instance.GetType().Assembly;
            const string prefix="Gfl2.Destroyer.Rendering.";
            Type Env(string n)=>assembly.GetType(prefix+n,true);
            var subject=Env("SubjectEnvironment");
            var layer=Env("NativeLayer");
            FieldInfo Member(Type type,string name)=>type.GetField(name,AllFlags)??throw new MissingFieldException(type.Name,name);
            _subjectAnchor=Member(subject,"Anchor");
            _sunDir=Member(subject,"Direction");_shadowDir=Member(subject,"CastVector");
            _sunColor=Member(subject,"MainColor");_keyColor=Member(subject,"PaintedSun");
            _coefficients=Member(subject,"SH");_decode=Member(subject,"ReflectionDecode");
            _lampPos=Member(layer,"lightsPos");_lampColor=Member(layer,"lightsCol");
            _lampCone=Member(layer,"lightsAtt");_lampAxis=Member(layer,"lightsDir");_chosen=Member(layer,"chosen");
            var rotate=Env("RaidLightMemory").GetMethod("Rotate",AllFlags,null,new[]{typeof(SphericalHarmonicsL2),typeof(Quaternion)},null);
            _rotateLight=(Func<SphericalHarmonicsL2,Quaternion,SphericalHarmonicsL2>)Delegate.CreateDelegate(
                typeof(Func<SphericalHarmonicsL2,Quaternion,SphericalHarmonicsL2>),rotate);
            var update=subject.GetMethod("UpdateStudio",AllFlags,null,new[]{typeof(Camera),typeof(double)},null);
            var local=layer.GetMethod("Nearby",AllFlags);
            var before=layer.GetMethod("Before",AllFlags,null,new[]{typeof(Camera)},null);
            if(update==null || before==null || local==null || local.ReturnType!=typeof(int) || local.GetParameters().Length!=5)
                throw new MissingMethodException("Wardrobe portrait hooks unavailable");
            var clear=new HarmonyMethod(typeof(BridgeSceneStage),nameof(ClearPortraitSubject));
            harmony.Patch(before,prefix:clear,postfix:clear);
            harmony.Patch(update,postfix:new HarmonyMethod(typeof(BridgeSceneStage),nameof(ApplyPortraitKey)));
            harmony.Patch(local,postfix:new HarmonyMethod(typeof(BridgeSceneStage),nameof(ApplyPortraitLamp)));
        }

        // Frame 120178, face draw 2524, cb1[17..23]. The same light setup
        // appears on Florence (31703) and at a second azimuth (120466).
        private static readonly Vector3[] FrontSH={
            new Vector3(.017288f,.029989f,.032593f),
            new Vector3(.211686f,.285228f,.294789f),
            new Vector3(.079003f,.114473f,.108265f),
            new Vector3(.309062f,.408578f,.417123f),
            new Vector3(.006617f,.009087f,.008657f),
            new Vector3(.017891f,.027284f,.026172f),
            new Vector3(-.001498f,-.001564f,-.001645f),
            new Vector3(.009912f,.014093f,.014738f),
            new Vector3(-.018041f,-.024778f,-.025585f)
        };
        private static readonly SphericalHarmonicsL2 SoftRoom=ReadSH();
        private static SphericalHarmonicsL2 ReadSH(){
            var sh=new SphericalHarmonicsL2();
            for(int c=0;c<3;c++){
                sh[c,3]=FrontSH[0][c];sh[c,1]=FrontSH[1][c];sh[c,2]=FrontSH[2][c];
                sh[c,4]=FrontSH[4][c];sh[c,5]=FrontSH[5][c];sh[c,6]=FrontSH[6][c]/3f;
                sh[c,7]=FrontSH[7][c];sh[c,8]=FrontSH[8][c];sh[c,0]=FrontSH[3][c]+sh[c,6];
            }
            return sh;
        }

        // NativeLayer prepares its command buffer at onPreCull, outside the
        // lifetime of Camera.current. Limit the light to that Before() call.
        private static void ClearPortraitSubject(){
            _litSubject=null;
            if(_portraitOwner)
                foreach(var actor in _portraitOwner._escortActors)if(actor?.Post!=null)actor.Post.LightSubject=null;
        }

        private static void ApplyPortraitKey(object __instance,Camera __0)
        {
            var stage=_portraitOwner;
            if(_studioFailed || !stage || !stage.PortraitLightEnabled || stage.StageCamera!=__0)return;
            var actor=stage._adjutantActor;
            try{
                if(actor==null || !actor.Root || !actor.Root.activeInHierarchy ||
                   !ReferenceEquals(_subjectAnchor.GetValue(__instance),actor.RigInstance)){
                    stage.FitMapKey(__instance);
                    return;
                }
                var subject=actor.Sight?.Head??actor.Root.transform;
                Vector3 sight=Vector3.ProjectOnPlane(subject.position-__0.transform.position,Vector3.up);
                if(sight.sqrMagnitude<.04f)return;
                var basis=Quaternion.LookRotation(sight,Vector3.up);
                Vector3 light=basis*new Vector3(.5449f,.3746066f,-.75014f).normalized;
                _sunDir.SetValue(__instance,light);_shadowDir.SetValue(__instance,light);
                var key=new Color(.90f,.90f,.90f,.90f);
                _sunColor.SetValue(__instance,key);_keyColor.SetValue(__instance,key);
                _coefficients.SetValue(__instance,_rotateLight(SoftRoom,basis));
                _decode.SetValue(__instance,new Vector4(.6038274f,1,0,0));
                _litSubject=__instance;
                if(++stage._portraitFrames==1)Plugin.Log?.LogInfo("[Bridge] Refit portrait key and SH on active adjutant.");
            }catch(Exception ex){StopPortrait(ex);}
        }
        private static void ApplyPortraitLamp(object __instance,object __1,bool __3,bool __4,ref int __result)
        {
            var stage=_portraitOwner;
            if(_studioFailed || !stage || !__3 || __4 || __result!=0 || !stage.PortraitLightEnabled ||
                __1==null || !stage.StageCamera)return;
            try{
                if(!ReferenceEquals(__1,_litSubject)){
                    if(stage.FitMapLamp(__instance,__1))__result=1;
                    return;
                }
                var actor=stage._adjutantActor;
                if(actor==null || !actor.Root || !actor.Root.activeInHierarchy ||
                   !ReferenceEquals(_subjectAnchor.GetValue(__1),actor.RigInstance))return;
                var root=actor.Root.transform;
                var p=root.position+Vector3.up*5.37024f+root.right*.01990f-root.forward*.01469f;
                ((Vector4[])_lampPos.GetValue(__instance))[0]=new Vector4(p.x,p.y,p.z,1);
                ((Vector4[])_lampColor.GetValue(__instance))[0]=new Vector4(5.83478f,8,7.88508f,8);
                ((Vector4[])_lampCone.GetValue(__instance))[0]=new Vector4(.01f,2.77778f,19.77245f,-18.58002f);
                var axes=(Vector4[])_lampAxis.GetValue(__instance);
                axes[0]=new Vector4(0,1,0,0);axes[4]=axes[8]=Vector4.zero;
                ((Light[])_chosen.GetValue(__instance))[0]=null;
                if(++stage._lampFrames==1)Plugin.Log?.LogInfo("[Bridge] Refit upper lamp on active adjutant.");
                __result=1;
            }catch(Exception ex){StopPortrait(ex);}
        }
        private static void StopPortrait(Exception e)
        {
            _litSubject=null;
            _studioFailed=true;
            Plugin.Log?.LogWarning("[Bridge] Restoring standard studio: "+e.Message);
        }
    }
}
