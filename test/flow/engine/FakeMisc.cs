// Local test tool. Canvas, input, time, screen and the few asset calls the panel makes.
using System;
using System.Collections.Generic;
using UnityEngine;
using Obj=UnityEngine.Object;

public static class UnityEngine_Canvas {
    static Cam D(Canvas c){var i=Host.Of(c);return (Cam)(i.Data??=new Cam());}
    public static RenderMode get_renderMode(Canvas c)=>D(c).Mode;
    public static void set_renderMode(Canvas c,RenderMode v){D(c).Mode=v;Fit(c);}
    public static bool get_isRootCanvas(Canvas c)=>true;
    public static Canvas get_rootCanvas(Canvas c)=>c;
    public static float get_scaleFactor(Canvas c)=>D(c).Scale;
    public static void set_scaleFactor(Canvas c,float v){D(c).Scale=v;Fit(c);}
    public static float get_referencePixelsPerUnit(Canvas c)=>100;
    public static int get_sortingOrder(Canvas c)=>D(c).Order;
    public static void set_sortingOrder(Canvas c,int v)=>D(c).Order=v;
    public static bool get_pixelPerfect(Canvas c)=>false;
    public static int get_renderOrder(Canvas c)=>0;
    public static Camera get_worldCamera(Canvas c)=>null;
    public static AdditionalCanvasShaderChannels get_additionalShaderChannels(Canvas c)=>0;
    public static void set_additionalShaderChannels(Canvas c,AdditionalCanvasShaderChannels v){}
    // An overlay canvas drives its own rectangle: screen size divided by the scale.
    static void Fit(Canvas c){
        var n=Host.N(c);float s=D(c).Scale;
        n.Min=n.Max=Vector2.zero;n.Pivot=new Vector2(.5f,.5f);n.Size=new Vector2(Host.Width/s,Host.Height/s);
        n.Pos=new Vector2(Host.Width/2f,Host.Height/2f);n.Scale=new Vector3(s,s,1);
    }
}
public static class UnityEngine_CanvasRenderer {
    public static bool get_cullTransparentMesh(CanvasRenderer r)=>false;
    public static void set_cullTransparentMesh(CanvasRenderer r,bool v){}
    public static bool get_cull(CanvasRenderer r)=>false;
    public static void set_cull(CanvasRenderer r,bool v){}
    public static int get_absoluteDepth(CanvasRenderer r)=>0;
    public static bool get_hasMoved(CanvasRenderer r)=>false;
    public static void Clear(CanvasRenderer r){}
    public static void SetColor_Injected(CanvasRenderer r,ref Color c)=>Host.Of(r).Data=c;
    public static void GetColor_Injected(CanvasRenderer r,out Color c)=>c=Host.Of(r).Data is Color v?v:Color.white;
}
public static class UnityEngine_RectTransformUtility {
    public static bool PointInRectangle_Injected(ref Vector2 p,RectTransform t,Camera c,ref Vector4 o){
        var q=new Vector3(p.x,p.y,0);UnityEngine_Transform.InverseTransformPoint_Injected(t,ref q,out var l);
        UnityEngine_RectTransform.get_rect_Injected(t,out var r);return l.x>=r.xMin&&l.x<=r.xMax&&l.y>=r.yMin&&l.y<=r.yMax;}
}
public static class UnityEngine_Screen {
    public static int get_width()=>Host.Width;
    public static int get_height()=>Host.Height;
    public static float get_dpi()=>96;
    public static bool get_fullScreen()=>true;
}
public static class UnityEngine_Time {
    public static float get_time()=>Host.Now;
    public static float get_unscaledTime()=>Host.Now;
    public static float get_realtimeSinceStartup()=>Host.Now;
    public static float get_deltaTime()=>.016f;
    public static float get_unscaledDeltaTime()=>.016f;
    public static float get_timeScale()=>1;
    public static int get_frameCount()=>Host.Frame;
}
public static class UnityEngine_Input {
    public static bool GetKeyInt(KeyCode k)=>Host.Down.Contains(k);
    public static bool GetKeyDownInt(KeyCode k)=>Host.Down.Contains(k);
    public static bool GetKeyUpInt(KeyCode k)=>false;
    public static bool GetMouseButton(int b)=>false;
    public static bool GetMouseButtonDown(int b)=>false;
    public static bool GetMouseButtonUp(int b)=>false;
    public static string get_inputString()=>"";
    public static string get_compositionString()=>"";
    public static bool get_mousePresent()=>true;
    public static void get_mousePosition_Injected(out Vector3 r)=>r=Host.Mouse;
    public static void get_mouseScrollDelta_Injected(out Vector2 r)=>r=Vector2.zero;
    public static void get_compositionCursorPos_Injected(out Vector2 r)=>r=Vector2.zero;
}
public static class UnityEngine_Application {
    public static bool get_isPlaying()=>true;
    public static bool get_isFocused()=>true;
    public static RuntimePlatform get_platform()=>RuntimePlatform.WindowsPlayer;
    public static string get_unityVersion()=>"2022.3.62f2";
    public static string get_dataPath()=>"";
    public static string get_persistentDataPath()=>AppContext.BaseDirectory;
}
public static class UnityEngine_DebugLogHandler {
    public static void Internal_Log(LogType t,LogOption o,string m,Obj c){if(!Host.Quiet)Write(t,m);}
    static void Write(LogType t,string m)=>Console.WriteLine("unity "+t+" "+m);
    public static void Internal_LogException(Exception e,Obj c)=>Console.WriteLine("unity exception "+e);
}
public static class UnityEngine_Resources {
    public static Obj GetBuiltinResource(Type t,string p)=>null;
}
public static class UnityEngine_ResourcesAPIInternal {
    public static Obj Load(string path,Type t)=>Host.Loader?.Invoke(path,t);
}
public static class UnityEngine_TextAsset {
    public static byte[] get_bytes(TextAsset a)=>Host.Of(a)?.Data as byte[];
}
public static class UnityEngine_ScriptableObject {
    public static void CreateScriptableObject(ScriptableObject o)=>Host.Register(o);
    public static ScriptableObject CreateScriptableObjectInstanceFromType(Type t,bool d){var o=(ScriptableObject)Activator.CreateInstance(t,true);if(Host.Of(o)==null)Host.Register(o);return o;}
}
public static class UnityEngine_Shader {
    static readonly Dictionary<string,int> ids=new();
    public static int PropertyToID(string n){lock(ids){if(!ids.TryGetValue(n,out var i))ids[n]=i=ids.Count+1;return i;}}
}
