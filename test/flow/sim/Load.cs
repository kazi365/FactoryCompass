// Local test tool: fills the game's own item, recipe and building tables from the exported data.
using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Reflection;using System.Runtime.CompilerServices;using System.Text.Json;using UnityEngine;
public static class Load {
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    public static T Raw<T>() where T:class{var o=(T)RuntimeHelpers.GetUninitializedObject(typeof(T));if(o is UnityEngine.Object u)Host.Register(u);return o;}
    public static JsonElement Json(string f)=>JsonDocument.Parse(File.ReadAllBytes(f).AsSpan().StartsWith(new byte[]{0xEF,0xBB,0xBF})?File.ReadAllBytes(f).AsMemory(3):File.ReadAllBytes(f)).RootElement;
    static float N(JsonElement e,int i)=>e[i].GetSingle();
    public static object To(JsonElement e,Type t){
        if(e.ValueKind==JsonValueKind.Null)return t.IsArray?Array.CreateInstance(t.GetElementType(),0):null;
        if(t.IsEnum)return e.ValueKind==JsonValueKind.String?Enum.Parse(t,e.GetString()):Enum.ToObject(t,e.GetInt64());
        if(t==typeof(string))return e.ValueKind==JsonValueKind.String?e.GetString():e.ToString();
        if(t==typeof(bool))return e.ValueKind==JsonValueKind.True||e.ValueKind==JsonValueKind.Number&&e.GetDouble()!=0;
        if(t==typeof(int))return (int)e.GetDouble();if(t==typeof(uint))return (uint)e.GetDouble();if(t==typeof(short))return (short)e.GetDouble();if(t==typeof(byte))return (byte)e.GetDouble();
        if(t==typeof(long))return (long)e.GetDouble();if(t==typeof(float))return e.GetSingle();if(t==typeof(double))return e.GetDouble();
        if(t==typeof(Vector3))return new Vector3(N(e,0),N(e,1),N(e,2));if(t==typeof(Vector2))return new Vector2(N(e,0),N(e,1));if(t==typeof(Vector4))return new Vector4(N(e,0),N(e,1),N(e,2),N(e,3));
        if(t==typeof(Quaternion))return new Quaternion(N(e,0),N(e,1),N(e,2),N(e,3));
        if(t==typeof(Pose))return new Pose((Vector3)To(e.GetProperty("pos"),typeof(Vector3)),(Quaternion)To(e.GetProperty("q"),typeof(Quaternion)));
        if(t.IsArray){var x=t.GetElementType();var a=Array.CreateInstance(x,e.GetArrayLength());int i=0;foreach(var v in e.EnumerateArray())a.SetValue(To(v,x),i++);return a;}
        if(e.ValueKind==JsonValueKind.Object){object o=Activator.CreateInstance(t);foreach(var p in e.EnumerateObject()){var f=t.GetField(p.Name,All);if(f!=null)f.SetValue(o,To(p.Value,f.FieldType));}return o;}
        throw new Exception("cannot read "+t+" from "+e.ValueKind);
    }
    public static List<string> Odd=new();
    static void Fill(object o,JsonElement row,params string[] skip){
        foreach(var p in row.EnumerateObject()){
            if(skip.Contains(p.Name)||p.Name=="dragBuildGridDistOverride")continue;var f=o.GetType().GetField(p.Name,All);if(f==null)continue;
            try{f.SetValue(o,To(p.Value,f.FieldType));}catch(Exception x){Odd.Add(o.GetType().Name+"."+p.Name+" "+x.Message);}
        }
    }
    static S Set<S,P>(P[] all) where S:ProtoSet<P> where P:Proto,new() {
        var s=Raw<S>();s.dataArray=all;s.dataIndices=new Dictionary<int,int>();for(int i=0;i<all.Length;i++)s.dataIndices[all[i].ID]=i;return s;
    }
    // The game keeps a table of which parts of the globe lie near a point. Same use, own table: 400 even patches,
    // and for each cell of 5.4 m the patches that may hold something near, nearest first.
    static void Buckets(){
        const int n=400;const float cell=5.4f;var c=new Vector3[n];for(int i=0;i<n;i++){double y=1-2*(i+.5)/n,r=Math.Sqrt(1-y*y),a=i*Math.PI*(3-Math.Sqrt(5));c[i]=new Vector3((float)(Math.Cos(a)*r),(float)y,(float)(Math.Sin(a)*r))*200f;}
        var map=new HashSystem.Cell[32000000];var shell=new List<int>();var own=new int[1000000];var far=new float[n];
        Vector3 At(int k)=>new Vector3((k%100+.5f)*cell-270,(k/100%100+.5f)*cell-270,(k/10000+.5f)*cell-270);
        for(int k=0;k<1000000;k++){float r=At(k).magnitude;if(r>185&&r<262)shell.Add(k);}
        System.Threading.Tasks.Parallel.ForEach(shell,k=>{var p=At(k);float best=1e9f;for(int i=0;i<n;i++){float d=(p-c[i]).sqrMagnitude;if(d<best){best=d;own[k]=i;}}});
        foreach(int k in shell)far[own[k]]=Math.Max(far[own[k]],(At(k)-c[own[k]]).magnitude);
        System.Threading.Tasks.Parallel.ForEach(shell,k=>{var p=At(k);Span<(float,int)> l=stackalloc (float,int)[32];int m=0; // the 32 nearest, in order
            for(int i=0;i<n;i++){float d=(p-c[i]).magnitude-far[i]-cell*1.8f;if(i==own[k])d=-1;if(!(d<200)||m==32&&d>=l[31].Item1)continue;int j=m<32?m++:31;while(j>0&&l[j-1].Item1>d){l[j]=l[j-1];j--;}l[j]=(d,i);}
            for(int j=0;j<32;j++){ref var e=ref map[k*32+j];if(j<m){e.bucketIndex=(short)l[j].Item2;e.dist=(short)(Math.Max(0,l[j].Item1)*100);}else e.dist=short.MaxValue;}});
        HashSystem.bucketCount=n;HashSystem.cellSize=cell;HashSystem.bucketMap=map;
    }
    public static GameFiles Files;
    static void Try(string n,Action a){try{a();}catch(Exception x){Odd.Add(n+": "+x.GetType().Name+" "+x.Message+(Environment.GetEnvironmentVariable("SIM_TRACE")=="1"?"\n"+x.StackTrace:""));}}
    /// <summary>Everything from the game's own data files, prepared by the game's own code in the order it uses at start.</summary>
    static void FromGame(){
        // most ruins are drawn only and stay unread, about which the game would complain
        Host.Loader=Files.Give;Host.Quiet=true;var c=Raw<Configs>();World.Put(typeof(Configs),"instance",c);
        T Set<T>(string n) where T:ScriptableObject{T v=null;Try(n+" config",()=>v=Resources.Load<T>("configs/"+n+" config"));return v;}
        c.m_global=Set<GlobalConfig>("global");c.m_factory=Set<FactoryConfig>("factory");c.m_gpgpu=Set<GPGPUConfig>("gpgpu");c.m_builtin=Set<BuiltinConfig>("builtin");
        c.m_freeMode=Set<ModeConfig>("free mode");c.m_combat=Set<CombatConfig>("combat");c.m_environment=Set<EnvironmentConfig>("environment");
        ThemeProto.themeIds=LDB.themes.dataArray.Select(t=>t.ID).ToArray();
        foreach(var m in LDB.models.dataArray)Try("model "+m.ID,m.Preload);
        foreach(var v in LDB.veges.dataArray)Try("plant "+v.ID,v.Preload);
        foreach(var v in LDB.veins.dataArray)Try("vein "+v.ID,v.Preload);
        ItemProto.itemProtoById=new ItemProto[12000];int n=0;
        foreach(var i in LDB.items.dataArray)Try("item "+i.ID,()=>i.Preload(n++));
        foreach(var e in LDB.enemies.dataArray)Try("enemy "+e.ID,e.Preload);
        foreach(var f in LDB.fleets.dataArray)Try("fleet "+f.ID,f.Preload);
        n=0;foreach(var r in LDB.recipes.dataArray)Try("recipe "+r.ID,()=>r.Preload(n++));
        foreach(var t in LDB.techs.dataArray)Try("tech "+t.ID,t.Preload);
        Try("chance",RandomTable.Init);Try("space prefabs",SpaceSector.InitPrefabDescArray);Try("ground",PlanetModelingManager.PrepareWorks);Try("drops",ItemProto.InitEnemyDropTables);Try("constructable",ItemProto.InitConstructableItems);Try("fighters",ItemProto.InitFighterIndices);
        Odd.AddRange(Files.Odd);Host.Quiet=false;
    }
    static bool ready;
    /// <summary>Once per program: the tables never change.</summary>
    public static void Protos(string d){
        if(ready)return;ready=true;Buckets();Files=GameFiles.In(Environment.GetEnvironmentVariable("SIM_GAME")??"");
        if(Files!=null)FromGame();else FromExport(d);
        Try("fuel",ItemProto.InitFuelNeeds);Try("catalyst",ItemProto.InitCatalystNeeds);Try("catalyst2",ItemProto.InitCatalystAbilityById);Try("turret",ItemProto.InitTurretNeeds);Try("fluids",ItemProto.InitFluids);Try("turrets",ItemProto.InitTurrets);
        Try("ids",ItemProto.InitItemIds);Try("indices",ItemProto.InitItemIndices);Try("power",ItemProto.InitPowerFacilityIndices);Try("mask",ItemProto.InitProductionMask);
        Try("maxmodel",ModelProto.InitMaxModelIndex);Try("modelidx",ModelProto.InitModelIndices);Try("modelorder",ModelProto.InitModelOrders);
        Try("recipes",RecipeProto.InitRecipeItems);Try("fraction",RecipeProto.InitFractionatorNeeds);Try("prefabs",PlanetFactory.InitPrefabDescArray);
    }
    static void FromExport(string d){
        var desc=new Dictionary<int,PrefabDesc>();
        PrefabDesc At(int m){
            if(desc.TryGetValue(m,out var p))return p;p=Raw<PrefabDesc>();p.modelIndex=m;
            foreach(var f in typeof(PrefabDesc).GetFields(All))if(f.FieldType.IsArray&&f.GetValue(p)==null)f.SetValue(p,Array.CreateInstance(f.FieldType.GetElementType(),0));
            p.hasObject=true;desc[m]=p;return p;
        }
        void Rows(JsonElement rows){foreach(var r in rows.EnumerateArray()){int m=r.TryGetProperty("modelIndex",out var x)?x.GetInt32():r.TryGetProperty("id",out x)?x.GetInt32():0;if(m>0)Fill(At(m),r,"modelIndex","itemIds","names","id");}}
        foreach(var n in new[]{"Models","Buildings","Details","Production","Logistics","Power","Ports","Colliders"})Rows(Json(d+"/"+n+".json"));
        Rows(Json(d+"/Belts.json").GetProperty("belts"));Rows(Json(d+"/Sorters.json").GetProperty("sorters"));
        var models=new List<ModelProto>();
        foreach(var q in desc){var m=Raw<ModelProto>();m.ID=q.Key;m.Name=m.name="";m.prefabDesc=q.Value;models.Add(m);}
        var ms=Set<ModelProtoSet,ModelProto>(models.ToArray());ms.modelArray=new ModelProto[1024];foreach(var m in models)ms.modelArray[m.ID]=m;LDB._models=ms;
        var items=new List<ItemProto>();
        foreach(var r in Json(d+"/Items.json").EnumerateArray()){
            var p=new ItemProto();Fill(p,r,"id","name");p.ID=r.GetProperty("id").GetInt32();p.name=p.Name=r.GetProperty("name").GetString();
            p.recipes=new();p.handcrafts=new();p.makes=new();p.index=items.Count;
            p.prefabDesc=desc.TryGetValue(p.ModelIndex,out var q)?q:At(1000);items.Add(p);
        }
        LDB._items=Set<ItemProtoSet,ItemProto>(items.ToArray());
        ItemProto.itemProtoById=new ItemProto[12000];foreach(var p in items)ItemProto.itemProtoById[p.ID]=p;
        var recipes=new List<RecipeProto>();
        foreach(var r in Json(d+"/Recipes.json").EnumerateArray()){var p=new RecipeProto();Fill(p,r,"id","name");p.ID=r.GetProperty("id").GetInt32();p.name=p.Name=r.GetProperty("name").GetString();p.index=recipes.Count;recipes.Add(p);}
        LDB._recipes=Set<RecipeProtoSet,RecipeProto>(recipes.ToArray());
        foreach(var r in recipes){foreach(int i in r.Results){var p=LDB.items.Select(i);if(p==null){Odd.Add("recipe "+r.ID+" makes unknown "+i);continue;}p.recipes.Add(r);p.maincraft??=r;}foreach(int i in r.Items)LDB.items.Select(i)?.makes.Add(r);}
        LDB._techs=Set<TechProtoSet,TechProto>(new TechProto[0]);LDB._themes=Set<ThemeProtoSet,ThemeProto>(new ThemeProto[0]);LDB._veins=Set<VeinProtoSet,VeinProto>(new VeinProto[0]);LDB._signals=Set<SignalProtoSet,SignalProto>(new SignalProto[0]);
    }
}
