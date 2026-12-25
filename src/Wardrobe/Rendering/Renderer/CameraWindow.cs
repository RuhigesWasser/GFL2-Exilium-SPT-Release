using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer
{
    // Some EFT model views are much wider than the screen. Only shade the part that
    // can reach the display. The Image stays in the original layout and retains its
    // raycast area. The projection and UV window are exact inverses of each other.
    internal sealed class CameraWindow
    {
        private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> corners=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
        private RawImage owner;
        private Rect source, applied;
        private bool overridden;
        private bool cropped, align;
        private Rect crop;
        private Rect bounds;
        private Rect viewport;

        internal Vector2 Measure(RawImage image,out Rect uv,bool allowCrop=true)
        {
            if(owner!=image){Restore();owner=image;}
            if(!overridden || image.uvRect!=applied){
                source=image.uvRect;
                overridden=false;
            }
            uv=source;
            var canvas=image.canvas;
            if(canvas)canvas=canvas.rootCanvas;
            Camera ui=canvas && canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null;
            var rect=image.rectTransform;
            rect.GetWorldCorners(corners);
            Vector2 lo=RectTransformUtility.WorldToScreenPoint(ui,corners[0]);
            Vector2 hi=RectTransformUtility.WorldToScreenPoint(ui,corners[2]);
            Vector2 size=new Vector2(Mathf.Abs(hi.x-lo.x),Mathf.Abs(hi.y-lo.y));
            bounds=new Rect(lo,size);
            viewport=bounds;
            align=cropped=false;
            if(size.x<16 || size.y<16 || !canvas || canvas.renderMode==RenderMode.WorldSpace ||
                hi.x<=lo.x || hi.y<=lo.y || source!=new Rect(0,0,1,1))return size;
            Vector2 topLeft=RectTransformUtility.WorldToScreenPoint(ui,corners[1]);
            if(Mathf.Abs(topLeft.x-lo.x)>.05f || Mathf.Abs(topLeft.y-hi.y)>.05f)return size;
            align=true;
            if(!allowCrop)return size;
            Rect screen=canvas.pixelRect;
            if(screen.width<640 || screen.height<360 || size.x<=screen.width+16 && size.y<=screen.height+16)
                return size;
            const float gutter=4;
            Rect visible=Rect.MinMaxRect(Mathf.Max(lo.x,screen.xMin-gutter),Mathf.Max(lo.y,screen.yMin-gutter),
                Mathf.Min(hi.x,screen.xMax+gutter),Mathf.Min(hi.y,screen.yMax+gutter));
            if(visible.width<64 || visible.height<64 || visible.width*visible.height>size.x*size.y*.94f)
                return size;
            viewport=visible;
            cropped=true;
            crop=new Rect((visible.x-lo.x)/size.x,(visible.y-lo.y)/size.y,visible.width/size.x,visible.height/size.y);
            return visible.size;
        }
        internal void Present(Camera camera,int width,int height)
        {
            var uv=source;
            if(cropped){
                // Off-axis frustum. Set this only for stock perspective CameraImages.
                camera.aspect=bounds.width/bounds.height;
                camera.ResetProjectionMatrix();
                var p=camera.projectionMatrix;
                p.SetRow(0,(p.GetRow(0)+(1f-2f*crop.center.x)*p.GetRow(3))/crop.width);
                p.SetRow(1,(p.GetRow(1)+(1f-2f*crop.center.y)*p.GetRow(3))/crop.height);
                camera.projectionMatrix=p;
                uv=new Rect(-crop.x/crop.width,-crop.y/crop.height,1f/crop.width,1f/crop.height);
            }
            // Centre a 2x2 footprint on each physical pixel even on fractional
            // Canvas anchors. Do not change the transform, hit box or user zoom.
            if(align && Mathf.Abs(2*viewport.width-width)<.55f &&
                Mathf.Abs(2*viewport.height-height)<.55f){
                uv=new Rect((2*bounds.x-Mathf.Round(2*viewport.x))/width,
                    (2*bounds.y-Mathf.Round(2*viewport.y))/height,2*bounds.width/width,2*bounds.height/height);
            }
            applied=uv;
            overridden=applied!=source;
            if(owner && owner.uvRect!=uv){
                owner.uvRect=uv;
                if(owner.isActiveAndEnabled)owner.Rebuild(CanvasUpdate.PreRender);
            }
        }
        internal void End(Camera camera)
        {
            if(cropped && camera){
                camera.ResetAspect();camera.ResetProjectionMatrix();
            }
            cropped=false;
        }
        internal void Restore()
        {
            if(overridden && owner && owner.uvRect==applied)owner.uvRect=source;
            overridden=false;owner=null;
        }
    }
}
