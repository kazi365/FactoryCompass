// The planner of a mining field against the game itself: real planets of a
// new game, the paste tool's own check, and the machines it then builds.
using System;using System.Collections.Generic;using System.Diagnostics;using System.Linq;using UnityEngine;
using FactoryCompass;using Sim=World;
public static class MineGameTests {
    static T[] Pool<T>(T[] pool,int cursor,Func<T,int> id)=>pool.Take(cursor).Where((x,i)=>i>0&&id(x)==i).ToArray();
    static MineModel Model(int item){var p=LDB.items.Select(item);return MineModel.Of(item,p.ModelIndex,p.prefabDesc);}
    static MineModel ByModel(int model){var m=LDB.models.Select(model);return m==null?null:MineModel.Of(0,model,m.prefabDesc);}
    static float Dry(PlanetData p){float dry=p.realRadius-.3f;return p.waterItemId!=0?Math.Max(dry,p.realRadius+p.waterHeight-.2f):dry;}
    static MineGround Read(PlanetFactory f,int group){
        var g=new MineGround(200,f.planet.realRadius,f.veinGroups[group].pos);
        foreach(var _ in g.Read(f,ByModel)){}
        if(f.planet.id==GameMain.galaxy.birthPlanetId&&GameMain.history.SpaceCapsuleExist())g.Capsule=f.planet.birthPoint;
        g.Terrain(f.planet.data,Dry(f.planet));g.Index();return g;
    }
    // what PlanetModelingManager does with the veins of a planet the player stands on
    static void Bodies(PlanetFactory f){
        for(int i=1;i<f.veinCursor;i++){var v=f.veinPool[i];if(v.id!=i)continue;var shapes=PlanetFactory.PrefabDescByModelIndex[v.modelIndex].colliders;
            foreach(var c in shapes)f.veinPool[i].colliderId=f.planet.physics.AddColliderData(c.BindToObject(i,f.veinPool[i].colliderId,EObjectType.Vein,v.pos,Quaternion.FromToRotation(Vector3.up,v.pos.normalized)));}
    }
    // PrefabDesc.cullingHeight as exported from the game; the stand-in has none.
    // The distance to a launcher depends on it.
    static void Heights(){foreach(var (id,tall) in new[]{(2316,18.5f),(2307,15.8f),(2201,6.5f)})LDB.items.Select(id).prefabDesc.cullingHeight=tall;}
    static void Need(bool ok,string what){if(!ok)throw new Exception(what);}
    // seeds, fields wanted, minutes per scene are fixed: the same planets every time
    public static void Run(string seeds,int wanted){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;
        int fields=0,machines=0,plain=0,covered=0,best=0,free=0;double slowest=0;var lines=new List<string>();
        Heights();
        foreach(var seed in seeds.Split(',')){
            if(fields>=wanted)break;
            var c=new Cosmos(Ground.Desc(int.Parse(seed),32,1));var star=c.D.galaxy.StarById(c.D.galaxy.birthStarId);
            c.D.history.blueprintLimit=1048576;
            foreach(var p in star.planets.Where(p=>p.type!=EPlanetType.Gas)){
                if(fields>=wanted)break;
                var f=c.Factory(p);Need(f!=null,"no factory on "+p.id);f.landed=true;
                var w=new Sim(c,f);var paste=new Paste(w);Bodies(f);
                foreach(int id in new[]{2316,2307,2201})c.D.history.UnlockRecipe(LDB.items.Select(id).maincraft.ID);
                // a spread of kinds and sizes, not the easy ones
                var groups=Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].count>0).GroupBy(i=>f.veinGroups[i].type)
                    .SelectMany(t=>t.OrderByDescending(i=>f.veinGroups[i].count).Where((_,i)=>i%3==0).Take(2)).Take(7).ToArray();
                foreach(int g in groups){
                    if(fields>=wanted)break;
                    var kind=f.veinGroups[g].type;bool oil=kind==EVeinType.Oil;
                    var ground=Read(f,g);var clock=Stopwatch.StartNew();
                    var miner=Model(oil?2307:2316);var pole=Model(2201);
                    var search=new MineSearch(ground,miner,g,kind);var plans=search.Run(()=>false);
                    double took=clock.Elapsed.TotalSeconds;slowest=Math.Max(slowest,took);
                    string name=$"{seed}/{p.id} {LDB.veins.Select((int)kind).Name} #{g} at {Math.Asin(ground.Middle.normalized.y)*180/Math.PI:0}°";
                    if(plans.Count==0){lines.Add(name+$": no room, {search.Free} veins, {took:0.0} s");fields++;continue;}
                    foreach(var poses in plans){var q=search.Plan(poses,1,1,false);MinePower.Join(ground,q,miner,pole,()=>false);search.Draw(q,pole,"mine","");}
                    double whole=clock.Elapsed.TotalSeconds;slowest=Math.Max(slowest,whole);
                    foreach(var poses in new[]{plans[0],plans[search.Enough-1],plans[plans.Count-1]}.Distinct()){
                        var plan=search.Plan(poses,1,1,false);MinePower.Join(ground,plan,miner,pole,()=>false);search.Draw(plan,pole,"mine",GameConfig.gameVersion.ToFullString());
                        Check(w,paste,f,plan,poses,name);
                        if(poses!=plans[search.Enough-1])continue;
                        Need(oil||poses.Count<=search.GreedyMachines&&plan.Covered>=search.GreedyVeins,$"{name}: {poses.Count} machines for {plan.Covered} veins, the plain way takes {search.GreedyMachines} for {search.GreedyVeins}");
                        lines.Add($"{name}: {plan.Covered} of {plan.Free} veins, {poses.Count} machines (plain {search.GreedyMachines} for {search.GreedyVeins}), {plan.Poles.Count} poles, {plan.Rate:0}/min, up to {plans.Count} machines, {took:0.0} + {whole-took:0.0} s");
                        machines+=poses.Count;plain+=search.GreedyMachines;covered+=plan.Covered;best+=search.GreedyVeins;free+=plan.Free;
                    }
                    fields++;
                }
            }
        }
        foreach(var l in lines)Console.WriteLine("  "+l);foreach(var o in Cosmos.Odd.Distinct().Take(6))Console.WriteLine("odd "+o);
        // Two seconds on a quiet computer, with room for other checks beside it.
        Need(fields>=wanted,"only "+fields+" fields");Need(slowest<4,"slowest search "+slowest);
        Console.WriteLine($"RESULT {fields} fields, {machines} machines for {covered} of {free} veins (plain way {plain} for {best}), slowest {slowest:0.0} s");
    }
    static MinePlan Plan(PlanetFactory f,int g,int item,out MineSearch search){
        var ground=Read(f,g);var miner=Model(item);var pole=Model(2201);search=new MineSearch(ground,miner,g,f.veinGroups[g].type);
        var plans=search.Run(()=>false);if(plans.Count==0){
            var vein=ground.Veins.First(v=>v.Group==g);var at=ground.Middle.normalized*ground.Height;int clear=0,dry=0,all=0;
            for(int x=-20;x<=20;x+=2)for(int y=-20;y<=20;y+=2)for(int yaw=0;yaw<360;yaw+=30){var s=MineSpot.Of(MineSpot.Of(at,ground.Height,0).Place(new Vector3(x,0,y)),ground.Height,yaw);all++;if(ground.Dry(s,miner))dry++;if(ground.Free(s,miner))clear++;}
            Need(false,$"no place on field {g} of {vein.Type}, {search.Free} free veins, of {all} spots {dry} dry and {clear} free, {ground.Towers.Count} towers {string.Join(" ",ground.Towers.Select(t=>(int)(t.At-at).magnitude))}, {ground.Ejectors.Count} launchers, {ground.Walls.Count} walls, capsule {ground.Capsule.HasValue}");
        }
        var plan=search.Plan(plans[search.Enough-1],1,1,false);MinePower.Join(ground,plan,miner,pole,()=>false);search.Draw(plan,pole,"mine",GameConfig.gameVersion.ToFullString());return plan;
    }
    static Vector3 Beside(Vector3 at,double east,double north){
        var up=at.normalized;var e=Vector3.Cross(up,Vector3.up).normalized;return (up*200.2f+e*(float)east+Vector3.Cross(e,up)*(float)north).normalized*200.2f;}
    // Towers and launchers near a field, a grid out of reach, wells, and then the machines at work.
    public static void Work(string seed){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;
        var c=new Cosmos(Ground.Desc(int.Parse(seed),32,1));var p=c.D.galaxy.PlanetById(c.D.galaxy.birthPlanetId);c.D.history.blueprintLimit=1048576;Heights();
        var f=c.Factory(p);f.landed=true;var w=new Sim(c,f);var paste=new Paste(w);Bodies(f);MineSearch search;int tried=0,moved=0;
        int Best(EVeinType t,int skip=0)=>Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type==t).OrderByDescending(i=>f.veinGroups[i].count).Skip(skip).First();
        void Near(params int[] kinds){
            foreach(int near in kinds)foreach(var t in new[]{EVeinType.Iron,EVeinType.Copper,EVeinType.Stone}){
                int g=Best(t,near==2103?1:near==2104?2:near==2303?0:3);var before=Plan(f,g,2316,out search);var spot=before.Miners[0].Spot;
                var at=Beside(near==2311?spot.At-spot.Forward*10:spot.At,0,0)+spot.Forward*(near==2104?27:near==2103?23:near==2303?1:13);at=at.normalized*200.2f;
                w.Build(f,near,at);var after=Plan(f,g,2316,out search);Check(w,paste,f,after,after.Miners,$"field {g} beside {LDB.items.Select(near).name}");tried++;
                if((after.Miners[0].Spot.At-spot.At).magnitude>.1)moved++;
            }
            Need(moved==tried,$"only {moved} of {tried} plans moved away from what was put in their place");
        }
        Near(2103,2104,2303);
        // The capsule lies on the best place of a field.
        int coal=Best(EVeinType.Coal);var ship=Plan(f,coal,2316,out search).Miners[0].Spot;var landing=p.birthPoint;p.birthPoint=ship.At;
        Need(Read(f,coal).Capsule.HasValue,"the capsule is gone already");
        var beside=Plan(f,coal,2316,out search);Check(w,paste,f,beside,beside.Miners,"field "+coal+" beside the capsule");
        Need((beside.Miners[0].Spot.At-ship.At).magnitude>3,"the plan stands on the capsule");
        p.birthPoint=landing;
        int iron=Best(EVeinType.Iron);
        // The game puts wells into the sea as well, those need foundations first.
        int oil=Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type==EVeinType.Oil).FirstOrDefault(i=>new MineSearch(Read(f,i),Model(2307),i,EVeinType.Oil).Run(()=>false).Count>0);
        Need(oil>0,"every well of the planet stands in water");
        // A pole beside a well: the ball round a well is wider than round a vein.
        {var by=Read(f,oil);var pole=Model(2201);var well=by.Veins.First(v=>v.Group==oil).At;int no=0,yes=0;
        foreach(double far in new[]{.6,1.2,1.5,2.5,4})for(int k=0;k<8;k++){
            var spot=MineSpot.Of(Beside(well,Math.Sin(k*Math.PI/4)*far,Math.Cos(k*Math.PI/4)*far),200.2f,0);bool clear=true;
            foreach(var v in Pool(f.veinPool,f.veinCursor,x=>x.id))foreach(var ball in PlanetFactory.PrefabDescByModelIndex[v.modelIndex].colliders)foreach(var b in LDB.items.Select(2201).prefabDesc.buildColliders)
                if(new Block(spot.Place(b.pos),Maths.SphericalRotation(spot.At,0)*b.q,b.ext).Away(v.pos+v.pos.normalized*ball.pos.y)<ball.radius)clear=false;
            if(clear)yes++;else no++;
            Need(clear||!by.Free(spot,pole),$"a pole {far} m from a well is taken for free");}
        Need(no>7&&yes>7,$"poles beside a well: {no} blocked, {yes} free");}var built=new List<int>();var lines=new List<string>();double flow=0;
        foreach(int g in new[]{iron,oil}){
            // a turbine seventy metres off, further than one pole reaches
            var dry=Enumerable.Range(0,24).Select(i=>Beside(f.veinGroups[g].pos,Math.Sin(i*Math.PI/12)*70,Math.Cos(i*Math.PI/12)*70)).First(a=>p.data.QueryModifiedHeight(a)>Dry(p)+.2f);
            w.Build(f,2203,dry);
            var plan=Plan(f,g,g==oil?2307:2316,out search);Check(w,paste,f,plan,plan.Miners,"field "+g);
            Need(plan.Powered&&plan.Gap==0,$"field {g} is not joined to the grid, {plan.Gap} m, {plan.Poles.Count} poles");
            if(g==oil)flow=plan.Rate;int first=built.Count;built.AddRange(Raise(w));
            var nets=built.Skip(first).Select(e=>{var x=f.entityPool[e];return x.powerNodeId>0?f.powerSystem.nodePool[x.powerNodeId].networkId:f.powerSystem.consumerPool[x.powerConId].networkId;}).Distinct().ToArray();
            Need(nets.Length==1&&nets[0]>0&&f.powerSystem.netPool[nets[0]].generators.Count>0,"the machines are in networks "+string.Join(",",nets));
            Need(Read(f,g).Veins.Where(v=>v.Group==g).Count(v=>v.Taken)==plan.Covered,"the game works other veins than planned");
            lines.Add($"field {g}: {plan.Miners.Count} machines, {plan.Poles.Count} poles over 70 m, planned {plan.Rate:0}/min");
        }
        LDB.items.Select(2203).prefabDesc.genEnergyPerTick=2000000000L;for(int i=1;i<f.powerSystem.genCursor;i++)f.powerSystem.genPool[i].genEnergyPerTick=2000000000L;
        long start=f.veinGroups[iron].amount;var tower=built.Select(e=>f.entityPool[e].stationId).First(s=>s>0);double rate=Plan2(f,built);
        const int early=600;int pumped=0;var pump=f.factorySystem.minerPool.First(m=>m.id>0&&m.type==EMinerType.Oil).id;
        for(int i=0;i<7200;i++){c.Step();if(i==early-1)pumped=f.factorySystem.minerPool[pump].productCount;}
        var shelf=f.transport.stationPool[tower].storage[0];double made=(start-f.veinGroups[iron].amount)/2.0;
        Need(shelf.itemId==1001,"the station of the miner holds item "+shelf.itemId);
        Need(Cosmos.Odd.Count(o=>o.StartsWith("tick"))==0,string.Join("\n",Cosmos.Odd));
        // An extractor without a belt keeps fifty and stops, so it is counted early.
        Need(Math.Abs(pumped-flow*early/3600)<=1.5,$"the well gives {pumped} in {early} ticks, planned {flow:0}/min");
        Need(Math.Abs(made-rate)<rate*.03,$"the game digs {made:0}/min, planned {rate:0}/min");
        // Last, because a launcher without a sphere stops the simulated factory.
        Near(2311);
        foreach(var l in lines)Console.WriteLine("  "+l);foreach(var o in Cosmos.Odd.Distinct().Take(6))Console.WriteLine("odd "+o);
        Console.WriteLine($"RESULT work {tried} fields beside towers and launchers, iron {made:0}/min dug, {rate:0}/min planned");
    }
    // A live grid further and further away, and lone wells beside the line.
    public static void Wire(string seeds){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;Heights();int plans=0,short_=0;double slowest=0;var lines=new List<string>();
        foreach(var seed in seeds.Split(',')){
            var c=new Cosmos(Ground.Desc(int.Parse(seed),32,1));c.D.history.blueprintLimit=1048576;
            foreach(var p in c.D.galaxy.StarById(c.D.galaxy.birthStarId).planets.Where(p=>p.type!=EPlanetType.Gas)){
                var f=c.Factory(p);f.landed=true;var w=new Sim(c,f);var paste=new Paste(w);Bodies(f);
                foreach(int id in new[]{2316,2307,2201})c.D.history.UnlockRecipe(LDB.items.Select(id).maincraft.ID);
                var groups=Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].count>0).Where((_,i)=>i%7==0).Take(5).ToArray();int turn=0;
                foreach(int g in groups){
                    bool oil=f.veinGroups[g].type==EVeinType.Oil;var miner=Model(oil?2307:2316);var pole=Model(2201);
                    int far=new[]{60,120,180,230}[turn++%4];var ground=Read(f,g);
                    // the first dry spot on a ring round the field
                    var sites=Enumerable.Range(0,24).Select(i=>Beside(f.veinGroups[g].pos,Math.Sin((i+turn*5)*Math.PI/12)*far,Math.Cos((i+turn*5)*Math.PI/12)*far)).Where(a=>p.data.QueryModifiedHeight(a)>Dry(p)+.2f).ToArray();
                    if(sites.Length==0||ground.Gap()<far)continue;
                    int made=w.Build(f,2203,sites[0]);ground=Read(f,g);var clock=Stopwatch.StartNew();
                    var search=new MineSearch(ground,miner,g,f.veinGroups[g].type);var all=new List<MinePlan>();
                    foreach(var poses in search.Run(()=>false)){var plan=search.Plan(poses,1,1,false);MinePower.Join(ground,plan,miner,pole,()=>false);search.Draw(plan,pole,"mine",GameConfig.gameVersion.ToFullString());all.Add(plan);}
                    double took=clock.Elapsed.TotalSeconds;slowest=Math.Max(slowest,took);
                    foreach(var plan in all)Check(w,paste,f,plan,plan.Miners,$"{seed}/{p.id} field {g}");
                    plans+=all.Count;int off=all.Count(x=>!x.Powered);if(off>0&&off<all.Count)short_+=off;
                    lines.Add($"{seed}/{p.id} {LDB.veins.Select((int)f.veinGroups[g].type).Name} #{g} grid {far} m: "+string.Join(" ",all.Select(x=>x.Powered?x.Poles.Count+" poles":$"SHORT {x.Gap:0} m"))+$", {took:0.0} s");
                    f.RemoveEntityWithComponents(made,false);
                }
            }
        }
        foreach(var l in lines)Console.WriteLine("  "+l);
        Need(plans>20,"only "+plans+" plans");Need(short_==0,short_+" plans stay without power although the field can be joined");Need(slowest<4,"slowest "+slowest);
        Console.WriteLine($"RESULT wire {plans} plans, slowest {slowest:0.0} s");
    }
    static double Plan2(PlanetFactory f,List<int> built)=>built.Where(e=>f.entityPool[e].stationId>0).Sum(e=>f.factorySystem.minerPool[f.entityPool[e].minerId].veinCount*60.0);
    // what BuildTool_BlueprintPaste.CreatePrebuilds and the drones do with the parts of the last look
    static int[] Raise(Sim w){
        var ids=new int[w.Count];
        for(int i=0;i<w.Count;i++){var q=w.Bp[i];var c=default(PrebuildData);c.protoId=(short)q.item.ID;c.modelIndex=(short)q.desc.modelIndex;c.pos=q.lpos;c.pos2=q.lpos2;c.rot=q.lrot;c.rot2=q.lrot2;c.recipeId=q.recipeId;c.filterId=q.filterId;
            c.InitParametersArray(q.paramCount);for(int j=0;j<q.paramCount;j++)c.parameters[j]=q.parameters[j];ids[i]=w.F.AddPrebuildDataWithComponents(c);}
        return ids.Select(w.Finish).ToArray();
    }
    static void Check(Sim w,Paste paste,PlanetFactory f,MinePlan plan,List<MinePose> poses,string name){
        var spot=plan.Pos;var steps=BlueprintUtils.GetLatitudeRadPerGrid(200);
        int row=(int)Math.Round(Math.Asin(spot.normalized.y)/steps);int column=(int)Math.Round(BlueprintUtils.GetLongitudeRad(spot.normalized)/BlueprintUtils.GetLongitudeRadPerGrid(row*steps,200));
        // the tool's own snapping must leave the spot alone
        Need((f.planet.aux.Snap(spot.normalized*f.planet.realRadius,true).normalized-spot.normalized).magnitude*200<.01,name+": the tool would move the plan");
        string text=plan.Sheet.ToBase64String();
        Need(BlueprintData.CreateNew(text)!=null,$"{name}: the blueprint cannot be read, {text.Length} letters {new BlueprintData().CheckSignature(text)} {new BlueprintData().ContentFromBase64String(text)} {new string(text.Take(150).ToArray())}");
        var said=paste.Look(text,row,false,column);
        Need(said!=null,name+": the sheet cannot be laid out");
        for(int i=0;i<said.Length;i++)Need(Paste.Fine(said[i]),$"{name}: part {i} of {said.Length} {said[i]}");
        for(int i=0;i<poses.Count;i++){
            var part=w.Bp[i];var pose=poses[i];
            Need((part.lpos-pose.Spot.At).magnitude<.02&&Vector3.Dot(part.lrot*Vector3.forward,pose.Spot.Forward)>.99999f,$"{name}: machine {i} stands {(part.lpos-pose.Spot.At).magnitude} m away");
            int head=part.desc.isVeinCollector?2048:0;
            var given=part.parameters.Skip(head).Take(part.paramCount-head).OrderBy(x=>x).ToArray();
            Need(given.SequenceEqual(pose.Veins.OrderBy(x=>x)),$"{name}: machine {i} gets veins {string.Join(",",given)}, planned {string.Join(",",pose.Veins)}");
        }
        // Bodies in the way: veins on layer 11, and what stands already, which
        // the stand-in does not hold. An extractor stands on its well.
        for(int i=0;i<w.Count;i++){
            var part=w.Bp[i];
            foreach(var b in part.desc.buildColliders){
                var box=new Block(part.lpos+part.lrot*b.pos,part.lrot*b.q,b.ext);
                if(!part.desc.oilMiner)foreach(var v in Pool(f.veinPool,f.veinCursor,x=>x.id))foreach(var ball in PlanetFactory.PrefabDescByModelIndex[v.modelIndex].colliders)
                    Need(box.Away(v.pos+v.pos.normalized*ball.pos.y)>=ball.radius,$"{name}: part {i} stands in vein {v.id}, a {LDB.veins.Select((int)v.type).Name}");
                foreach(var e in Pool(f.entityPool,f.entityCursor,x=>x.id))foreach(var o in PlanetFactory.PrefabDescByModelIndex[e.modelIndex].buildColliders){
                    var other=new Block(e.pos+e.rot*o.pos,e.rot*o.q,o.ext);
                    Need((e.pos-part.lpos).magnitude>60||box.Depth(other)<0,$"{name}: part {i} stands in {LDB.items.Select(e.protoId).name}");
                }
            }
        }
        for(int i=0;i<w.Count;i++)foreach(var point in w.Bp[i].desc.landPoints){
            var at=w.Bp[i].lpos+w.Bp[i].lrot*new Vector3(point.x,0,point.z);Need(f.planet.data.QueryModifiedHeight(at)>=Dry(f.planet)-.01f,$"{name}: part {i} has no ground");}
    }
}
