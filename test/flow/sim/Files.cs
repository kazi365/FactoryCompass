// Local test tool: reads tables and settings straight from the game's own data files, so nobody has to export them.
// A release build stores no field names. The layout of a script's data follows from its class and Unity's serialization rules.
using System;using System.Collections;using System.Collections.Generic;using System.IO;using System.IO.MemoryMappedFiles;using System.Linq;using System.Reflection;using System.Text;using UnityEngine;

public sealed unsafe class UnityFile {
    public readonly string Name,Unity;public readonly List<string> Others=new();
    public readonly Dictionary<long,(long start,int size,int kind)> Objects=new();
    readonly byte* at;readonly long length;
    public UnityFile(string path){
        Name=Path.GetFileName(path);length=new FileInfo(path).Length;
        var map=MemoryMappedFile.CreateFromFile(path,FileMode.Open,null,0,MemoryMappedFileAccess.Read);byte* p=null;map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read).SafeMemoryMappedViewHandle.AcquirePointer(ref p);at=p;
        var r=new Reader(this,8){Big=true};int version=r.Int();
        if(version!=22)throw new Exception(Name+": file format "+version+", this tool knows 22");
        r.P=16;r.Big=r.Byte()!=0;bool big=r.Big;r.P=32;r.Big=true;long data=r.Long();r.P=48;r.Big=big;
        Unity=r.Zero();r.Int();if(r.Byte()!=0)throw new Exception(Name+": unexpected type trees");
        var kinds=new int[r.Int()];
        for(int i=0;i<kinds.Length;i++){kinds[i]=r.Int();r.P+=3;r.P+=kinds[i]==114?32:16;}
        for(int n=r.Int();n>0;n--){r.Align();long id=r.Long(),start=r.Long();int size=r.Int();Objects[id]=(data+start,size,kinds[r.Int()]);}
        for(int n=r.Int();n>0;n--){r.Int();r.Align();r.Long();}
        for(int n=r.Int();n>0;n--){r.Zero();r.P+=20;Others.Add(Path.GetFileName(r.Zero()));}
    }
    public Reader Open(long id)=>new(this,Objects[id].start);

    public sealed class Reader {
        readonly UnityFile f;public long P;public bool Big;
        public Reader(UnityFile f,long p){this.f=f;P=p;}
        public void Align()=>P=P+3&~3L;
        byte* Take(int n){if(P<0||P+n>f.length)throw new Exception(f.Name+": read past the end");var q=f.at+P;P+=n;return q;}
        ulong Raw(int n){var q=Take(n);ulong v=0;for(int i=0;i<n;i++)v|=(ulong)q[Big?n-1-i:i]<<8*i;return v;}
        public byte Byte()=>(byte)Raw(1);public short Short()=>(short)Raw(2);public int Int()=>(int)Raw(4);public long Long()=>(long)Raw(8);
        public float Float()=>BitConverter.Int32BitsToSingle(Int());public double Double()=>BitConverter.Int64BitsToDouble(Long());
        public string Zero(){long s=P;while(Byte()!=0);return Encoding.UTF8.GetString(f.at+s,(int)(P-s-1));}
        public int Count(){int n=Int();if(n<0||n>f.length)throw new Exception(f.Name+": impossible length "+n+" at "+(P-4));return n;}
        public string Text(){int n=Count();var s=Encoding.UTF8.GetString(Take(n),n);Align();return s;}
        public byte[] Bytes(){int n=Count();return new ReadOnlySpan<byte>(Take(n),n).ToArray();}
        public (int file,long id) Link()=>(Int(),Long());
    }
}

