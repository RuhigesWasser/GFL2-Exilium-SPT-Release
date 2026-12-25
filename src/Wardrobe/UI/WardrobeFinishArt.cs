using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer
{
    internal sealed partial class WardrobePage
    {
        // Metadata only. Keep the full-resolution sources out of the always-resident UI atlas.
        private sealed class FinishFrame
        {
            internal string Resource;
            internal Rect Pixels;
        }
        private static readonly Lazy<Dictionary<string,FinishFrame>> finishFrames =
            new Lazy<Dictionary<string,FinishFrame>>(ReadFinishFrames);
        private readonly HashSet<string> residentFinishes = new HashSet<string>(StringComparer.Ordinal);
        private const int FinishBudget = 20;

        private static Dictionary<string,FinishFrame> ReadFinishFrames()
        {
            var result = new Dictionary<string,FinishFrame>(StringComparer.Ordinal);
            try
            {
                using(var stream = typeof(WardrobePage).Assembly.GetManifestResourceStream("RefitWeapon.frames.tsv"))
                using(var input = new StreamReader(stream))
                {
                    string line;
                    while((line = input.ReadLine()) != null)
                    {
                        if(string.IsNullOrWhiteSpace(line)) continue;
                        var t = line.Split('\t');
                        if(t.Length != 6) throw new InvalidDataException("Invalid full weapon preview row");
                        var r = new Rect(int.Parse(t[2]),int.Parse(t[3]),int.Parse(t[4]),int.Parse(t[5]));
                        if(r.x < 0 || r.y < 0 || r.width <= 0 || r.height <= 0 || r.xMax > 1024 || r.yMax > 512)
                            throw new InvalidDataException("Outside full weapon preview: "+t[0]);
                        result.Add(t[0],new FinishFrame { Resource="RefitWeapon."+t[1]+".png", Pixels=r });
                    }
                }
            }
            catch(Exception e) { Rendering.Plugin.Log?.LogWarning("Refit full weapon previews: "+e.Message); }
            return result;
        }

        private RawImage DrawFinishArt(Transform parent,string name,SignatureBook.Finish item,
                                       float x,float y,float width,float height)
        {
            string key = item?.icon;
            if(string.IsNullOrEmpty(key) || key.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            if(!finishFrames.Value.TryGetValue(key,out var frame))
            {
                // Accessory icons are the original, complete squares. Also accept future loose wide art.
                string file = key;
                if(item.type >= 1 && item.type <= 7 && key.EndsWith("_256",StringComparison.Ordinal))
                    file = key.Substring(0,key.Length-4)+"_1024";
                var loose = PortraitTexture(Path.Combine("Signature",file));
                return RawIcon(parent,name,loose,x,y,width,height,Color.white);
            }
            var tex = EmbeddedArt(frame.Resource,true);
            if(!tex) return null;

            // Source bounds use top-left PNG pixels, Unity UVs start at bottom left.
            // The padded rectangle contains every alpha > 0 texel. Fit both axes, never fill-and-crop.
            var r = frame.Pixels;
            float factor = Mathf.Min(width/r.width,height/r.height);
            float w = factor*r.width, h = factor*r.height;
            var raw = RawIcon(parent,name,tex,x+(width-w)*.5f,y+(height-h)*.5f,w,h,Color.white,false);
            raw.uvRect = new Rect(r.x/1024f,1f-r.yMax/512f,r.width/1024f,r.height/512f);
            return raw;
        }
    }
}
