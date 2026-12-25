// Local test tool: builds a prefab from the game's data files, so that the game's own code can read sizes, ports and settings from it.
using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Runtime.CompilerServices;using UnityEngine;

public sealed partial class GameFiles {
    /// <summary>Stands in for Resources.Load. Pictures, sounds and materials are left out.</summary>
    public UnityEngine.Object Give(string path,Type t){
        if(!paths.TryGetValue(path.ToLowerInvariant(),out var l))return null;
        foreach(var to in l){
            if(to.file==null||!File.Exists(Path.Combine(folder,to.file)))continue;int kind=Get(to.file).Objects[to.id].kind;
            if(kind==1&&t.IsAssignableFrom(typeof(GameObject)))return Prefab(to);
            if(kind==49&&t.IsAssignableFrom(typeof(TextAsset)))return Words(to);
            if(kind==114&&(t==typeof(UnityEngine.Object)||typeof(ScriptableObject).IsAssignableFrom(t))&&Read(to) is UnityEngine.Object o&&t.IsInstanceOfType(o))return o;
        }
        return null;
    }
    public readonly List<string> Odd=new();
    readonly Dictionary<(string,long),GameObject> prefabs=new();readonly Dictionary<(string,long),Mesh> meshes=new();
    // the objects of the prefab being built, for the links between its parts
    Dictionary<(string,long),UnityEngine.Object> tree=new();
    readonly Dictionary<(string,long),UnityEngine.Object> parts=new();
    // meshes and animations that only matter for drawing
    static readonly HashSet<string> Drawn=new(){"LODModelDesc","AnimDesc","AudioDesc"};