public sealed partial class GameFiles {
    readonly string folder;readonly Dictionary<string,UnityFile> open=new();
    readonly Dictionary<string,List<(string file,long id)>> paths=new();
    readonly Dictionary<(string,long),object> made=new();readonly Dictionary<(string,long),Type> scripts=new();
    static readonly string[] Need={"globalgamemanagers","globalgamemanagers.assets","level0","resources.assets","sharedassets0.assets"};
    /// <summary>The files of the installed game, or null where only its program files were copied.</summary>
    public static GameFiles In(string folder)=>Need.All(n=>File.Exists(Path.Combine(folder,n)))?new GameFiles(folder):null;
    GameFiles(string folder){
        this.folder=folder;original??=System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(new System.Reflection.PortableExecutable.PEReader(new MemoryStream(File.ReadAllBytes(Path.Combine(folder,"Managed/Assembly-CSharp.dll")))));
        var f=Get(Need[0]);var r=f.Open(f.Objects.First(o=>o.Value.kind==147).Key); // ResourceManager
        for(int n=r.Count();n>0;n--){var k=r.Text();var to=Follow(f,r.Link());if(!paths.TryGetValue(k,out var l))paths[k]=l=new();l.Add(to);}
    }
    public string Unity=>Get(Need[0]).Unity;public IEnumerable<string> Paths=>paths.Keys;
    public UnityFile Get(string name){if(!open.TryGetValue(name,out var f))open[name]=f=new UnityFile(Path.Combine(folder,name));return f;}
    static (string,long) Follow(UnityFile f,(int file,long id) to)=>to.id==0?(null,0):(to.file==0?f.Name:f.Others[to.file-1],to.id);

