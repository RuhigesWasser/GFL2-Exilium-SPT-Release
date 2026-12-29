using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

namespace Gfl2.MainMenu
{
    // The same master defines the portrait, socket, hover seam and hit test.
    // Extend both left runs to meet their horizontal edges directly.
    // Sample at the original scale so the eyes keep their position.
    internal sealed class BridgeWatchPortrait : RawImage
    {
        public BridgeWatchPortrait(IntPtr ptr) : base(ptr) { }
        private static readonly Vector2[] Cut=BridgeWatchProfile.Portrait;
        public override void OnPopulateMesh(Mesh m)
        {
            useLegacyMeshGeneration = false;
            var vh = new VertexHelper();
            try { OnPopulateMesh(vh); vh.FillMesh(m); }
            finally { vh.Dispose(); }
        }
        public override void OnPopulateMesh(VertexHelper vh){
            vh.Clear();
            Rect rect=rectTransform.rect;
            Color32 tone=color;
            for(int i=0;i<Cut.Length;i++){
                var v=Cut[i];
                Vector2 uv=new Vector2(.5f+(v.x-51.5f)/102f,.562f-(v.y-33f)/102f);
                vh.AddVert(new Vector3(rect.xMin+v.x,rect.yMax-v.y,0),tone,uv);
                if(i>1)vh.AddTriangle(0,i-1,i);
            }
        }
    }

