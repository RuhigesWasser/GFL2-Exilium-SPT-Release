using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // The table remains the only scene entry point. Use the resting lens
        // so camera breathing cannot move a hovered menu control.
        internal float ReceiverHeight=>2f*Mathf.Tan(.5f*(_bridgeCamFov>1?_bridgeCamFov:28)*Mathf.Deg2Rad);
        internal float TableAimX(){
            if(!StageCamera || !StageRoot || _bridgeCamFov<1)return .395f;
            Vector3 q=Quaternion.Inverse(_bridgeCamLocalRot)*(RegionPoint(Vector2.one*.5f)-_bridgeCamLocalPos);
            float breadth=q.z*2f*StageCamera.aspect*Mathf.Tan(.5f*_bridgeCamFov*Mathf.Deg2Rad);
            return breadth>.01f?Mathf.Clamp(.5f+q.x/breadth,.20f,.80f):.395f;
        }
    }

    internal sealed partial class SchemeADeckHud
    {
        private readonly HoverSlideState[] _projectedPlates = new HoverSlideState[4];
        private readonly BridgeReceiver[] _receivers = new BridgeReceiver[7];
        private RectTransform _glass;
        private Canvas _projectionCanvas;
        private bool _projecting;
        private RectTransform _receiverFrame;
        private readonly BridgeSteering _steering=new BridgeSteering();
        private bool _menuProjection = true;
        private float _glassTime;

        public bool MenuProjectionEnabled
        {
            get => _menuProjection;
            set { _menuProjection=value; SyncMenuLight(0); }
        }
        private void BuildProjectionSurface(Transform parent)
        {
            // A plain transform measures the light cone. No cursor overlay or foreground mesh.
            _glass=ChartRoot("Bridge.Registration",parent);
            StretchFull(_glass);
            _projectionCanvas=_glass.GetComponentInParent<Canvas>();
            for(int i=0;i<_receivers.Length;i++)_receivers[i]=new BridgeReceiver();
        }
        private void OnDisable()
        {
            HidePort();
            RestoreLease();
            BridgeInput.Release(this);
            ResetTableChoice();
            HideMenuLight();
            // A page change suspends the stage as well. No release frames can
            // advance there. Do not resume an old hover on re-opening the HUD.
            // Pure view and ordinary mouse exits keep their animated release.
            if(_stage)_stage.ResetSelection();
            if(_holoGroup){
                _holoGroup.alpha=0f;_holoGroup.interactable=false;_holoGroup.blocksRaycasts=false;
            }
            if(_l1Group){
                _l1Group.alpha=1f;_l1Group.interactable=true;_l1Group.blocksRaycasts=true;
            }
            if(_modDockModal!=null)_modDockModal.SetActive(false);
            CloseMusicModal();
            if(DutyOpen)CloseDuty(false);
            if(_pureViewHint!=null && _pureViewActive)SetPureView(false);
            foreach(var h in _hoverItems)
            {
                if(!h.Hovered)continue;
                h.Hovered=false;
                if(h.Target!=null)h.Target.anchoredPosition=h.BasePos;
                if(h.BgImage!=null && h.IdleSprite!=null)h.BgImage.sprite=h.IdleSprite;
            }
        }
        private void HideMenuLight()
        {
            if(_stage!=null)_stage.StopMenuBeam();
            ClearSelection();
            if(_projecting){
                foreach(var plate in _emission)if(plate.Sensor)plate.Sensor.ClearFilm();
                _steering.Clear();_projecting=false;
            }
        }
        private bool FollowEmitter(Rect bounds,float dt)
        {
            var camera=_stage.StageCamera;
            if(!camera||_emission.Count!=7)return false;
            Shader film=_stage.EmissionShader;
            bool native=film&&film.isSupported;
            float rel=bounds.width*9/(bounds.height*16);
            float fit=Mathf.Clamp(rel,.76f,1f+Mathf.Clamp((rel-1)*.16f,0,.07f));
            float size=Plugin.CfgProjectionScale?.Value??1.19f;
            float scale=size*fit;
            var optics=_stage.ReceiverScale;
            float unit=bounds.height/1080f;
            float reserve=Mathf.Lerp(25,38,Mathf.InverseLerp(.80f,1f,rel));
            float table=_stage.TableAimX()*bounds.width;
            float safeWidth=table/unit-reserve-36-28;
            float perScale=(_projectedPlates[2].Target.anchorMax.x-_receiverFrame.pivot.x)*1920*optics.x*.93f;
            // The recession of the top-left tip costs horizontal space on 4:3.
            // Keep a margin for that tip and at least 28 units of steering.
            scale=Mathf.Min(scale,Mathf.Max(.50f,safeWidth/perScale));
            float sx=optics.x*.93f*scale/Mathf.Max(.1f,rel),sy=optics.y*scale;
            // Reserve the complete lateral travel once, in reference units.
            // The map, the HUD and the steering signals never resize a plate.
            float margin=_receiverFrame.pivot.x*bounds.width;
            float span=(_projectedPlates[2].Target.anchorMax.x-_receiverFrame.pivot.x)*bounds.width;
            float limit=table-reserve*unit-margin-span*sx;
            float minimum=36*unit-margin;
            float run=Mathf.Clamp(limit-minimum,0,unit*48);
            float rest=unit*(111+(Plugin.CfgProjectionX?.Value??-10))
                +.101f*bounds.width*(optics.x*scale-sx/.93f);
            rest=Mathf.Min(Mathf.Max(minimum+run,rest),limit);
            float height=unit*((Plugin.CfgProjectionY?.Value??16)-15-_stage.ReceiverDrop)
                +bounds.height*.178f*(sy-optics.y*size);
            _receiverFrame.localScale=new Vector3(sx,sy,1);
            _receiverFrame.anchoredPosition=new Vector2(rest-run*.5f,height);
            _receiverFrame.localRotation=Quaternion.identity;
            if(!native){
                for(int i=0;i<7;i++)_emission[i].Sensor.Sheet.Ready=false;
                return false;
            }
            ReadSelection(dt);
            float phase=_stage.SelectionPhase;
            // Preserve the idle history while facing the player. Let the
            // last module finish the exit before taking a new bearing.
            if(phase<=0 && _selectionStarted){
                _selectionStarted=false;
                foreach(var panel in _emission)
                    if(panel.Sensor.Sheet.Coasting){_selectionStarted=true;break;}
            }
            _steering.Push(_stage.ProjectionDrive,dt);
            // The bitmap masters supply local coordinates only. All physical
            // sizes are measured once at the reference lens and remain constant.
            const float z=1.138f;
            float metres=z*_stage.ReceiverHeight/1080f;
            var texel=new Vector2(sx*rel,sy)*(.75f*metres);
            var rect=_receiverFrame.rect;
            var reference=Rect.NormalizedToPoint(rect,new Vector2(381.5f/2560,1-526.5f/1440));
            Vector2 origin=Rect.PointToNormalized(bounds,_glass.InverseTransformPoint(_receiverFrame.TransformPoint(reference)));
            Vector3 opticalCentre=new Vector3((origin.x-.5f)*1080f*camera.aspect*metres,(origin.y-.5f)*1080f*metres,z);
            Vector3 Socket(int row){
                var tr=_emission[row].Sensor.Rect;
                Vector2 anchor=(tr.anchorMin+tr.anchorMax)*.5f;
                return new Vector3((anchor.x*2560-381.5f)*texel.x,(anchor.y*1440-913.5f)*texel.y,
                    row<4?(1.5f-row)*.0022f:-.014f);
            }
            bool starting=phase>0&&!_selectionStarted;
            if(starting){
                _selectionOffset=_anchorRow<0?Vector2.zero:
                    CaptureSelection(opticalCentre,Socket(_anchorRow),texel,metres);
                _selectionStarted=true;
            }
            // Constrain the final physical pose by actual protected regions,
            // not by the amount of idle travel. A small key can need a larger
            // translation than a main plate as its nearer edge turns in.
            float half=540*camera.aspect;
            var first=opticalCentre+Socket(0);
            var third=opticalCentre+Socket(2);
            float left=(17-half)*(first.z+BridgeSheet.FocusDepth)/z-(first.x-223*texel.x)/metres;
            float right=(table/unit-22-half)*(third.z+BridgeSheet.FocusDepth)/z-
                (third.x+223*texel.x)/metres;
            float headroom= (540-154)*(first.z+BridgeSheet.FocusDepth)/z-(first.y+45.5f*texel.y)/metres;
            var stable=new Vector3(Mathf.Clamp(_selectionOffset.x,left,Mathf.Max(left,right))*metres,
                Mathf.Clamp(_selectionOffset.y,-27,Mathf.Clamp(headroom,0,27))*metres,BridgeSheet.FocusDepth);
            // The three keys form a single lip entirely below the chart.
            // Applying the chart clearance to their right tips at 4:3 would
            // pull them away from the pointer by over a dozen pixels.
            var footer=stable;
            var terminal=opticalCentre+Socket(6);
            float stop=(half-17)*(terminal.z+BridgeSheet.FocusDepth)/z-
                (terminal.x+68.5f*texel.x)/metres;
            footer.x=Mathf.Clamp(_selectionOffset.x,left,Mathf.Max(left,stop))*metres;
            for(int i=0;i<7;i++){
                var sensor=_emission[i].Sensor;
                if(!sensor.Rect||!sensor.Rect.gameObject.activeInHierarchy)return false;
                var slot=Socket(i);
                var sheet=sensor.Sheet;
                sheet.Place(camera,_steering.Read(i),opticalCentre,slot,texel,run/unit,metres,
                    _stage.ReceiverTilt,i,sensor.Film.Size,phase,i<4?stable:footer,_bearing,starting,dt,_driftRoom);
                var destination=_receivers[i];
                bool key=i>3;
                destination.Corners[0]=key?sheet.At(6,7):sheet.At(8,8);
                destination.Corners[1]=key?sheet.At(134,7):sheet.At(433,8);
                destination.Corners[2]=key?sheet.At(140,51):sheet.At(448,99);
                destination.Corners[3]=key?sheet.At(15,51):sheet.At(26,99);
                destination.Spot=sheet.Centre;
                destination.Focus=Mathf.Max(sensor.Force,sensor.Pressed);
                destination.Touch=Mathf.Max(sensor.Pressed,1-sensor.Flash);
            }
            return true;
        }
        private void LateUpdate()=>SyncMenuLight(Mathf.Min(.075f,Time.unscaledDeltaTime));
        private void SyncMenuLight(float dt){
            if(_stage==null||_glass==null||_l1Group==null)return;
            float progress=_stage.HoloFlightProgress;
            bool show=!PortShown&&!_pureViewActive && _l1Group.isActiveAndEnabled && isActiveAndEnabled &&
                progress<.22f&&_l1Group.alpha>.001f;
            var bounds=_glass.rect;
            if(!show||bounds.width<1||bounds.height<1||!FollowEmitter(bounds,dt)){
                HideMenuLight();return;
            }
            _glassTime=Mathf.Repeat(_glassTime+dt,1232f);
            EmitGlass(_glassTime);
            _projecting=true;
            if(!_menuProjection){_stage.StopMenuBeam();return;}
            float power=FocusVisibility*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.015f,.21f,progress)));
            _stage.DrawMenuBeam(_receivers,power,_glassTime);
        }
    }
}
