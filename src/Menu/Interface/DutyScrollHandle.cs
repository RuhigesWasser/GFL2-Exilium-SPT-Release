using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Gfl2.MainMenu
{
    internal sealed class DutyScrollHandle : MonoBehaviour,IPointerDownHandler,IDragHandler,IScrollHandler
    {
        public DutyScrollHandle(System.IntPtr ptr) : base(ptr) { }
        private ScrollRect _owner;
        internal void Initialize(ScrollRect owner)=>_owner=owner;
        public void OnPointerDown(PointerEventData e)=>OnDrag(e);
        public void OnScroll(PointerEventData e){if(_owner)_owner.OnScroll(e);}
        public void OnDrag(PointerEventData e){
            if(!_owner||!_owner.content||!_owner.viewport)return;
            var t=GetComponent<RectTransform>();
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(t,e.position,e.pressEventCamera,out var p))return;
            float h=_owner.viewport.rect.height;
            if(_owner.content.rect.height<=h)return;
            float thumb=Mathf.Clamp(h*h/_owner.content.rect.height,54,h);
            _owner.StopMovement();
            _owner.verticalNormalizedPosition=Mathf.InverseLerp(t.rect.yMin+.5f*thumb,t.rect.yMax-.5f*thumb,p.y);
        }
    }
}
