// Local test tool. Engine calls of the object tree.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Obj=UnityEngine.Object;

public static class UnityEngine_Object {
    public static void Destroy(Obj o,float t)=>Host.Kill(o);
    public static void DestroyImmediate(Obj o,bool assets)=>Host.Kill(o);
    public static void DontDestroyOnLoad(Obj o){}
    // only for things that are not part of a tree, such as materials
    public static Obj Internal_CloneSingle(Obj o){var i=Host.Of(o);if(i==null||i.Node!=null)return null;var c=(Obj)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(o.GetType());Host.Register(c,i.Name,null,i.Data);return c;}
    public static string GetName(Obj o){var i=Host.Of(o);return i==null?"":i.Node!=null&&o is Component?Host.Of(i.Node.Go).Name:i.Name;}
    public static void SetName(Obj o,string v){var i=Host.Of(o);if(i!=null){if(i.Node!=null&&o is Component)Host.Of(i.Node.Go).Name=v;else i.Name=v;}}
    public static int GetOffsetOfInstanceIDInCPlusPlusObject()=>8;
    public static bool CurrentThreadIsMainThread()=>true;
    public static string ToString(Obj o)=>GetName(o)+" ("+o.GetType().Name+")";
    public static HideFlags get_hideFlags(Obj o)=>HideFlags.None;
    public static void set_hideFlags(Obj o,HideFlags v){}
    public static Obj[] FindObjectsOfType(Type t,bool all){lock(Host.All)return Array.Empty<Obj>();}
}
public static class UnityEngine_GameObject {
    public static void Internal_CreateGameObject(GameObject self,string name){
        var n=new Node{Go=self};Host.Register(self,name,n);Host.Attach(n,typeof(Transform));
    }
    public static Component Internal_AddComponentWithType(GameObject o,Type t)=>Host.Attach(Host.N(o),t);
    public static Component GetComponent(GameObject o,Type t)=>Host.Find(Host.N(o),t);
    public static Component TryGetComponentInternal(GameObject o,Type t)=>Host.Find(Host.N(o),t);
    public static void GetComponentFastPath(GameObject o,Type t,IntPtr p)=>Host.Put(p,Host.Find(Host.N(o),t));
    public static void TryGetComponentFastPath(GameObject o,Type t,IntPtr p)=>Host.Put(p,Host.Find(Host.N(o),t));
    public static Component GetComponentInChildren(GameObject o,Type t,bool all)=>Host.Deep(Host.N(o),t,all);
    public static Component GetComponentInParent(GameObject o,Type t,bool all)=>Host.Up(Host.N(o),t,all);
    public static Array GetComponentsInternal(GameObject o,Type t,bool typed,bool deep,bool all,bool up,object list)=>Host.Many(Host.N(o),t,typed,deep,all,up,list);
    public static Transform get_transform(GameObject o)=>Host.N(o)?.Tr;
    public static int get_layer(GameObject o)=>Host.N(o)?.Layer??5;
    public static void set_layer(GameObject o,int v){}
    public static void SetActive(GameObject o,bool v)=>Host.N(o).Active=v;
    public static bool get_active(GameObject o)=>Host.N(o).Shown;
    public static bool get_activeSelf(GameObject o)=>Host.N(o)?.Active??false;
    public static bool get_activeInHierarchy(GameObject o)=>Host.N(o)?.Shown??false;
    public static string get_tag(GameObject o)=>"Untagged";
}
public static class UnityEngine_Component {
    public static Transform get_transform(Component c)=>Host.N(c)?.Tr;
    public static GameObject get_gameObject(Component c)=>Host.N(c)?.Go;
    public static Component GetComponent(Component c,string t)=>Host.N(c)?.Parts.FirstOrDefault(x=>x.GetType().Name==t);
    public static void GetComponentFastPath(Component c,Type t,IntPtr p)=>Host.Put(p,Host.Find(Host.N(c),t));
    public static void GetComponentsForListInternal(Component c,Type t,object list)=>Host.Many(Host.N(c),t,false,false,true,false,list);
}
public static class UnityEngine_Behaviour {
    public static bool get_enabled(Behaviour b)=>!(Host.Of(b)?.Off??true);
    public static void set_enabled(Behaviour b,bool v){var i=Host.Of(b);if(i!=null)i.Off=!v;}
    // Canvas rebuild queues are not simulated, so nothing reports itself as live to them.
    public static bool get_isActiveAndEnabled(Behaviour b){var i=Host.Of(b);return i!=null&&!i.Off&&i.Node!=null&&i.Node.Shown;}
}
public static class UnityEngine_MonoBehaviour {
    public static bool IsObjectMonoBehaviour(Obj o)=>o is MonoBehaviour;
    public static Coroutine StartCoroutineManaged2(MonoBehaviour b,IEnumerator r){if(r.MoveNext())Host.Routines.Add((b,r));return null;}
    public static void StopAllCoroutines(MonoBehaviour b)=>Host.Routines.RemoveAll(r=>ReferenceEquals(r.Item1,b));
    public static void StopCoroutineFromEnumeratorManaged(MonoBehaviour b,IEnumerator r)=>Host.Routines.RemoveAll(x=>ReferenceEquals(x.Item2,r));
}
public static class UnityEngine_Transform {
    static Node N(Transform t)=>Host.N(t);
    public static Transform GetParent(Transform t)=>N(t)?.Parent?.Tr;
    public static void SetParent(Transform t,Transform p,bool stay){
        var n=N(t);var to=N(p);var at=n.World;
        n.Parent?.Kids.Remove(n);n.Parent=to;to?.Kids.Add(n);
        if(!stay||to==null)return;
        var m=Node.Mul(Node.Inv(to.World),at);var l=n.Local;n.Pos+=new Vector2((float)m[2]-l.x,(float)m[5]-l.y);
    }
    public static int get_childCount(Transform t)=>N(t).Kids.Count;
    public static int GetChildCount(Transform t)=>N(t).Kids.Count;
    public static Transform GetChild(Transform t,int i)=>N(t).Kids[i].Tr;
    static void Move(Transform t,int i){var n=N(t);var k=n.Parent?.Kids;if(k==null)return;k.Remove(n);k.Insert(Math.Clamp(i,0,k.Count),n);}
    public static void SetAsFirstSibling(Transform t)=>Move(t,0);
    public static void SetAsLastSibling(Transform t)=>Move(t,int.MaxValue);
    public static void SetSiblingIndex(Transform t,int i)=>Move(t,i);
    public static int GetSiblingIndex(Transform t)=>N(t).Parent?.Kids.IndexOf(N(t))??0;
    public static bool IsChildOf(Transform t,Transform p){for(var n=N(t);n!=null;n=n.Parent)if(ReferenceEquals(n,N(p)))return true;return false;}
    public static Transform FindRelativeTransformWithPath(Transform t,string path,bool on){
        var n=N(t);foreach(var part in path.Split('/')){n=n?.Kids.FirstOrDefault(k=>Host.Of(k.Go).Name==part);}return n?.Tr;}
    public static bool get_hasChanged(Transform t)=>false;
    public static void set_hasChanged(Transform t,bool v){}
    public static void get_position_Injected(Transform t,out Vector3 r){if(N(t).Solid){r=Mat.Of(N(t)).Point(Vector3.zero);return;}var m=N(t).World;r=new Vector3((float)m[2],(float)m[5],N(t).Z);}
    public static void set_position_Injected(Transform t,ref Vector3 v){var n=N(t);var q=n.Parent==null?new double[]{1,0,0,0,1,0}:Node.Inv(n.Parent.World);
        var l=n.Local;n.Pos+=new Vector2((float)(q[0]*v.x+q[1]*v.y+q[2])-l.x,(float)(q[3]*v.x+q[4]*v.y+q[5])-l.y);n.Z=v.z;}
    public static void get_localPosition_Injected(Transform t,out Vector3 r){var l=N(t).Local;r=new Vector3(l.x,l.y,N(t).Z);}
    public static void set_localPosition_Injected(Transform t,ref Vector3 v){var n=N(t);var l=n.Local;n.Pos+=new Vector2(v.x-l.x,v.y-l.y);n.Z=v.z;}
    public static void get_rotation_Injected(Transform t,out Quaternion r){r=Quaternion.identity;for(var n=N(t);n!=null;n=n.Parent)r=n.Rot*r;}
    public static void set_rotation_Injected(Transform t,ref Quaternion v)=>N(t).Rot=v;
    public static void get_localRotation_Injected(Transform t,out Quaternion r)=>r=N(t).Rot;
    public static void set_localRotation_Injected(Transform t,ref Quaternion v)=>N(t).Rot=v;
    public static void get_localScale_Injected(Transform t,out Vector3 r)=>r=N(t).Scale;
    public static void set_localScale_Injected(Transform t,ref Vector3 v)=>N(t).Scale=v;
    public static void SetLocalEulerAngles_Injected(Transform t,ref Vector3 v,RotationOrder o)=>N(t).Rot=Turn(v.z);
    public static void GetLocalEulerAngles_Injected(Transform t,RotationOrder o,out Vector3 r){var q=N(t).Rot;r=new Vector3(0,0,(float)(2*Math.Atan2(q.z,q.w)*180/Math.PI));}
    public static Quaternion Turn(float z){double a=z*Math.PI/360;return new Quaternion(0,0,(float)Math.Sin(a),(float)Math.Cos(a));}
    public static void get_lossyScale_Injected(Transform t,out Vector3 r){r=Vector3.one;for(var n=N(t);n!=null;n=n.Parent)r=new Vector3(r.x*n.Scale.x,r.y*n.Scale.y,r.z*n.Scale.z);}
    static Vector3 By(double[] m,Vector3 v)=>new((float)(m[0]*v.x+m[1]*v.y+m[2]),(float)(m[3]*v.x+m[4]*v.y+m[5]),v.z);
    public static void TransformPoint_Injected(Transform t,ref Vector3 v,out Vector3 r)=>r=N(t).Solid?Mat.Of(N(t)).Point(v):By(N(t).World,v);
    public static void TransformVector_Injected(Transform t,ref Vector3 v,out Vector3 r)=>r=Mat.Of(N(t)).Way(v);
    public static void TransformDirection_Injected(Transform t,ref Vector3 v,out Vector3 r){get_rotation_Injected(t,out var q);r=q*v;}
    public static void InverseTransformPoint_Injected(Transform t,ref Vector3 v,out Vector3 r)=>r=N(t).Solid?Mat.Of(N(t)).Back(v):By(Node.Inv(N(t).World),v);
    public static void get_localToWorldMatrix_Injected(Transform t,out Matrix4x4 r){if(N(t).Solid){r=Mat.Of(N(t)).Whole();return;}var m=N(t).World;r=Matrix4x4.identity;
        r.m00=(float)m[0];r.m01=(float)m[1];r.m03=(float)m[2];r.m10=(float)m[3];r.m11=(float)m[4];r.m13=(float)m[5];}
}
public static class UnityEngine_RectTransform {
    static Node N(RectTransform t)=>Host.N(t);
    public static void get_rect_Injected(RectTransform t,out Rect r){var n=N(t);var a=n.Area;r=new Rect(-n.Pivot.x*a.x,-n.Pivot.y*a.y,a.x,a.y);}
    public static void get_anchorMin_Injected(RectTransform t,out Vector2 r)=>r=N(t).Min;
    public static void set_anchorMin_Injected(RectTransform t,ref Vector2 v)=>N(t).Min=v;
    public static void get_anchorMax_Injected(RectTransform t,out Vector2 r)=>r=N(t).Max;
    public static void set_anchorMax_Injected(RectTransform t,ref Vector2 v)=>N(t).Max=v;
    public static void get_anchoredPosition_Injected(RectTransform t,out Vector2 r)=>r=N(t).Pos;
    public static void set_anchoredPosition_Injected(RectTransform t,ref Vector2 v)=>N(t).Pos=v;
    public static void get_sizeDelta_Injected(RectTransform t,out Vector2 r)=>r=N(t).Size;
    public static void set_sizeDelta_Injected(RectTransform t,ref Vector2 v)=>N(t).Size=v;
    public static void get_pivot_Injected(RectTransform t,out Vector2 r)=>r=N(t).Pivot;
    public static void set_pivot_Injected(RectTransform t,ref Vector2 v)=>N(t).Pivot=v;
    public static void ForceUpdateRectTransforms(RectTransform t){}
}
public static class UnityEngine_Quaternion {
    static Quaternion Axis(Vector3 a,double t){double s=Math.Sin(t/2);return new Quaternion((float)(a.x*s),(float)(a.y*s),(float)(a.z*s),(float)Math.Cos(t/2));}
    public static void Internal_FromEulerRad_Injected(ref Vector3 e,out Quaternion r)=>r=Axis(Vector3.up,e.y)*Axis(Vector3.right,e.x)*Axis(Vector3.forward,e.z);
    public static void AngleAxis_Injected(float a,ref Vector3 v,out Quaternion r){var n=v.magnitude<1e-6f?Vector3.zero:v/v.magnitude;r=Axis(n,a*Math.PI/180);}
    public static void Inverse_Injected(ref Quaternion q,out Quaternion r)=>r=new Quaternion(-q.x,-q.y,-q.z,q.w);
    public static void FromToRotation_Injected(ref Vector3 a,ref Vector3 b,out Quaternion r){
        var u=a.normalized;var v=b.normalized;double d=Vector3.Dot(u,v);var c=Vector3.Cross(u,v);
        if(d<-.999999){r=Axis(Math.Abs(u.x)<.9f?Vector3.Cross(u,Vector3.right).normalized:Vector3.Cross(u,Vector3.up).normalized,Math.PI);return;}
        double w=1+d,l=Math.Sqrt(w*w+c.sqrMagnitude);r=new Quaternion((float)(c.x/l),(float)(c.y/l),(float)(c.z/l),(float)(w/l));}
    public static void LookRotation_Injected(ref Vector3 f,ref Vector3 u,out Quaternion r){
        var z=f.normalized;var x=Vector3.Cross(u,z).normalized;var y=Vector3.Cross(z,x);
        double t=x.x+y.y+z.z;
        if(t>0){double s=Math.Sqrt(t+1)*2;r=new Quaternion((float)((y.z-z.y)/s),(float)((z.x-x.z)/s),(float)((x.y-y.x)/s),(float)(s/4));}
        else if(x.x>y.y&&x.x>z.z){double s=Math.Sqrt(1+x.x-y.y-z.z)*2;r=new Quaternion((float)(s/4),(float)((y.x+x.y)/s),(float)((z.x+x.z)/s),(float)((y.z-z.y)/s));}
        else if(y.y>z.z){double s=Math.Sqrt(1+y.y-x.x-z.z)*2;r=new Quaternion((float)((y.x+x.y)/s),(float)(s/4),(float)((z.y+y.z)/s),(float)((z.x-x.z)/s));}
        else{double s=Math.Sqrt(1+z.z-x.x-y.y)*2;r=new Quaternion((float)((z.x+x.z)/s),(float)((z.y+y.z)/s),(float)(s/4),(float)((x.y-y.x)/s));}}
    public static void SlerpUnclamped_Injected(ref Quaternion a,ref Quaternion b,float t,out Quaternion r){double d=a.x*(double)b.x+a.y*(double)b.y+a.z*(double)b.z+a.w*(double)b.w,k=d<0?-1:1;d=Math.Min(1,Math.Abs(d));double w=Math.Acos(d),p=1-t,q=t;if(w>1e-4){p=Math.Sin((1-t)*w)/Math.Sin(w);q=Math.Sin(t*w)/Math.Sin(w);}q*=k;double x=a.x*p+b.x*q,y=a.y*p+b.y*q,z=a.z*p+b.z*q,v=a.w*p+b.w*q,n=Math.Sqrt(x*x+y*y+z*z+v*v);r=new Quaternion((float)(x/n),(float)(y/n),(float)(z/n),(float)(v/n));}
    public static void Slerp_Injected(ref Quaternion a,ref Quaternion b,float t,out Quaternion r)=>SlerpUnclamped_Injected(ref a,ref b,Mathf.Clamp01(t),out r);
    public static void LerpUnclamped_Injected(ref Quaternion a,ref Quaternion b,float t,out Quaternion r){
        float s=Quaternion.Dot(a,b)<0?-1:1;var q=new Vector4(a.x+(b.x*s-a.x)*t,a.y+(b.y*s-a.y)*t,a.z+(b.z*s-a.z)*t,a.w+(b.w*s-a.w)*t);q/=q.magnitude;r=new Quaternion(q.x,q.y,q.z,q.w);}
}
