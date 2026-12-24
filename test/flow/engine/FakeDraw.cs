// Local test tool. Engine calls for textures, sprites, fonts, text measuring, canvas and input.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

public class Tex { public int W,H; public Color32[] Px; }
public class Spr { public Texture2D Texture; public Rect Rect; public Vector2 Pivot; public float Unit=100; public Vector4 Border; public string Name; }
public class Cam { public float Scale=1; public RenderMode Mode; public int Order; }

public static class UnityEngine_Texture {
    static Tex D(Texture t)=>(Tex)Host.Of(t).Data;
    public static int GetDataWidth(Texture t)=>D(t).W;
    public static int GetDataHeight(Texture t)=>D(t).H;
    public static bool get_isReadable(Texture t)=>true;
    public static TextureDimension GetDimension(Texture t)=>TextureDimension.Tex2D;
    public static void set_wrapMode(Texture t,TextureWrapMode v){}
    public static void set_filterMode(Texture t,FilterMode v){}
    public static void get_texelSize_Injected(Texture t,out Vector2 r)=>r=new Vector2(1f/D(t).W,1f/D(t).H);
}
public static class UnityEngine_Texture2D {
    static Tex D(Texture2D t)=>(Tex)Host.Of(t).Data;
    public static bool Internal_CreateImpl(Texture2D t,int w,int h,int mips,GraphicsFormat f,TextureColorSpace s,TextureCreationFlags g,IntPtr p,string l){
        Host.Register(t,"",null,new Tex{W=w,H=h,Px=new Color32[w*h]});return true;}
    public static bool get_isReadable(Texture2D t)=>true;
    public static TextureFormat get_format(Texture2D t)=>TextureFormat.RGBA32;
    public static void SetAllPixels32(Texture2D t,Color32[] c,int mip)=>Array.Copy(c,D(t).Px,c.Length);
    public static void SetPixelsImpl(Texture2D t,int x,int y,int w,int h,Color[] c,int mip,int frame){var d=D(t);for(int j=0;j<h;j++)for(int i=0;i<w;i++)d.Px[(y+j)*d.W+x+i]=c[j*w+i];}
    public static void SetPixelImpl_Injected(Texture2D t,int image,int mip,int x,int y,ref Color c)=>D(t).Px[y*D(t).W+x]=c;
    public static void ApplyImpl(Texture2D t,bool mips,bool drop){}
}
public static class UnityEngine_SystemInfo {
    public static long MaxGraphicsBufferSize()=>int.MaxValue;
    public static bool SupportsTextureFormatNative(TextureFormat f)=>true;
    public static bool IsFormatSupported(GraphicsFormat f,FormatUsage u)=>true;
    public static GraphicsFormat GetCompatibleFormat(GraphicsFormat f,FormatUsage u)=>f;
    public static int GetProcessorCount()=>Environment.ProcessorCount;
}
public static class UnityEngine_Sprite {
    static Spr D(Sprite s)=>(Spr)Host.Of(s).Data;
    public static Sprite CreateSprite_Injected(Texture2D t,ref Rect r,ref Vector2 p,float unit,uint extrude,SpriteMeshType m,ref Vector4 b,bool f,SecondarySpriteTexture[] x)
        =>Host.Blank<Sprite>("",new Spr{Texture=t,Rect=r,Pivot=p,Unit=unit,Border=b});
    public static Texture2D get_texture(Sprite s)=>D(s).Texture;
    public static float get_pixelsPerUnit(Sprite s)=>D(s).Unit;
    public static float get_spriteAtlasTextureScale(Sprite s)=>1;
    public static Texture2D get_associatedAlphaSplitTexture(Sprite s)=>null;
    public static int GetPacked(Sprite s)=>0;
    public static void get_rect_Injected(Sprite s,out Rect r)=>r=D(s).Rect;
    public static void get_border_Injected(Sprite s,out Vector4 r)=>r=D(s).Border;
    public static void get_pivot_Injected(Sprite s,out Vector2 r)=>r=D(s).Pivot;
    public static void GetPadding_Injected(Sprite s,out Vector4 r)=>r=Vector4.zero;
    public static void GetInnerUVs_Injected(Sprite s,out Vector4 r)=>r=new Vector4(0,0,1,1);
    public static void GetOuterUVs_Injected(Sprite s,out Vector4 r)=>r=new Vector4(0,0,1,1);
}
public static class UnityEngine_Font {
    public static void Internal_CreateDynamicFont(Font f,string[] names,int size)=>Host.Register(f,names[0],null,names);
    public static void Internal_CreateFont(Font f,string name)=>Host.Register(f,name);
    public static bool get_dynamic(Font f)=>true;
    public static int get_fontSize(Font f)=>18;
    public static Material get_material(Font f)=>null;
    public static bool HasCharacter(Font f,int c)=>true;
}
// Advance widths per 1000 em come from the installed YaHei files, line height is the font's own.
public static class Metric {
    public static readonly int[][] Wide={new int[65536],new int[65536]};
    public const double Ascent=1.016,Descent=.255,Line=Ascent+Descent;
    public static void Load(string file){
        using var r=new BinaryReader(File.OpenRead(file));
        foreach(var t in Wide)for(int i=0;i<65536;i++)t[i]=r.ReadUInt16();
    }
    public static double Of(char c,double px,bool bold)=>c=='\n'?0:Math.Round(Wide[bold?1:0][c]*px/1000);
    // Break lines the way the engine does: at spaces, and anywhere between CJK characters.
    public static List<string> Wrap(string s,double px,bool bold,double width,bool wrap){
        var lines=new List<string>();
        foreach(var para in s.Replace("\r","").Split('\n')){
            if(!wrap){lines.Add(para);continue;}
            int start=0,cut=-1;double w=0;
            for(int i=0;i<para.Length;i++){
                double a=Of(para[i],px,bold);
                if(w+a>width+.01&&i>start&&para[i]!=' '){
                    int at=cut>start?cut:i;lines.Add(para.Substring(start,at-start).TrimEnd(' '));
                    start=at;while(start<para.Length&&para[start]==' ')start++;
                    if(start>i){i=start-1;w=0;cut=-1;continue;}
                    w=0;for(int k=start;k<i;k++)w+=Of(para[k],px,bold);cut=-1;
                }
                w+=a;char c=para[i];if(c==' '||c>=0x2E80)cut=i+1;
            }
            lines.Add(para.Substring(Math.Min(start,para.Length)));
        }
        return lines;
    }
    public static double Width(string s,double px,bool bold){double w=0;foreach(char c in s)w+=Of(c,px,bold);return w;}
}
public class Gen { public Rect Area; public int Count,Size; }
public static class UnityEngine_TextGenerator {
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextGenerator,Gen> data=new();
    static Gen D(TextGenerator t)=>data.GetOrCreateValue(t);
    public static IntPtr Internal_Create()=>new IntPtr(1);
    public static void Internal_Destroy(IntPtr p){}
    public static bool Populate_Internal_Injected(TextGenerator t,string s,Font f,ref Color c,int size,float scale,float spacing,FontStyle style,bool rich,bool best,int min,int max,
        int vertical,int horizontal,bool bounds,TextAnchor anchor,float ex,float ey,float px,float py,bool gen,bool geo,out uint error){
        error=0;var d=D(t);double at=Math.Ceiling(size*scale-1e-3);bool bold=style==FontStyle.Bold;
        var lines=Metric.Wrap(s??"",at,bold,ex,horizontal==0&&ex>0);
        double w=lines.Count==0?0:lines.Max(l=>Metric.Width(l,at,bold));
        d.Area=new Rect(0,0,(float)w,(float)(at*Metric.Line*(1+(lines.Count-1)*spacing)));d.Count=(s??"").Length+1;d.Size=(int)at;return true;
    }
    public static void get_rectExtents_Injected(TextGenerator t,out Rect r)=>r=D(t).Area;
    public static int get_characterCount(TextGenerator t)=>D(t).Count;
    public static int get_vertexCount(TextGenerator t)=>0;
    public static int get_lineCount(TextGenerator t)=>1;
    public static int get_fontSizeUsedForBestFit(TextGenerator t)=>D(t).Size;
    public static void GetVerticesInternal(TextGenerator t,object l){}
    public static void GetCharactersInternal(TextGenerator t,object l){}
    public static void GetLinesInternal(TextGenerator t,object l){}
}