    GameObject Prefab((string file,long id) to){
        if(prefabs.TryGetValue(to,out var made))return made;
        var outer=tree;tree=new();var scripts=new List<(Component part,long id)>();var f=Get(to.file);
        try{
            var root=prefabs[to]=Grow(f,to.id,null,scripts);foreach(var x in tree)parts[x.Key]=x.Value;
            foreach(var x in scripts){var r=f.Open(x.id);r.P+=28;r.Text();var t=x.part.GetType();
                try{Fill(f,r,x.part,t,0);var e=f.Objects[x.id];long rest=e.start+e.size-r.P;if(rest is <0 or >3)throw new Exception(rest+" bytes left over");}
                catch(Exception e){Odd.Add(t.Name+" on "+root.name+": "+e.Message);}}
            return root;
        }finally{tree=outer;}
    }
    // A part of another prefab, as the dark fog's core names the relays it builds.
    UnityEngine.Object Elsewhere((string file,long id) to){
        if(!File.Exists(Path.Combine(folder,to.file)))return null;var f=Get(to.file);long top=f.Open(to.id).Link().id;
        while(true){var r=f.Open(top);r.Count();r=f.Open(r.Link().id);r.P+=52;for(int k=r.Count();k>0;k--)r.Link();long up=r.Link().id;if(up==0)break;top=f.Open(up).Link().id;}
        Prefab((to.file,top));return parts.TryGetValue(to,out var o)?o:null;
    }
    GameObject Grow(UnityFile f,long id,Node parent,List<(Component,long)> scripts){
        var r=f.Open(id);var parts=new (int file,long id)[r.Count()];for(int i=0;i<parts.Length;i++)parts[i]=r.Link();
        int layer=r.Int();var go=new GameObject(r.Text());r.Short();var n=Host.N(go);n.Active=r.Byte()!=0;n.Solid=true;n.Layer=layer;tree[(f.Name,id)]=go;
        if(parent!=null){n.Parent=parent;parent.Kids.Add(n);}
        var below=new List<long>();
        foreach(var p in parts){
            if(p.file!=0)continue;int kind=f.Objects[p.id].kind;r=f.Open(p.id);r.P+=12;Component c=null;
            if(kind==4||kind==224){
                n.Rot=new Quaternion(r.Float(),r.Float(),r.Float(),r.Float());n.Pos=new Vector2(r.Float(),r.Float());n.Z=r.Float();n.Scale=new Vector3(r.Float(),r.Float(),r.Float());
                for(int k=r.Count();k>0;k--)below.Add(r.Link().id);c=n.Tr;
            }else if(kind==33){c=Host.Attach(n,typeof(MeshFilter));Host.Of(c).Data=Extent(Follow(f,r.Link()));}
            else if(kind==23)c=Host.Attach(n,typeof(MeshRenderer));else if(kind==137)c=Host.Attach(n,typeof(SkinnedMeshRenderer));
            else if(kind is 64 or 65 or 135 or 136){
                var s=new Shape();r.P+=24;s.Trigger=r.Byte()!=0;r.Align();bool on=r.Byte()!=0;r.Align();Vector3 V()=>new(r.Float(),r.Float(),r.Float());
                if(kind==65){s.Size=V();s.Center=V();}else if(kind==135){s.Radius=r.Float();s.Center=V();}else if(kind==136){s.Radius=r.Float();s.Height=r.Float();s.Way=r.Int();s.Center=V();}
                else{r.P+=8;s.Mesh=Extent(Follow(f,r.Link()));}
                c=Host.Attach(n,kind==65?typeof(BoxCollider):kind==135?typeof(SphereCollider):kind==136?typeof(CapsuleCollider):typeof(MeshCollider));Host.Of(c).Data=s;Host.Of(c).Off=!on;
            }else if(kind==114){
                r.P+=4;var t=Script(Follow(f,r.Link()));if(t?.Name=="LODModelDesc"&&Drawable(r)){var top=n;while(top.Parent!=null)top=top.Parent;Modelled.Add(top.Go);}
                if(t==null||Drawn.Contains(t.Name)||!typeof(MonoBehaviour).IsAssignableFrom(t))continue;
                c=Host.Attach(n,t);scripts.Add((c,p.id));
            }
            if(c!=null)tree[(f.Name,p.id)]=c;
        }
        // children are named by their transforms, whose first link is the object itself
        foreach(long k in below)Grow(f,f.Open(k).Link().id,n,scripts);
        return go;
    }
    /// <summary>Buildings with a model of their own. Only these get a body while a blueprint is being pasted; belts are drawn in another way and have none.</summary>
    public readonly HashSet<GameObject> Modelled=new();
    // the same three lists the game asks for: meshes, distances and paths
    static bool Drawable(UnityFile.Reader r){r.Text();int a=r.Count();for(int i=0;i<a;i++)r.Link();int b=r.Count();r.P+=4*b;return a>0&&b>0&&r.Count()>0;}
    // something to hold on to where the game only passes it on to the graphics card
    readonly Dictionary<(string,long),UnityEngine.Object> blanks=new();
    UnityEngine.Object Blank((string,long) to,Type t){if(!blanks.TryGetValue(to,out var o)){blanks[to]=o=(UnityEngine.Object)RuntimeHelpers.GetUninitializedObject(t);Host.Register(o);}return o;}
    TextAsset Words((string file,long id) to){
        if(to.file==null||!File.Exists(Path.Combine(folder,to.file)))return null;
        var r=Get(to.file).Open(to.id);string n=r.Text();var a=(TextAsset)RuntimeHelpers.GetUninitializedObject(typeof(TextAsset));Host.Register(a,n,null,r.Bytes());return a;
    }
    // Only the extent of a mesh: the boxes of its parts together.
    Mesh Extent((string file,long id) to){
        if(to.file==null||!File.Exists(Path.Combine(folder,to.file)))return null;if(meshes.TryGetValue(to,out var m))return m;
        var r=Get(to.file).Open(to.id);string name=r.Text();var b=new Bounds();bool any=false;
        for(int n=r.Count();n>0;n--){r.P+=24;var c=new Vector3(r.Float(),r.Float(),r.Float());var e=new Vector3(r.Float(),r.Float(),r.Float());if(any)b.Encapsulate(new Bounds(c,e*2));else b=new Bounds(c,e*2);any=true;}
        m=(Mesh)RuntimeHelpers.GetUninitializedObject(typeof(Mesh));Host.Register(m,name,null,b);return meshes[to]=m;
    }
}
