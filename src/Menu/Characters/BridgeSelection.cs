using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        private bool _selectionWanted,_quietDrive;
        private float _handoffSweep,_selectionVelocity;
        internal float SelectionPhase {get;private set;}
        internal float SelectionWait {get;private set;}
        internal float SelectionMix=>EaseSelection(SelectionPhase);
        internal static float EaseSelection(float x){
            x=Mathf.Clamp01(x);
            return x*x*x*(10+x*(6*x-15));
        }

        // Only the projection buttons raise this request. Idempotence matters:
        // a move from one row to the next must not re-arm the gesture timer.
        internal void RequestSelection(bool wanted){
            if(wanted==_selectionWanted)return;
            _selectionWanted=wanted;
            SelectionWait=wanted&&!_quietDrive&&_optic!=null?_optic.RemainingMove():0;
        }
        internal void ResetSelection(){
            _selectionWanted=_quietDrive=false;
            _selectionVelocity=_handoffSweep=SelectionPhase=SelectionWait=0;
        }
        private void StepSelection(float dt){
            if(!_quietDrive){
                if(!_selectionWanted)return;
                if(SelectionWait>0){
                    // Run the original track through its last key, including a
                    // double nod that crosses the loop boundary. Do not sample
                    // the next segment and decide to wait for it a second time.
                    SelectionWait=Mathf.Max(0,SelectionWait-dt);
                    return;
                }
                _handoffSweep=_optic.Sweep;
                _quietDrive=true;
            }
            _optic.ContinueIdle();
            // This clock drives only the head. Each panel follows the turn
            // with its own inertia, including on re-entry during release.
            bool into=_selectionWanted || _handoffSweep>.0001f;
            _selectionVelocity=Mathf.MoveTowards(_selectionVelocity,into?2.68f:-1.94f,dt*18);
            SelectionPhase=Mathf.Clamp01(SelectionPhase+dt*_selectionVelocity);
            if(SelectionPhase==1f){
                _handoffSweep=0;
                if(_selectionVelocity>0)_selectionVelocity=0;
            }
            if(SelectionPhase==0f){
                if(_selectionVelocity<0)_selectionVelocity=0;
                if(!into)_quietDrive=false;
            }
        }
    }

    internal sealed partial class SchemeADeckHud
    {
        private int _anchorRow=-1;
        private Vector2 _anchorPointer,_selectionOffset;
        private Vector3 _bearing;
        private float _linger,_dwell;
        private float _driftRoom=1;
        private bool _selectionStarted,_selectionRequested;

        private void ReleaseSelectionIntent(){
            _anchorRow=-1;_linger=_dwell=0;_selectionRequested=false;
            if(_stage)_stage.RequestSelection(false);
        }
        private void ClearSelection(){
            ReleaseSelectionIntent();
            _selectionStarted=false;
            foreach(var panel in _emission)panel.Sensor?.Sheet?.ResetFocus();
            _selectionOffset=Vector2.zero;_bearing=Vector3.zero;_driftRoom=1;
        }
        // Only sustain a previously acquired session in the internal gutters.
        // This never participates in hit testing. Unlit gaps cannot click.
        private bool WithinSelection(Vector2 point){
            for(int i=0;i<_emission.Count;i++){
                var sheet=_emission[i].Sensor.Sheet;
                if(!sheet.Ready||!sheet.Intersect(point,out var p))continue;
                float y=Mathf.Clamp01(p.y/sheet.Design.y);
                if(i<4){
                    if(p.y>=(i==0?3:-20)&&p.y<=127&&p.x>=3+18*y&&p.x<=438+21*y)return true;
                }else if(p.y>=-17&&p.y<=56&&p.x>=(i==4?2:-5)+9*y&&p.x<=(i==6?139:147)+9*y)return true;
            }
            return false;
        }
        private void ReadSelection(float dt){
            if(!_menuProjection||!_l1Group.interactable||_stage.IsHoloModeTarget||
               (_modDockModal&&_modDockModal.activeInHierarchy)||MusicModalOpen){
                // Keep the existing bearing until the last visible frame of
                // a transition. Resetting it here would pop the plate sideways.
                ReleaseSelectionIntent();return;
            }
            bool on=false;
            for(int i=0;i<_emission.Count;i++){
                var sensor=_emission[i].Sensor;
                if(!sensor || !sensor.OverGlass || !sensor.isActiveAndEnabled)continue;
                _anchorRow=i;_anchorPointer=sensor.GlassPoint;on=true;break;
            }
            if(on){
                _linger=.215f;
                _dwell=Mathf.Min(1,_dwell+dt);
                if(_dwell>=.083f)_selectionRequested=true;
            }else{
                _dwell=0;
                if(_selectionRequested&&Input.mousePresent&&WithinSelection(Input.mousePosition))_linger=.215f;
                else if(_stage.SelectionPhase<=0)_linger=0; // cancelled before hand-off
                else _linger=Mathf.Max(0,_linger-dt);
                if(_linger<=0)_selectionRequested=false;
            }
            _stage.RequestSelection(_selectionRequested);
        }

        // Find the one translation that preserves the point under the cursor
        // as the panel is brought square to the eye. Capture it once only.
        // A bounded offset keeps the chart and the top rail reachable.
        private Vector2 CaptureSelection(Vector3 pivot,Vector3 slot,Vector2 texel,float metres){
            _bearing=Vector3.zero;
            if(_anchorRow<0||_anchorRow>=_emission.Count)return Vector2.zero;
            var sheet=_emission[_anchorRow].Sensor.Sheet;
            if(sheet==null||!sheet.Ready||!sheet.Intersect(_anchorPointer,out var q))return Vector2.zero;
            q.x=Mathf.Clamp(q.x,0,sheet.Design.x);
            q.y=Mathf.Clamp(q.y,0,sheet.Design.y);
            // Rotate around the original contact. At the thin lip of a
            // shortcut leave only a fraction of a pixel of translation;
            // the perspective motion stays live and the hit-test stays exact.
            float edge=_anchorRow<4?8:7;
            float room=Mathf.Min(q.y-edge,sheet.Design.y-edge-q.y);
            room=Mathf.Min(room,Mathf.Min(q.x-edge,sheet.Design.x-edge-q.x));
            _driftRoom=Mathf.Lerp(.12f,1f,BridgeSceneStage.EaseSelection((room-2f)/8f));
            Vector3 aimed=sheet.At(q.x,q.y);
            var delta=Vector2.Scale(q-sheet.Design*.5f,texel);
            _bearing=slot+new Vector3(delta.x,-delta.y,0);
            Vector3 flat=pivot+_bearing+new Vector3(0,0,BridgeSheet.FocusDepth);
            Vector2 motion=(aimed*(flat.z/aimed.z)-flat)/metres;
            return motion;
        }
        private void OnApplicationFocus(bool focused){
            if(focused)return;
            ReleaseSelectionIntent();
            foreach(var plate in _emission)if(plate.Sensor)plate.Sensor.ClearFilm();
        }
    }
}
