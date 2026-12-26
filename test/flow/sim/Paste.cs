// The last look the game takes at a pasted sheet, BuildTool_BlueprintPaste.CheckBuildConditions, on level empty ground.
// The game's own code lays the sheet out, gives every part its body and decides. Only "which bodies touch" is ours, in engine/FakeTouch.cs.
using System;using System.Collections.Generic;using System.Linq;using UnityEngine;
public class Paste {
    readonly World w;readonly BuildTool_BlueprintPaste tool=new();readonly BuildModel model=new();readonly List<BuildPreviewModel> bodies=new();readonly int most;
    /// <summary>Parts whose bodies meet, by their place in the sheet, and how deep in metres.</summary>
    public readonly Dictionary<(int a,int b),double> Pairs=new();
    public Paste(World world){
        w=world;var p=w.F.planet;p.data.CalcVerts();p.physics=new PlanetPhysics(p);p.physics.Init();
        var build=Load.Raw<PlayerAction_Build>();build.history=w.D.history;build.nearcdLogic=p.physics.nearColliderLogic;build.planetAux=p.aux;build.model=model;build.factory=w.F;
        var hands=Load.Raw<PlayerController>();hands.actionBuild=build;var me=w.D.mainPlayer;me.controller=hands;me.planetData=p;
        w.D.history.bpReformLimit=int.MaxValue;w.F.defenseSystem.fieldGenerators??=new();w.F.defenseSystem.battleBases??=new();w.F.defenseSystem.turrets??=new();
        tool.player=me;tool.gameData=w.D;tool.controller=hands;tool.actionBuild=build;tool.planet=p;tool.factory=w.F;tool.dotsCursor=1;
        model.actionBuild=build;model.previewTransforms=new();model.previewMeshFilters=new();model.previewModels=bodies;
        most=Configs.builtin?.buildModelPrefab?.cols?.Length??5;VFInput.onGUI=true; // no cursor to change
    }
    // what the game makes from its prefab: one object with as many boxes as that has
    void Room(int count){
        while(bodies.Count<count){
            var o=new GameObject("Preview");var n=Host.N(o);n.Layer=18;n.Solid=true;var b=(BuildPreviewModel)Host.Attach(n,typeof(BuildPreviewModel));b.trans=n.Tr;b.mr=(MeshRenderer)Host.Attach(n,typeof(MeshRenderer));b.mf=(MeshFilter)Host.Attach(n,typeof(MeshFilter));
            b.cols=new BoxCollider[most];for(int i=0;i<most;i++){b.cols[i]=(BoxCollider)Host.Attach(n,typeof(BoxCollider));Host.Of(b.cols[i]).Data=new Shape();}
            bodies.Add(b);model.previewTransforms.Add(n.Tr);model.previewMeshFilters.Add(b.mf);
        }
    }
    /// <summary>What the sheet of the last look takes up, to hold it against another sheet.</summary>
    public class Ground {
        public readonly List<Block> Bodies=new();public readonly List<Dot> Belts=new(),Poles=new();public readonly List<(Dot at,bool far)> Towers=new();
        /// <summary>Whether two sheets can stand side by side: no bodies in each other, and the distances the game asks for in CheckBuildConditions:
        /// 3.5 m between poles, 15 m between towers, 29 m from an interstellar one. Belts are not bodies here, so they keep the width of a cell.</summary>
        public bool Clears(Ground o)=>!Poles.Any(p=>o.Poles.Any(q=>(p-q).Length<3.5))&&!Towers.Any(p=>o.Towers.Any(q=>(p.at-q.at).Length<(p.far||q.far?29:15)))&&
            !Belts.Any(p=>o.Belts.Any(q=>(p-q).Length<.9))&&!Belts.Any(p=>o.Bodies.Any(b=>Near(b,p)))&&!o.Belts.Any(p=>Bodies.Any(b=>Near(b,p)))&&
            !Bodies.Any(b=>o.Bodies.Any(c=>(b.C-c.C).Length<=b.Reach+c.Reach&&b.Depth(c)>=0));
        static bool Near(Block b,Dot p)=>(b.C-p).Length<=b.Reach+.3&&b.Away(p)<.3;
    }
    public Ground Last;
    /// <summary>The verdict on every part with the lower left cell of the sheet on this row. Null when the sheet cannot even be laid out there.</summary>
    public EBuildCondition[] Look(string text,int row,bool turned=false,int column=250){
        Pairs.Clear();var b=BlueprintData.CreateNew(text);if(w.Preview(b,row,column,turned)!=null)return null;
        for(int i=0;i<w.Count;i++){var d=w.Bp[i].desc;w.Bp[i].needModel=Load.Files==null?!d.isBelt:Load.Files.Modelled.Contains(d.prefab);} // the models themselves are not loaded here
        tool.blueprint=b;tool.bpPool=w.Bp;tool.bpCursor=w.Count;Room(w.Bp.Take(w.Count).Count(p=>p.needModel));tool.ActiveColliders(model);
        Crowd.Clear();Crowd.Ground=w.F.planet.realRadius+.2;
        var up=new List<(int part,Block box)>();var part=new Dictionary<Collider,int>();var place=new Dictionary<BuildPreview,int>();for(int i=0;i<w.Count;i++)place[w.Bp[i]]=i;
        for(int i=0;i<model.previewModelCursor;i++){
            var m=bodies[i];var at=Mat.Of(Host.N(m));var q=m.trans.localRotation;int k=place[m.buildPreview];
            foreach(var c in m.cols){if(Host.Of(c).Off)continue;var s=(Shape)Host.Of(c).Data;var v=at.Point(s.Center);Crowd.Add(c,18,v,q,s.Size*.5f);up.Add((k,new Block(v,q,s.Size*.5f)));part[c]=k;}
        }
        Last=new Ground();Last.Bodies.AddRange(up.Select(x=>x.box));
        for(int i=0;i<w.Count;i++){
            var d=w.Bp[i].desc;Dot p=w.Bp[i].lpos;
            if(d.isBelt)Last.Belts.Add(p);if(d.isPowerNode)Last.Poles.Add(p);if(d.isStation)Last.Towers.Add((p,d.isStellarStation));
        }
        tool.CheckBuildConditions();
        // for the reader: which two stand in each other
        var none=new Collider[0];bool Arm(int i)=>w.Bp[i].desc.isInserter;
        foreach(var (a,box) in up)if(w.Bp[a].condition==EBuildCondition.Collide)Crowd.Ask(box.C,box.Reach,1<<18,none,o=>box.Depth(o),(c,d)=>{
            int o=part[c];if(o==a||Arm(o)!=Arm(a))return;var key=a<o?(a,o):(o,a);if(!Pairs.TryGetValue(key,out var had)||had<d)Pairs[key]=d;});
        tool.DeactiveColliders(model);Crowd.Clear();
        return w.Bp.Take(w.Count).Select(p=>p.condition).ToArray();
    }
    public static bool Fine(EBuildCondition c)=>c==EBuildCondition.Ok||c==EBuildCondition.NotEnoughItem;
}