    Type Script((string file,long id) to){
        if(to.file==null)return null;if(scripts.TryGetValue(to,out var t))return t;
        var r=Get(to.file).Open(to.id);r.Text();r.P+=20;string name=r.Text(),space=r.Text(),dll=r.Text();
        if(dll.StartsWith("Assembly-CSharp"))t=typeof(GameMain).Assembly.GetType(space==""?name:space+"."+name);
        return scripts[to]=t;
    }
    object Read((string file,long id) to){
        if(to.file==null||!File.Exists(Path.Combine(folder,to.file)))return null;if(made.TryGetValue(to,out var o))return o;
        var f=Get(to.file);var e=f.Objects[to.id];if(e.kind!=114)return null;
        var r=f.Open(to.id);r.P+=16;var t=Script(Follow(f,r.Link()));if(t==null)return null;string name=r.Text();
        made[to]=o=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);if(o is UnityEngine.Object u)Host.Register(u);
        try{Fill(f,r,o,t,0);}catch(Exception x){throw new Exception($"{t.Name} \"{name}\": {x.Message}",x);}
        long rest=e.start+e.size-r.P;if(rest is <0 or >3)throw new Exception($"{t.Name} \"{name}\": {rest} bytes left over, its fields do not match this version of the game");
        (o as ISerializationCallbackReceiver)?.OnAfterDeserialize();return o;
    }

    // The program the simulator runs has every member made public. Only the original one tells which fields are saved.
    static System.Reflection.Metadata.MetadataReader original;
    static bool Public(FieldInfo x)=>(original.GetFieldDefinition(System.Reflection.Metadata.Ecma335.MetadataTokens.FieldDefinitionHandle(x.MetadataToken&0xFFFFFF)).Attributes&FieldAttributes.FieldAccessMask)==FieldAttributes.Public;
    static readonly Dictionary<Type,FieldInfo[]> layout=new();
    static FieldInfo[] Fields(Type t){
        if(layout.TryGetValue(t,out var l))return l;var all=new List<FieldInfo>();
        for(var b=t;b!=null&&b!=typeof(object)&&b!=typeof(ValueType)&&b!=typeof(MonoBehaviour)&&b!=typeof(ScriptableObject);b=b.BaseType)
            all.InsertRange(0,b.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly).OrderBy(x=>x.MetadataToken)
                .Where(x=>!x.IsInitOnly&&!x.IsNotSerialized&&((x.Module==typeof(GameMain).Module?Public(x):x.IsPublic)||x.IsDefined(typeof(SerializeField)))&&Kept(x.FieldType,true)));
        return layout[t]=all.ToArray();
    }
    static Type Item(Type t)=>t.IsArray?t.GetArrayRank()==1?t.GetElementType():null:t.IsGenericType&&t.GetGenericTypeDefinition()==typeof(List<>)?t.GetGenericArguments()[0]:null;
    static bool Kept(Type t,bool list){
        if(t.IsPrimitive)return t!=typeof(IntPtr)&&t!=typeof(UIntPtr);if(t==typeof(string)||t.IsEnum||typeof(UnityEngine.Object).IsAssignableFrom(t))return true;
        var e=Item(t);if(e!=null)return list&&Kept(e,false);
        if(t.IsArray||t.IsAbstract||t.IsInterface||typeof(Delegate).IsAssignableFrom(t))return false;
        if(t.Namespace=="UnityEngine")return Plain.ContainsKey(t)||t==typeof(AnimationCurve)||t==typeof(Gradient);
        return t.IsSerializable&&t.Assembly!=typeof(object).Assembly&&!(t.Namespace??"").StartsWith("System");
    }
    // number of 4-byte values
    static readonly Dictionary<Type,int> Plain=new(){[typeof(Vector2)]=2,[typeof(Vector3)]=3,[typeof(Vector4)]=4,[typeof(Quaternion)]=4,[typeof(Color)]=4,[typeof(Color32)]=1,[typeof(Rect)]=4,[typeof(Bounds)]=6,[typeof(Matrix4x4)]=16,[typeof(LayerMask)]=1,[typeof(Vector2Int)]=2,[typeof(Vector3Int)]=3};

    object Fill(UnityFile f,UnityFile.Reader r,object o,Type t,int depth){
        foreach(var x in Fields(t))try{x.SetValue(o,Value(f,r,x.FieldType,true,depth));}catch(Exception e)when(depth==0){throw new Exception(x.Name+": "+e.Message,e);}
        return o;
    }
    object Value(UnityFile f,UnityFile.Reader r,Type t,bool align,int depth){
        if(depth>10)return null;if(t.IsEnum)return Enum.ToObject(t,Value(f,r,Enum.GetUnderlyingType(t),align,depth));
        if(t==typeof(int))return r.Int();if(t==typeof(uint))return (uint)r.Int();if(t==typeof(float))return r.Float();if(t==typeof(double))return r.Double();if(t==typeof(long))return r.Long();if(t==typeof(ulong))return (ulong)r.Long();
        if(t==typeof(string))return r.Text();
        object v=t==typeof(bool)?r.Byte()!=0:t==typeof(byte)?r.Byte():t==typeof(sbyte)?(sbyte)r.Byte():t==typeof(short)?r.Short():t==typeof(ushort)?(ushort)r.Short():t==typeof(char)?(object)(char)r.Short():null;
        if(v!=null){if(align)r.Align();return v;}
        if(typeof(UnityEngine.Object).IsAssignableFrom(t)){
            var to=Follow(f,r.Link());if(to.Item1==null)return null;if(tree.TryGetValue(to,out var part)||parts.TryGetValue(to,out part)||(t.Name.EndsWith("Desc")||t==typeof(BuildPreviewModel))&&typeof(MonoBehaviour).IsAssignableFrom(t)&&(part=Elsewhere(to))!=null)return t.IsInstanceOfType(part)?part:null;
            return typeof(ScriptableObject).IsAssignableFrom(t)?Read(to):typeof(Mesh).IsAssignableFrom(t)?Extent(to):t==typeof(TextAsset)?Words(to):t==typeof(Material)||t==typeof(ComputeShader)||t==typeof(Shader)?Blank(to,t):null;
        }
        var e=Item(t);
        if(e!=null){
            int n=r.Count();var a=Array.CreateInstance(e,n);for(int i=0;i<n;i++)a.SetValue(Value(f,r,e,!e.IsPrimitive&&!e.IsEnum,depth+1),i);r.Align();
            if(t.IsArray)return a;var l=(IList)Activator.CreateInstance(t);foreach(var i in a)l.Add(i);return l;
        }
        if(t==typeof(AnimationCurve)){
            var k=new Keyframe[r.Count()];for(int i=0;i<k.Length;i++){k[i]=new Keyframe(r.Float(),r.Float(),r.Float(),r.Float());k[i].weightedMode=(WeightedMode)r.Int();k[i].inWeight=r.Float();k[i].outWeight=r.Float();}
            r.P+=12;return new AnimationCurve(k);
        }
        if(t==typeof(Gradient)){r.P+=8*16+32+4;return null;}
        if(Plain.TryGetValue(t,out int size)){var b=new byte[size*4];for(int i=0;i<b.Length;i++)b[i]=r.Byte();return System.Runtime.InteropServices.Marshal.PtrToStructure(System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(b,0),t);}
        return Fill(f,r,t.IsValueType||t.GetConstructor(Type.EmptyTypes)!=null?Activator.CreateInstance(t):System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t),t,depth+1);
    }
}
