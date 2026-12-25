// Local test tool. Answers the questions "what does this box, ball or capsule touch" over the boxes a test has put up.
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>A point in double precision: near misses of a tenth of a millimetre decide whether a building may stand.</summary>
public struct Dot {
    public double X,Y,Z;public Dot(double x,double y,double z){X=x;Y=y;Z=z;}
    public static implicit operator Dot(Vector3 v)=>new(v.x,v.y,v.z);
    public static Dot operator+(Dot a,Dot b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
    public static Dot operator-(Dot a,Dot b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    public static Dot operator*(Dot a,double k)=>new(a.X*k,a.Y*k,a.Z*k);
    public static double operator*(Dot a,Dot b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    public Dot Cross(Dot b)=>new(Y*b.Z-Z*b.Y,Z*b.X-X*b.Z,X*b.Y-Y*b.X);
    public double Length=>Math.Sqrt(X*X+Y*Y+Z*Z);
}
/// <summary>A turned box.</summary>
public struct Block {
    public Dot C,U,V,W;public double A,B,H; // centre, own axes, half sizes along them
    public Block(Vector3 at,Quaternion q,Vector3 half){C=at;U=q*Vector3.right;V=q*Vector3.up;W=q*Vector3.forward;A=half.x;B=half.y;H=half.z;}
    public double Reach=>Math.Sqrt(A*A+B*B+H*H);
    double Half(Dot n)=>A*Math.Abs(U*n)+B*Math.Abs(V*n)+H*Math.Abs(W*n);
    /// <summary>How deep two boxes sink into each other along the way that parts them soonest, below zero when a gap is left.</summary>
    public double Depth(in Block o){
        double least=double.MaxValue;var d=o.C-C;
        if(!Along(U,o,d,ref least)||!Along(V,o,d,ref least)||!Along(W,o,d,ref least)||!Along(o.U,o,d,ref least)||!Along(o.V,o,d,ref least)||!Along(o.W,o,d,ref least))return least;
        for(int i=0;i<9;i++){
            var n=(i/3==0?U:i/3==1?V:W).Cross(i%3==0?o.U:i%3==1?o.V:o.W);double l=n.Length;
            if(l>1e-6&&!Along(n*(1/l),o,d,ref least))return least;
        }
        return least;
    }
    bool Along(Dot n,in Block o,Dot d,ref double least){double s=Half(n)+o.Half(n)-Math.Abs(d*n);if(s<least)least=s;return least>=0;}
    /// <summary>Distance of a point from the box, zero inside.</summary>
    public double Away(Dot p){
        var d=p-C;double x=Math.Max(0,Math.Abs(d*U)-A),y=Math.Max(0,Math.Abs(d*V)-B),z=Math.Max(0,Math.Abs(d*W)-H);
        return Math.Sqrt(x*x+y*y+z*z);
    }
    /// <summary>Distance of a straight piece from the box. It falls and rises only once, so narrowing down finds the lowest place.</summary>
    public double Away(Dot p,Dot q){
        double a=0,b=1;for(int i=0;i<48;i++){double m=a+(b-a)/3,n=b-(b-a)/3;if(Away(p+(q-p)*m)<Away(p+(q-p)*n))b=n;else a=m;}
        return Away(p+(q-p)*((a+b)/2));
    }
}
/// <summary>The boxes that can be touched. Empty unless a test fills it, and then nothing is ever hit.</summary>
public static class Crowd {
    struct One { public Block Box;public double Reach;public Collider Of;public int Layer; }
    const double Side=4;
    static readonly List<One> all=new();static readonly Dictionary<(int,int,int),List<int>> cells=new();static int[] seen=new int[0];static int turn;
    /// <summary>Level ground at this distance from the centre of the planet, zero for none.</summary>
    public static double Ground;
    public static void Clear(){all.Clear();cells.Clear();}
    static int At(double v)=>(int)Math.Floor(v/Side);
    public static void Add(Collider c,int layer,Vector3 at,Quaternion q,Vector3 half){
        var o=new One{Box=new Block(at,q,half),Of=c,Layer=layer};double r=o.Reach=o.Box.Reach;int n=all.Count;all.Add(o);
        for(int x=At(at.x-r);x<=At(at.x+r);x++)for(int y=At(at.y-r);y<=At(at.y+r);y++)for(int z=At(at.z-r);z<=At(at.z+r);z++){
            if(!cells.TryGetValue((x,y,z),out var l))cells[(x,y,z)]=l=new();l.Add(n);}
    }
    /// <summary>Puts what is hit into `to` and returns how many. `depth` is below zero for a miss.</summary>
    public static int Ask(Dot at,double r,int mask,Collider[] to,Func<Block,double> depth,Action<Collider,double> met=null){
        if(seen.Length<all.Count)seen=new int[all.Count*2];turn++;int n=0;
        for(int x=At(at.X-r);x<=At(at.X+r);x++)for(int y=At(at.Y-r);y<=At(at.Y+r);y++)for(int z=At(at.Z-r);z<=At(at.Z+r);z++){
            if(!cells.TryGetValue((x,y,z),out var l))continue;
            foreach(int i in l){
                if(seen[i]==turn)continue;seen[i]=turn;var o=all[i];if((mask>>o.Layer&1)==0||(o.Box.C-at).Length>r+o.Reach)continue;
                double d=depth(o.Box);if(d<0)continue;met?.Invoke(o.Of,d);if(n<to.Length)to[n++]=o.Of;
            }
        }
        return n;
    }
}
public static class UnityEngine_PhysicsScene {
    public static int OverlapBoxNonAlloc_Internal_Injected(ref PhysicsScene s,ref Vector3 at,ref Vector3 half,Collider[] to,ref Quaternion q,int mask,QueryTriggerInteraction t){
        var b=new Block(at,q,half);return Crowd.Ask(b.C,b.Reach,mask,to,o=>b.Depth(o));}
    public static int OverlapSphereNonAlloc_Internal_Injected(ref PhysicsScene s,ref Vector3 at,float r,Collider[] to,int mask,QueryTriggerInteraction t){
        Dot p=at;return Crowd.Ask(p,r,mask,to,o=>r-o.Away(p));}
    public static int OverlapCapsuleNonAlloc_Internal_Injected(ref PhysicsScene s,ref Vector3 from,ref Vector3 end,float r,Collider[] to,int mask,QueryTriggerInteraction t){
        Dot p=from,q=end,mid=(p+q)*.5;double half=(p-q).Length/2; // the middle settles most of them
        return Crowd.Ask(mid,half+r,mask,to,o=>{double d=o.Away(mid);return d<=r||d>half+r?r-d:r-o.Away(p,q);});}
    // level ground (layers 9 and 13) and nothing else, no water either
    public static bool Internal_Raycast_Injected(ref PhysicsScene s,ref Ray ray,float far,ref RaycastHit hit,int mask,QueryTriggerInteraction t){
        if(Crowd.Ground<=0||(mask&(1<<9|1<<13))==0)return false;
        Dot p=ray.origin,w=ray.direction;double b=p*w,c=p*p-Crowd.Ground*Crowd.Ground,k=b*b-c;if(k<0)return false;
        double d=-b-Math.Sqrt(k);if(d<0||d>far)return false;var at=p+w*d;
        hit.m_Distance=(float)d;hit.m_Point=new Vector3((float)at.X,(float)at.Y,(float)at.Z);hit.m_Normal=hit.m_Point.normalized;return true;
    }
}
