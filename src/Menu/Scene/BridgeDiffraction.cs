using UnityEngine;

namespace Gfl2.MainMenu
{
    // A short-lived record of the luminous cells disturbed on ONE receiver.
    // Coordinates are the same top-left design units as the vector masters.
    // No pointer geometry is rendered. All pigment on this plate samples the same texture.
    internal sealed class BridgeDiffraction
    {
        private readonly bool key;
        private readonly bool destination;
        private readonly int columns, rows;
        private readonly float dx,dy;
        private readonly float[] energy;
        private readonly Color32[] data;
        private readonly bool[] surface;
        internal readonly Vector2 Size;
        internal readonly Texture2D State;
        internal bool Active { get; private set; }
        internal BridgeDiffraction(bool small,bool port=false)
        {
            key=small;destination=port;
            Size=key?new Vector2(149,58):new Vector2(462,107);
            columns=key?60:176;
            rows=key?24:42;
            dx=Size.x/columns;dy=Size.y/rows;
            energy=new float[columns*rows];
            surface=new bool[energy.Length];
            data=new Color32[energy.Length];
            for(int y=0,i=0;y<rows;y++)
                for(int x=0;x<columns;x++,i++)surface[i]=Contains(new Vector2((x+.5f)*dx,(y+.5f)*dy));
            State=new Texture2D(columns,rows,TextureFormat.RGBA32,false,true){
                name="Bridge.ReceiverState",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.DontSave
            };
            Upload();
        }
        internal bool Contains(Vector2 p)
        {
            float y=p.y;
            if(destination){
                // These are the actual two cuts of the port masters, in their
                // own coordinate systems. The UV grid remains that of the HUD.
                float x=p.x*(key?104:484)/Size.x;
                y*=(key?80:108)/Size.y;
                if(key)return y>=5 && y<=72 &&
                    x>=Mathf.Max(18-14*(y-5)/57,4+(y-62)) &&
                    x<=Mathf.Min(89+(y-5),99-14*(y-15)/57);
                return y>=7 && y<=99 &&
                    x>=Mathf.Max(21-17*(y-7)/75,4+(y-82)) &&
                    x<=Mathf.Min(462+(y-7),479-17*(y-24)/75);
            }
            if(key)return y>=7 && y<=51 && p.x>=6+(y-7)*9f/44f &&
                p.x<=Mathf.Min(134+(y-7)*9f/40f,143-(y-47)*.75f);
            return y>=8 && y<=99 && p.x>=8+(y-8)*18f/91f &&
                p.x<=Mathf.Min(433+(y-8)*21f/85f,454-(y-93));
        }
        private static byte Encode(float f)=>(byte)Mathf.Clamp(Mathf.RoundToInt(128f+f*126f),1,254);
        internal void Stamp(Vector2 a,Vector2 b,bool press)
        {
            // Deposit an anisotropic, shallow pressure patch in the glass.
            // Measure point-segment distance in these units so a fast diagonal
            // stroke, a corner entry and a stationary tap have the same reach.
            Vector2 radius=key?new Vector2(52,29):new Vector2(109,54);
            if(press)radius*=1.16f;
            Vector2 invR=new Vector2(1/radius.x,1/radius.y);
            Vector2 v=Vector2.Scale(b-a,invR);
            float inv=1f/Mathf.Max(v.sqrMagnitude,1e-7f);
            Vector2 dir=v.normalized;
            float magnitude=press?1f:.85f;
            int left=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.x,b.x)-radius.x)/dx));
            int right=Mathf.Min(columns-1,Mathf.CeilToInt((Mathf.Max(a.x,b.x)+radius.x)/dx));
            int top=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.y,b.y)-radius.y)/dy));
            int bottom=Mathf.Min(rows-1,Mathf.CeilToInt((Mathf.Max(a.y,b.y)+radius.y)/dy));
            for(int y=top;y<=bottom;y++)
            for(int x=left;x<=right;x++){
                int i=y*columns+x;
                if(!surface[i])continue;
                Vector2 p=new Vector2(((x+.5f)*dx-a.x)*invR.x,((y+.5f)*dy-a.y)*invR.y);
                float k=Mathf.Clamp01(Vector2.Dot(p,v)*inv);
                Vector2 q=p-v*k;
                float d=q.sqrMagnitude;
                if(d>=1)continue;
                float impulse=magnitude*(1f-d*d)*(1f-.36f*d);
                if(impulse<=energy[i])continue;
                var scatter=q*.85f+dir*.28f;
                energy[i]=impulse;
                data[i]=new Color32((byte)(255*impulse),Encode(scatter.x),Encode(scatter.y),press?(byte)255:(byte)0);
                Active=true;
            }
        }
        private void Upload(){
            State.SetPixels32(data);
            State.Apply(false,false);
        }
        internal void Advance(float dt)
        {
            if(!Active)return;
            bool keep=false;
            for(int i=0;i<energy.Length;i++){
                float value=energy[i];if(value<=0)continue;
                value=Mathf.Max(0,value-dt*(data[i].a==0?2.67f:2.31f));
                energy[i]=value;
                data[i].r=(byte)(255*value);
                if(value>0)keep=true;
            }
            Active=keep;
            Upload();
        }
        internal void Reset(){
            if(!Active)return;
            System.Array.Clear(data,0,data.Length);
            System.Array.Clear(energy,0,energy.Length);
            Active=false;
            Upload();
        }
        internal void Release(){if(State)Object.Destroy(State);}
    }
}
