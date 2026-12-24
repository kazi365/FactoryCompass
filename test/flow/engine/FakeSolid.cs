// Local test tool. Objects in three dimensions, colliders, meshes and curves, as far as the game's own prefab reader needs them.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;
using Obj=UnityEngine.Object;

public class Shape { public bool Trigger; public Vector3 Size,Center; public float Radius,Height; public int Way; public Mesh Mesh; }
/// <summary>Position, turn and size of an object as a 3 by 4 matrix.</summary>
public struct Mat {
    public double a,b,c,d,e,f,g,h,i,x,y,z;
    public static Mat Of(Node n){
        double X=n.Rot.x,Y=n.Rot.y,Z=n.Rot.z,W=n.Rot.w,u=n.Scale.x,v=n.Scale.y,w=n.Scale.z;
        var own=new Mat{a=(1-2*(Y*Y+Z*Z))*u,b=2*(X*Y-W*Z)*v,c=2*(X*Z+W*Y)*w,d=2*(X*Y+W*Z)*u,e=(1-2*(X*X+Z*Z))*v,f=2*(Y*Z-W*X)*w,
            g=2*(X*Z-W*Y)*u,h=2*(Y*Z+W*X)*v,i=(1-2*(X*X+Y*Y))*w,x=n.Pos.x,y=n.Pos.y,z=n.Z};
        return n.Parent==null?own:Of(n.Parent).Times(own);
    }
    Mat Times(Mat o)=>new Mat{a=a*o.a+b*o.d+c*o.g,b=a*o.b+b*o.e+c*o.h,c=a*o.c+b*o.f+c*o.i,x=a*o.x+b*o.y+c*o.z+x,
        d=d*o.a+e*o.d+f*o.g,e=d*o.b+e*o.e+f*o.h,f=d*o.c+e*o.f+f*o.i,y=d*o.x+e*o.y+f*o.z+y,
        g=g*o.a+h*o.d+i*o.g,h=g*o.b+h*o.e+i*o.h,i=g*o.c+h*o.f+i*o.i,z=g*o.x+h*o.y+i*o.z+z};
    public Vector3 Way(Vector3 v)=>new((float)(a*v.x+b*v.y+c*v.z),(float)(d*v.x+e*v.y+f*v.z),(float)(g*v.x+h*v.y+i*v.z));
    public Vector3 Point(Vector3 v)=>new((float)(a*v.x+b*v.y+c*v.z+x),(float)(d*v.x+e*v.y+f*v.z+y),(float)(g*v.x+h*v.y+i*v.z+z));
    public Vector3 Back(Vector3 v){
        double X=v.x-x,Y=v.y-y,Z=v.z-z,A=e*i-f*h,B=f*g-d*i,C=d*h-e*g,t=a*A+b*B+c*C;
        return new((float)((A*X+(c*h-b*i)*Y+(b*f-c*e)*Z)/t),(float)((B*X+(a*i-c*g)*Y+(c*d-a*f)*Z)/t),(float)((C*X+(b*g-a*h)*Y+(a*e-b*d)*Z)/t));
    }
    public Matrix4x4 Whole(){var m=Matrix4x4.identity;m.m00=(float)a;m.m01=(float)b;m.m02=(float)c;m.m03=(float)x;m.m10=(float)d;m.m11=(float)e;m.m12=(float)f;m.m13=(float)y;m.m20=(float)g;m.m21=(float)h;m.m22=(float)i;m.m23=(float)z;return m;}
}
public static class UnityEngine_Collider {
    public static bool get_isTrigger(Collider c)=>((Shape)Host.Of(c).Data).Trigger;
    public static bool get_enabled(Collider c)=>!Host.Of(c).Off;
    public static void set_enabled(Collider c,bool v)=>Host.Of(c).Off=!v;
}
public static class UnityEngine_BoxCollider {
    public static void get_center_Injected(BoxCollider c,out Vector3 r)=>r=((Shape)Host.Of(c).Data).Center;
    public static void get_size_Injected(BoxCollider c,out Vector3 r)=>r=((Shape)Host.Of(c).Data).Size;
    public static void set_center_Injected(BoxCollider c,ref Vector3 v)=>((Shape)Host.Of(c).Data).Center=v;
    public static void set_size_Injected(BoxCollider c,ref Vector3 v)=>((Shape)Host.Of(c).Data).Size=v;
}
public static class UnityEngine_SphereCollider {
    public static void get_center_Injected(SphereCollider c,out Vector3 r)=>r=((Shape)Host.Of(c).Data).Center;
    public static float get_radius(SphereCollider c)=>((Shape)Host.Of(c).Data).Radius;
}
public static class UnityEngine_CapsuleCollider {
    public static void get_center_Injected(CapsuleCollider c,out Vector3 r)=>r=((Shape)Host.Of(c).Data).Center;
    public static float get_radius(CapsuleCollider c)=>((Shape)Host.Of(c).Data).Radius;
    public static float get_height(CapsuleCollider c)=>((Shape)Host.Of(c).Data).Height;
    public static int get_direction(CapsuleCollider c)=>((Shape)Host.Of(c).Data).Way;
}
public static class UnityEngine_MeshCollider {
    public static Mesh get_sharedMesh(MeshCollider c)=>((Shape)Host.Of(c).Data).Mesh;
}
public static class UnityEngine_MeshFilter {
    public static Mesh get_sharedMesh(MeshFilter f)=>Host.Of(f)?.Data as Mesh;
}
public static class UnityEngine_Mesh {
    public static void get_bounds_Injected(Mesh m,out Bounds b)=>b=Host.Of(m)?.Data is Bounds x?x:default;
}
public static class UnityEngine_AnimationCurve {
    static readonly ConcurrentDictionary<IntPtr,Keyframe[]> all=new();static int last;
    static Keyframe[] K(AnimationCurve c)=>all.TryGetValue(c.m_Ptr,out var k)?k:Array.Empty<Keyframe>();
    public static IntPtr Internal_Create(Keyframe[] k){var p=(IntPtr)System.Threading.Interlocked.Increment(ref last);all[p]=k==null?Array.Empty<Keyframe>():(Keyframe[])k.Clone();return p;}
    public static void Internal_Destroy(IntPtr p)=>all.TryRemove(p,out _);
    public static Keyframe[] GetKeys(AnimationCurve c)=>(Keyframe[])K(c).Clone();
    public static void SetKeys(AnimationCurve c,Keyframe[] k)=>all[c.m_Ptr]=(Keyframe[])k.Clone();
    public static int get_length(AnimationCurve c)=>K(c).Length;
    public static void GetKey_Injected(AnimationCurve c,int i,out Keyframe k)=>k=K(c)[i];
    // Cubic between two keys, flat outside of them; an infinite slope means a step.
    public static float Evaluate(AnimationCurve c,float t){
        var k=K(c);if(k.Length==0)return 0;if(t<=k[0].time)return k[0].value;if(t>=k[^1].time)return k[^1].value;
        int i=1;while(k[i].time<t)i++;var p=k[i-1];var q=k[i];float w=q.time-p.time,m=p.outTangent*w,n=q.inTangent*w,s=(t-p.time)/w;
        if(float.IsInfinity(m)||float.IsInfinity(n))return p.value;float s2=s*s,s3=s2*s;
        return (2*s3-3*s2+1)*p.value+(s3-2*s2+s)*m+(3*s2-2*s3)*q.value+(s3-s2)*n;
    }
}
public static class UnityEngine_Vector3 {
    // turns from one direction to the other while the length changes evenly
    public static void Slerp_Injected(ref Vector3 a,ref Vector3 b,float t,out Vector3 r){
        t=Math.Clamp(t,0f,1f);float m=a.magnitude,n=b.magnitude;if(m<1e-5f||n<1e-5f){r=a+(b-a)*t;return;}
        float d=Vector3.Dot(a,b)/(m*n),l=m+(n-m)*t;if(d>1-1e-5f){r=a+(b-a)*t;return;}
        var u=a/m;var x=d<-1+1e-5f?Vector3.Cross(u,Math.Abs(u.x)<.7f?Vector3.right:Vector3.up):Vector3.Cross(a,b);x/=x.magnitude;
        double w=(d<-1+1e-5f?Math.PI:Math.Acos(d))*t;float c=(float)Math.Cos(w),s=(float)Math.Sin(w);r=(u*c+Vector3.Cross(x,u)*s+x*(Vector3.Dot(x,u)*(1-c)))*l;
    }
}
// The same numbers on every run, so that a result can be repeated.
public static class UnityEngine_Random {
    static System.Random r=new(1);
    public static void InitState(int seed)=>r=new System.Random(seed);
    public static float get_value()=>(float)r.NextDouble();
    public static float Range(float a,float b)=>a+(b-a)*(float)r.NextDouble();
    public static int RandomRangeInt(int a,int b)=>b>a?r.Next(a,b):a;
    static Vector3 Inside(){for(;;){var v=new Vector3(get_value()*2-1,get_value()*2-1,get_value()*2-1);float m=v.sqrMagnitude;if(m<=1&&m>1e-6f)return v;}}
    public static void GetRandomUnitCircle(out Vector2 v){for(;;){v=new Vector2(get_value()*2-1,get_value()*2-1);if(v.sqrMagnitude<=1)return;}}
    public static void get_insideUnitSphere_Injected(out Vector3 v)=>v=Inside();
    public static void get_onUnitSphere_Injected(out Vector3 v)=>v=Inside().normalized;
    public static void get_rotation_Injected(out Quaternion q){var a=Inside().normalized;float w=(float)(r.NextDouble()*Math.PI),s=(float)Math.Sin(w);q=new Quaternion(a.x*s,a.y*s,a.z*s,(float)Math.Cos(w));}
}
