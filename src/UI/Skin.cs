using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        // All generated textures are shared. Only the item sprites belong to the game.
        readonly Dictionary<int,Sprite> corners=new Dictionary<int,Sprite>();
        readonly List<UnityEngine.Object> artwork=new List<UnityEngine.Object>();
        Sprite orbit;
        void ReleaseSkin() {
            for(int i=artwork.Count-1;i>=0;i--) if(artwork[i]!=null) Destroy(artwork[i]);
            artwork.Clear(); corners.Clear(); orbit=null;
        }
        Sprite Bake(int w,int h,Color32[] pixels,int edge) {
            var texture=new Texture2D(w,h,TextureFormat.RGBA32,false);
            texture.wrapMode=TextureWrapMode.Clamp; texture.filterMode=FilterMode.Bilinear;
            texture.SetPixels32(pixels); texture.Apply(false,true);
            var sprite=Sprite.Create(texture,new Rect(0,0,w,h),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect,
                new Vector4(edge,edge,edge,edge));
            artwork.Add(texture); artwork.Add(sprite);return sprite;
        }
        Sprite Corner(int radius) {
            Sprite result;
            if(corners.TryGetValue(radius,out result))return result;
            int edge=radius+1,n=edge*2+2;
            var pixels=new Color32[n*n];
            for(int y=0;y<n;y++) for(int x=0;x<n;x++) {
                float dx=Mathf.Max(0,radius-Mathf.Min(x,n-x-1)-.5f);
                float dy=Mathf.Max(0,radius-Mathf.Min(y,n-y-1)-.5f);
                float a=Mathf.Clamp01(radius+.5f-Mathf.Sqrt(dx*dx+dy*dy));
                pixels[y*n+x]=new Color(1,1,1,a);
            }
            return corners[radius]=Bake(n,n,pixels,edge);
        }
        Sprite Orbit() {
            if(orbit!=null)return orbit;
            const int w=480,h=344;
            var pixels=new Color32[w*h];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                float dx=x-w*.5f,dy=y-h*.5f;
                float a=dx*.95106f+dy*.30902f,b=-dx*.30902f+dy*.95106f;
                float d=Mathf.Sqrt(a*a+5.9f*b*b);
                float fade=Mathf.Clamp01(1-dx*dx/57600f)*Mathf.Clamp01(1-dy*dy/29584f);
                float glow=.38f*Mathf.Exp(-(dx*dx+dy*dy)/9700f);
                float outer=Mathf.Clamp01(2f-Mathf.Abs(d-202f))*.48f;
                float inner=Mathf.Clamp01(2f-Mathf.Abs(d-149f))*.34f;
                pixels[y*w+x]=new Color(1,1,1,(glow+outer+inner)*fade);
            }
            return orbit=Bake(w,h,pixels,0);
        }
        RectTransform Round(Transform host,float x,float y,float width,float height,Color c,int r=8,bool hit=false) {
            var t=Box(host,"Surface",x,y,width,height);
            var img=Fill(t,c,hit);
            img.sprite=Corner(r); img.type=Image.Type.Sliced; img.fillCenter=true;
            return t;
        }
        RectTransform Border(Transform host,float x,float y,float w,float h,Color bg,Color edge,int r=10) {
            var t=Round(host,x,y,w,h,edge,r);
            return Round(t,1,1,w-2,h-2,bg,r-1);
        }
        void Hero(Transform host,float x,float y,float width,float height,int item,int left,int right,Color color) {
            var art=Box(host,"Orbit",x,y,width,height);
            var ring=Fill(art,color);ring.sprite=Orbit();
            float cx=width/2,cy=height/2;
            Icon(art,left,cx-92,cy+4,38);
            Icon(art,right,cx+59,cy-47,32);
            Icon(art,item,cx-48,cy-48,96);
            Round(art,cx-47,cy-31,4,4,color,2);
            Round(art,cx+51,cy+27,5,5,color,2);
        }
        void Stroke(Transform host,float x,float y,float width,float thick,float angle,Color c) {
            var t=Tile(host,x-width*.5f,y-thick*.5f,width,thick,c);
            t.pivot=new Vector2(.5f,.5f);
            t.anchoredPosition=new Vector2(x,-y);
            t.localRotation=Quaternion.Euler(0,0,angle);
        }
        void Tick(Transform host,float x,float y,Color c) {
            Stroke(host,x-4,y+2,7,2.4f,-45,c);
            Stroke(host,x+2,y,12,2.4f,46,c);
        }
        void Arrow(Transform host,float x,float y,Color color,bool back=false) {
            float direction=back?-1:1;
            Stroke(host,x,y,17,1.8f,0,color);
            Stroke(host,x+5*direction,y-3,9,1.8f,-direction*45,color);
            Stroke(host,x+5*direction,y+3,9,1.8f,direction*45,color);
        }
        void Title(Transform host,string s,float x,float y,float w,float h,int size=20) {
            Label(host,s,x,y,w,h,size,Ice,TextAnchor.MiddleLeft,true);
        }
        void Section(string title,string sub="") {
            Header(title,sub);
        }
        void Rule() {Tile(body,32,H-91,W-64,1,LineC);}
    }
}