    internal sealed class BridgeWatchKey : MonoBehaviour,ICanvasRaycastFilter
    {
        public BridgeWatchKey(IntPtr ptr) : base(ptr) { }
        internal Image Arrow;
        internal TextMeshProUGUI Name;
        private float previous=-1;
        public bool IsRaycastLocationValid(Vector2 p,Camera camera){
            var tr=GetComponent<RectTransform>();
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(tr,p,camera,out var q))return false;
            float x=q.x-tr.rect.xMin,y=tr.rect.yMax-q.y;
            // The chassis is decorative. Only the angled window and the
            // sloped name plate receive input, in the same Y-down coordinates.
            var row=BridgeWatchProfile.Button;
            var previous=row[row.Length-1];
            for(int i=0;i<row.Length;i++){
                var next=row[i];
                if((next.x-previous.x)*(y-previous.y)<(next.y-previous.y)*(x-previous.x))return false;
                previous=next;
            }
            return true;
        }
        internal void Illuminate(float focus,float press){
            float v=Mathf.SmoothStep(0,1,focus)-.27f*press;
            if(Mathf.Abs(v-previous)<.0001f||!Arrow)return;
            previous=v;
            Arrow.rectTransform.anchoredPosition=new Vector2(225,-24-3.2f*v);
            Arrow.color=Color.Lerp(new Color(.75f,.89f,.91f),new Color(1f,.75f,.42f),focus);
            Name.color=Color.Lerp(new Color(.897f,.968f,.98f),Color.white,focus);
        }
    }

    // Horizontal strip of ten individual phosphor masks and an overflow sign.
    // Only active glyphs are submitted. The same per-cell material affects
    // the header, live counter, envelope and caption in the small receiver.
    internal sealed class BridgeMailSegments : RawImage
    {
        public BridgeMailSegments(IntPtr ptr) : base(ptr) { }
        private string symbols=string.Empty;
        internal string Value=>symbols;
        internal void SetCount(int n){
            string value=n<=0?string.Empty:(n>999?"999+":n.ToString(CultureInfo.InvariantCulture));
            if(symbols==value)return;
            symbols=value;SetVerticesDirty();
        }
        public override void OnPopulateMesh(Mesh m)
        {
            useLegacyMeshGeneration = false;
            var vh = new VertexHelper();
            try { OnPopulateMesh(vh); vh.FillMesh(m); }
            finally { vh.Dispose(); }
        }
        public override void OnPopulateMesh(VertexHelper vh){
            vh.Clear();
            if(symbols.Length==0)return;
            var rect=rectTransform.rect;
            float w=22.5f,h=27.4f;
            float advance=18.2f;
            float s=Mathf.Min(1,rect.width/(w+advance*(symbols.Length-1)));
            w*=s;h*=s;advance*=s;
            float x=rect.center.x-.5f*(w+advance*(symbols.Length-1));
            float bottom=rect.center.y-h*.5f;
            for(int i=0;i<symbols.Length;i++,x+=advance){
                int index=symbols[i]=='+'?10:symbols[i]-'0';
                float u=(index+.021f)/11,v=(index+.979f)/11;
                int idx=vh.currentVertCount;
                vh.AddVert(new Vector3(x,bottom),color,new Vector2(u,0));
                vh.AddVert(new Vector3(x,bottom+h),color,new Vector2(u,1));
                vh.AddVert(new Vector3(x+w,bottom+h),color,new Vector2(v,1));
                vh.AddVert(new Vector3(x+w,bottom),color,new Vector2(v,0));
                vh.AddTriangle(idx,idx+1,idx+2);vh.AddTriangle(idx,idx+2,idx+3);
            }
        }
    }
    internal sealed partial class SchemeADeckHud
    {
        private BridgeMailSegments _mailDigits;
        private RectTransform _readout;
        private void BuildWatch(Transform rail){
            var obj=CreatePanel("Pill_Adjutant",rail,Color.clear);
            var hit=obj.GetComponent<Image>();
            Box(hit.rectTransform,10,14,286,68);
            var button=ActionButton(obj,hit,ToggleAdjutantModal);
            var hot=Art(hit.transform,"watch_focus",0,0,286,68);
            var card=Box(ChartRoot("OnWatch",hit.transform),0,0,111,68).gameObject.AddComponent<BridgeWatchPortrait>();
            card.raycastTarget=false;card.enabled=false;
            _operatorBust=card;
            _operatorFallback=Art(hit.transform,"tool_duty",33,14,40,40,LightInk);
            Art(hit.transform,"watch_seam",0,0,111,68);
            var name=Ink(hit.transform,"Lbl","更换看板",109,10,116,48,25.2f,CloudInk,TextAlignmentOptions.Midline,true);
            ExiliumLanguage.MenuFace(name);
            name.characterSpacing=ExiliumLanguage.Active?0f:2.7f;
            name.fontSizeMin=ExiliumLanguage.Active?12f:15.3f;
            _adjutantBtnTmp=name;
            var watch=obj.AddComponent<BridgeWatchKey>();
            watch.Arrow=Art(hit.transform,"watch_arrow",225,24,22,17);
            watch.Name=name;
            var fx=obj.AddComponent<OpticalButton>();fx.Watch=watch;fx.Init(button,hot,null,null);
        }
        private void BuildReadout(RectTransform parent){
            _envelope=Art(parent,"letter",22,16,26,25);
            _readout=Box(ChartRoot("Mail.Readout",parent),91,15,43,28);
            var seam=Art(_readout,"readout",0,0,9,28);
            _mailDigits=Box(ChartRoot("NewMail",_readout),6,0,36,28).gameObject.AddComponent<BridgeMailSegments>();
            _mailDigits.raycastTarget=false;
            var atlas=Master("digits");
            _mailDigits.texture=atlas?atlas.texture:null;
            var plate=_emission[_emission.Count-1];
            plate.Add(_envelope,1);plate.Add(seam,1);plate.Add(_mailDigits,7);
            SetMail(_compat?.UnreadMailCount??0);
        }
        private void SetMail(int unread){
            if(!_mailDigits||!_mailText||!_envelope)return;
            unread=Mathf.Max(0,unread);
            if(unread==_mailShown)return;
            _mailShown=unread;
            bool any=unread>0,wide=unread>99;
            _readout.gameObject.SetActive(any);
            _mailDigits.SetCount(unread);
            float start=wide?80:unread>9?87:92;
            Box(_readout,start,15,135-start,28);
            Box(_mailDigits.rectTransform,8.75f,0,124.5f-start,28);
            Box(_mailText.rectTransform,!any?66:wide?41:47,5,wide?37:43,48);
            Box(_envelope.rectTransform,!any?34:wide?18:21,16,wide?23:26,25);
            _envelope.color=any?Color.white:new Color(.83f,.96f,1f,.91f);
        }
    }
}
