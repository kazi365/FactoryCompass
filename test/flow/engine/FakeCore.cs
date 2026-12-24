// Local test tool. A small scene graph that stands in for the engine.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;
using Obj=UnityEngine.Object;

public class Info { public string Name=""; public Node Node; public object Data; public bool Off; }
public class Node {
    public GameObject Go; public Transform Tr; public Node Parent; public bool Active=true,Dead,Solid; public int Layer=5;
    public readonly List<Component> Parts=new(); public readonly List<Node> Kids=new();
    public Vector2 Min=new(.5f,.5f),Max=new(.5f,.5f),Pivot=new(.5f,.5f),Pos,Size=new(100,100);
    public float Z; public Quaternion Rot=Quaternion.identity; public Vector3 Scale=Vector3.one;
    public Vector2 Area { get { if(Tr is not RectTransform)return Vector2.zero; if(Parent==null)return Size; var p=Parent.Area; return new Vector2((Max.x-Min.x)*p.x+Size.x,(Max.y-Min.y)*p.y+Size.y); } }
    public Vector2 Local { get {
        if(Parent==null)return Pos; var p=Parent.Area;
        float ax=Min.x+(Max.x-Min.x)*Pivot.x,ay=Min.y+(Max.y-Min.y)*Pivot.y;
        return new Vector2((ax-Parent.Pivot.x)*p.x+Pos.x,(ay-Parent.Pivot.y)*p.y+Pos.y); } }
    public bool Shown { get { for(var n=this;n!=null;n=n.Parent)if(!n.Active||n.Dead)return false; return true; } }
    // Row-major 2D affine, column vectors. Enough for a flat canvas.
    public double[] World { get {
        var l=Local;var q=Rot;double a=2*Math.Atan2(q.z,q.w),c=Math.Cos(a),s=Math.Sin(a);
        double[] m={c*Scale.x,-s*Scale.y,l.x,s*Scale.x,c*Scale.y,l.y};
        return Parent==null?m:Mul(Parent.World,m); } }
    public static double[] Mul(double[] a,double[] b)=>new[]{a[0]*b[0]+a[1]*b[3],a[0]*b[1]+a[1]*b[4],a[0]*b[2]+a[1]*b[5]+a[2],
        a[3]*b[0]+a[4]*b[3],a[3]*b[1]+a[4]*b[4],a[3]*b[2]+a[4]*b[5]+a[5]};
    public static double[] Inv(double[] m){double d=m[0]*m[4]-m[1]*m[3];
        return new[]{m[4]/d,-m[1]/d,(m[1]*m[5]-m[4]*m[2])/d,-m[3]/d,m[0]/d,(m[3]*m[2]-m[0]*m[5])/d};}
}
public static class Host {
    public static readonly Dictionary<int,int> Hit=new();
    public static readonly Dictionary<IntPtr,Info> All=new();
    public static float Now=1000; public static int Frame=100,Width=1920,Height=1080,Serial=1000;
    public static bool Quiet;public static Func<string,Type,Obj> Loader; // where Resources.Load finds things
    public static Vector3 Mouse; public static readonly HashSet<KeyCode> Down=new();
    public static readonly List<(MonoBehaviour,IEnumerator)> Routines=new();
    public static void Missing(int id){lock(Hit){Hit.TryGetValue(id,out var n);Hit[id]=n+1;}}
    static readonly FieldInfo ptr=typeof(Obj).GetField("m_CachedPtr",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
    public static Info Register(Obj o,string name="",Node node=null,object data=null){
        var p=Marshal.AllocHGlobal(16);Marshal.WriteInt32(p,8,++Serial);ptr.SetValue(o,p);
        var i=new Info{Name=name,Node=node,Data=data};lock(All)All[p]=i;return i;
    }
    public static Info Of(Obj o){if((object)o==null)return null;var p=(IntPtr)ptr.GetValue(o);Info i;lock(All)return All.TryGetValue(p,out i)?i:null;}
    public static Node N(Obj o)=>Of(o)?.Node;
    public static T Blank<T>(string name,object data=null) where T:Obj {var o=(T)Activator.CreateInstance(typeof(T),true);Register(o,name,null,data);return o;}
    public static void Kill(Obj o){
        var i=Of(o);if(i==null)return;
        if(o is GameObject||o is Transform)End(i.Node);
        else if(o is Component c&&i.Node!=null){Off(c);i.Node.Parts.Remove(c);Forget(o);}
        else Forget(o);
    }
    static void Forget(Obj o){lock(All)All.Remove((IntPtr)ptr.GetValue(o));ptr.SetValue(o,IntPtr.Zero);}
    static void End(Node n){
        if(n.Dead)return;foreach(var k in n.Kids.ToArray())End(k);
        n.Dead=true;n.Parent?.Kids.Remove(n);foreach(var c in n.Parts.ToArray())Forget(c);Forget(n.Go);
    }
    static void Off(Component c){}
    public static Component Find(Node n,Type t)=>n?.Parts.FirstOrDefault(c=>t.IsInstanceOfType(c));
    public static Component Deep(Node n,Type t,bool all){
        if(n==null||!all&&!n.Active)return null;var c=Find(n,t);if(c!=null)return c;
        foreach(var k in n.Kids){c=Deep(k,t,all);if(c!=null)return c;}return null;
    }
    public static Component Up(Node n,Type t,bool all){for(;n!=null;n=n.Parent){if(!all&&!n.Shown)continue;var c=Find(n,t);if(c!=null)return c;}return null;}
    static void Gather(Node n,Type t,bool deep,bool up,bool all,List<Component> to){
        if(n==null||!all&&(deep||up)&&!n.Active)return;
        foreach(var c in n.Parts)if(t.IsInstanceOfType(c))to.Add(c);
        if(deep)foreach(var k in n.Kids)Gather(k,t,true,false,all,to);
        if(up)Gather(n.Parent,t,false,true,all,to);
    }
    public static Array Many(Node n,Type t,bool typed,bool deep,bool all,bool up,object list){
        var to=new List<Component>();Gather(n,t,deep&&!up,up,all,to);
        if(list is IList l){l.Clear();foreach(var c in to)l.Add(c);return null;}
        var a=Array.CreateInstance(typed?t:typeof(Component),to.Count);for(int i=0;i<to.Count;i++)a.SetValue(to[i],i);return a;
    }
    public static unsafe void Put(IntPtr after,object value){if(value!=null)Unsafe.Write((void*)(after-IntPtr.Size),value);}
    public static Component Attach(Node n,Type t){
        if(t==typeof(RectTransform)||t==typeof(Transform)){
            if(n.Tr!=null&&t.IsInstanceOfType(n.Tr))return n.Tr;
            var old=n.Tr;var tr=(Transform)Activator.CreateInstance(t,true);Register(tr,"",n);
            if(old!=null){n.Parts.Remove(old);Forget(old);}n.Parts.Insert(0,tr);n.Tr=tr;return tr;
        }
        foreach(RequireComponent r in t.GetCustomAttributes(typeof(RequireComponent),true))
            foreach(var q in new[]{r.m_Type0,r.m_Type1,r.m_Type2})if(q!=null&&Find(n,q)==null&&!q.IsAbstract)Attach(n,q);
        var c=(Component)Activator.CreateInstance(t,true);Register(c,"",n);n.Parts.Add(c);
        if(c is MonoBehaviour&&t.Assembly.GetName().Name=="FactoryCompass")
            foreach(string call in new[]{"Awake","OnEnable"}){
                if(t.Name=="Assistant")break;
                var m=t.GetMethod(call,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,Type.EmptyTypes,null);
                if(m!=null&&m.DeclaringType==t)m.Invoke(c,null);
            }
        return c;
    }
    // Let coroutines and delayed work run without a player loop.
    public static void Step(float seconds=.016f){
        Now+=seconds;Frame++;
        foreach(var r in Routines.ToArray()){bool more=false;try{more=r.Item2.MoveNext();}finally{if(!more)Routines.Remove(r);}}
    }
}
