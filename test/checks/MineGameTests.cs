// The planner of a mining field against the game itself: real planets of a
// new game, the paste tool's own check, and the machines it then builds.
using System;using System.Collections.Generic;using System.Diagnostics;using System.Linq;using UnityEngine;
using FactoryCompass;using Sim=World;
public static class MineGameTests {
    static T[] Pool<T>(T[] pool,int cursor,Func<T,int> id)=>pool.Take(cursor).Where((x,i)=>i>0&&id(x)==i).ToArray();
    static MineModel Model(int item){var p=LDB.items.Select(item);return MineModel.Of(item,p.ModelIndex,p.prefabDesc);}
    static MineModel ByModel(int model){var m=LDB.models.Select(model);return m==null?null:MineModel.Of(0,model,m.prefabDesc);}
    static float Dry(PlanetData p){float dry=p.realRadius-.3f;return p.waterItemId!=0?Math.Max(dry,p.realRadius+p.waterHeight-.2f):dry;}
    static MineGround Read(PlanetFactory f,int group,params (MinePlan Plan,MineModel Machine)[] before){
        var g=new MineGround(200,f.planet.realRadius,f.veinGroups[group].pos);
        foreach(var b in before)g.Reserve(b.Plan,b.Machine,Model(2201));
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
                    var ground=Read(f,g);var miner=Model(oil?2307:2316);var pole=Model(2201);MineSearch search=null;List<List<MinePose>> plans=null;
                    double took=Timed(4,()=>{search=new MineSearch(ground,miner,g,kind);plans=search.Run(()=>false);
                        foreach(var poses in plans){var q=search.Plan(poses,1,1,false);MinePower.Join(ground,q,miner,pole,()=>false);search.Draw(q,pole,"mine","");}});slowest=Math.Max(slowest,took);
                    string name=$"{seed}/{p.id} {LDB.veins.Select((int)kind).Name} #{g} at {Math.Asin(ground.Middle.normalized.y)*180/Math.PI:0}°";
                    if(plans.Count==0){lines.Add(name+$": no room, {search.Free} veins, {took:0.0} s");fields++;continue;}
                    foreach(var poses in new[]{plans[0],plans[search.Enough-1],plans[plans.Count-1]}.Distinct()){
                        var plan=search.Plan(poses,1,1,false);MinePower.Join(ground,plan,miner,pole,()=>false);search.Draw(plan,pole,"mine",GameConfig.gameVersion.ToFullString());
                        Check(w,paste,f,plan,poses,name);
                        if(poses!=plans[search.Enough-1])continue;
                        Need(oil||poses.Count<=search.GreedyMachines&&plan.Covered>=search.GreedyVeins,$"{name}: {poses.Count} machines for {plan.Covered} veins, the plain way takes {search.GreedyMachines} for {search.GreedyVeins}");
                        lines.Add($"{name}: {plan.Covered} of {plan.Free} veins, {poses.Count} machines (plain {search.GreedyMachines} for {search.GreedyVeins}), {plan.Poles.Count} poles, {plan.Rate:0}/min, up to {plans.Count} machines, {took:0.0} s");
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
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;Heights();int plans=0,short_=0,saved=0;double slowest=0;var lines=new List<string>();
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
                    int made=w.Build(f,2203,sites[0]);ground=Read(f,g);var all=new List<MinePlan>();
                    double took=Timed(4,()=>{var search=new MineSearch(ground,miner,g,f.veinGroups[g].type);all.Clear();
                    foreach(var poses in search.Run(()=>false)){var plan=search.Plan(poses,1,1,false);MinePower.Join(ground,plan,miner,pole,()=>false);search.Draw(plan,pole,"mine",GameConfig.gameVersion.ToFullString());all.Add(plan);}});slowest=Math.Max(slowest,took);
                    foreach(var plan in all)Check(w,paste,f,plan,plan.Miners,$"{seed}/{p.id} field {g}");
                    {var search=new MineSearch(ground,miner,g,f.veinGroups[g].type);var poses=search.Run(()=>false)[search.Enough-1];var plan=search.Plan(poses,1,1,false);string name=$"{seed}/{p.id} field {g} with towers";
                    MinePower.Join(ground,plan,miner,pole,()=>false,Model(2202));search.Draw(plan,pole,"mine",GameConfig.gameVersion.ToFullString(),Model(2202));Check(w,paste,f,plan,poses,name);
                    var old=all[search.Enough-1];int before=old.Poles.Count,now=plan.Poles.Count+plan.Towers.Count;
                    Need(plan.Powered&&now<=before&&(before<4||plan.Towers.Count>0&&now<before),$"{name}: {plan.Poles.Count} poles and {plan.Towers.Count} towers over {far} m, {before} poles alone");
                    // Ordinary miners too: off their belts, and the field after it can join the line.
                    if(!oil){var small=Model(2301);var wish=Wish(-1,3,1);var s2=new MineSearch(ground,small,g,f.veinGroups[g].type,wish);var q=MineSearch.SelectPlan(s2.Run(()=>false).Select(x=>s2.Plan(x,1,1,false)),-1,x=>MinePower.Join(ground,x,small,pole,()=>false,Model(2202)),()=>false,false);
                        s2.Draw(q,pole,"mine",GameConfig.gameVersion.ToFullString(),Model(2202));Check(w,paste,f,q,q.Miners,name+", ordinary miners");Need(q.Powered&&(far<120||q.Towers.Count>0),name+": ordinary miners stay without power");
                        var after=new MineGround(200,200,ground.Middle);after.Reserve(q,small,pole,Model(2202));
                        Need(after.Nodes.Count==q.Poles.Count+q.Towers.Count&&after.Nodes.Count(x=>x.Live&&x.Link==Model(2202).Link)==q.Towers.Count,name+": the next field does not see the towers");}
                    // The game links two nodes within the longer of their two reaches.
                    var live=ground.Nodes.Where(n=>n.Live).Select(n=>(n.At,n.Link)).ToList();var rest=plan.Poles.Select(q=>(q.At,pole.Link)).Concat(plan.Towers.Select(q=>(q.At,Model(2202).Link))).ToList();
                    for(bool grown=true;grown;){grown=false;foreach(var r in rest.ToArray())if(live.Any(l=>(l.Item1-r.Item1).magnitude<=Math.Max(l.Item2,r.Item2))){live.Add(r);rest.Remove(r);grown=true;}}
                    Need(rest.Count==0,$"{name}: {rest.Count} nodes stay apart");saved+=before-now;}
                    plans+=all.Count;int off=all.Count(x=>!x.Powered);if(off>0&&off<all.Count)short_+=off;
                    lines.Add($"{seed}/{p.id} {LDB.veins.Select((int)f.veinGroups[g].type).Name} #{g} grid {far} m: "+string.Join(" ",all.Select(x=>x.Powered?x.Poles.Count+" poles":$"SHORT {x.Gap:0} m"))+$", {took:0.0} s");
                    f.RemoveEntityWithComponents(made,false);
                }
            }
        }
        foreach(var l in lines)Console.WriteLine("  "+l);
        Need(plans>20,"only "+plans+" plans");Need(short_==0,short_+" plans stay without power although the field can be joined");Need(slowest<4,"slowest "+slowest);
        Console.WriteLine($"RESULT wire {plans} plans, towers save {saved} poles, slowest {slowest:0.0} s");
    }
    static double Plan2(PlanetFactory f,List<int> built)=>built.Where(e=>f.entityPool[e].stationId>0).Sum(e=>f.factorySystem.minerPool[f.entityPool[e].minerId].veinCount*60.0);
    // what BuildTool_BlueprintPaste.CreatePrebuilds and the drones do with the parts of the last look
    static int[] Raise(Sim w,bool down=false){
        var ids=new int[w.Count];
        for(int i=0;i<w.Count;i++){var q=w.Bp[i];var c=default(PrebuildData);c.protoId=(short)q.item.ID;c.modelIndex=(short)q.desc.modelIndex;c.pos=q.lpos;c.pos2=q.lpos2;c.rot=q.lrot;c.rot2=q.lrot2;c.recipeId=q.recipeId;c.filterId=q.filterId;
            if(q.isConnNode)c.rot=Maths.SphericalRotation(q.lpos,0f);
            c.InitParametersArray(q.paramCount);for(int j=0;j<q.paramCount;j++)c.parameters[j]=q.parameters[j];ids[i]=w.F.AddPrebuildDataWithComponents(c);q.objId=-ids[i];}
        for(int i=0;i<w.Count;i++){var q=w.Bp[i];
            if(q.output!=null)w.F.WriteObjectConn(q.objId,q.outputFromSlot,true,q.output.objId,q.outputToSlot);
            if(q.input!=null)w.F.WriteObjectConn(q.objId,q.inputToSlot,false,q.input.objId,q.inputFromSlot);}
        // the instant build of the game goes from the last part to the first, drones take any order
        var built=new int[w.Count];for(int k=0;k<w.Count;k++){int i=down?w.Count-1-k:k;built[i]=w.Finish(ids[i]);}return built;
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
            Need(given.SequenceEqual(pose.Veins.OrderBy(x=>x)),$"{name}: machine {i} gets veins {string.Join(",",given)}, planned {string.Join(",",pose.Veins)}{string.Concat(given.Except(pose.Veins).Concat(pose.Veins.Except(given)).Select(v=>{var d=f.veinPool[v].pos-(part.lpos-part.lrot*Vector3.forward*(head>0?10:1.2f));var r=part.lrot;return $", vein {v} {f.veinPool[v].type} amount {f.veinPool[v].amount}: far {d.magnitude}, ahead {Vector3.Dot(d,r*Vector3.forward)}, aside {Vector3.Dot(d,r*Vector3.right)}, up {Vector3.Dot(d,part.lpos.normalized)}, reach {MineGround.Covers(Model(head>0?2316:2301),pose.Spot,f.veinPool[v].pos)}";}))}");
        }
        // Bodies in the way: veins on layer 11, and what stands already, which
        // the stand-in does not hold. An extractor stands on its well.
        for(int i=0;i<w.Count;i++){
            var part=w.Bp[i];
            if(part.desc.isBelt){Bare(f,part,name+": belt "+i);continue;}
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
        var low=new HashSet<int>();var near=new HashSet<int>();for(int i=0;i<w.Count;i++)foreach(var point in w.Bp[i].desc.landPoints){
            var at=w.Bp[i].lpos+w.Bp[i].lrot*new Vector3(point.x,0,point.z);float high=f.planet.data.QueryModifiedHeight(at);if(high<Dry(f.planet)-.01f)low.Add(i);if(high<Dry(f.planet)+.1f)near.Add(i);}
        // Ordinary miners may stand where the player has to lay foundations first, and the plan says how many do.
        if(plan.Knots.Count==0)Need(low.Count==0,$"{name}: part {low.FirstOrDefault()} has no ground");
        else Need(low.Count(i=>i<poses.Count)<=plan.Wet&&low.Count(i=>i>=poses.Count)<=plan.WetPoles&&plan.Wet<=near.Count(i=>i<poses.Count)&&plan.WetPoles<=near.Count(i=>i>=poses.Count),$"{name}: {low.Count} parts have no ground, the plan says {plan.Wet} machines and {plan.WetPoles} poles");
    }
    // CheckBuildConditions asks for a belt with two balls: 0.23 m wide against
    // buildings, half a metre wide against veins, that one above the ground.
    static void Bare(PlanetFactory f,BuildPreview part,string name){
        var up=part.lpos.normalized;float hill=Math.Max(0,f.planet.data.QueryModifiedHeight(part.lpos)-(f.planet.realRadius+.2f));
        foreach(var v in Pool(f.veinPool,f.veinCursor,x=>x.id))foreach(var ball in PlanetFactory.PrefabDescByModelIndex[v.modelIndex].colliders)
            Need((v.pos+v.pos.normalized*ball.pos.y-(part.lpos+up*(hill+.4f))).magnitude>=ball.radius+.5f,$"{name} runs through vein {v.id}");
        foreach(var e in Pool(f.entityPool,f.entityCursor,x=>x.id))if((e.pos-part.lpos).magnitude<60)foreach(var o in PlanetFactory.PrefabDescByModelIndex[e.modelIndex].buildColliders)
            Need(new Block(e.pos+e.rot*o.pos,e.rot*o.q,o.ext).Away(part.lpos+up*.2f)>=.23f,$"{name} runs through {LDB.items.Select(e.protoId).name}");
    }
    static MineWish Wish(int side,int tier,double tech,bool full=false)=>new MineWish{Full=full,Side=side,Belt=Model(2000+tier),FeedSpeeds=Enumerable.Range(2001,tier).Select(id=>Model(id).Speed).ToArray(),Tech=tech};
    static readonly float[] Heading={0,90,180,270};
    // Every machine on its own start of a belt, every belt out on the chosen side.
    // Read after the paste tool had its say: it drops links it does not keep.
    static void Flow(Sim w,PlanetFactory f,MinePlan plan,MineSearch search,MineWish wish,int group,string name){
        var belts=Enumerable.Range(0,w.Count).Where(i=>w.Bp[i].desc.isBelt).ToArray();var into=new Dictionary<BuildPreview,List<(BuildPreview from,int slot)>>();double length=0;
        void Add(BuildPreview to,BuildPreview from,int slot){if(!into.TryGetValue(to,out var l))into[to]=l=new();l.Add((from,slot));}
        foreach(int i in belts){var q=w.Bp[i];if(q.input!=null)Add(q,q.input,q.inputToSlot);if(q.output==null)continue;
            Need(q.output.desc.isBelt,$"{name}: belt {i} runs into a building");Add(q.output,q,q.outputToSlot);
            var way=q.output.lpos-q.lpos;length+=way.magnitude;
            Need(way.magnitude>.55f&&way.sqrMagnitude<5.2f,$"{name}: belt {i} is {way.magnitude} m long");
            Need(Math.Abs(Vector3.Dot(q.lpos.normalized,way.normalized))<.6f,$"{name}: belt {i} is too steep");}
        foreach(var x in into)Need(x.Value.Count<=3&&x.Value.Select(y=>y.slot).Distinct().Count()==x.Value.Count&&x.Value.All(y=>y.slot>0&&y.slot<4),$"{name}: a belt takes {string.Join(",",x.Value.Select(y=>y.slot))}");
        for(int a=0;a<belts.Length;a++)for(int b=0;b<a;b++){var p=w.Bp[belts[a]];var q=w.Bp[belts[b]];if(p.output!=q&&q.output!=p)Need((p.lpos-q.lpos).magnitude>.6f,$"{name}: belts {belts[b]} and {belts[a]} are {(p.lpos-q.lpos).magnitude} m apart");}
        // Two belts that meet at less than 45 degrees are one behind the other for
        // CargoTraffic.AlterBeltConnections, which takes out most of the height first.
        Vector3 Low(Vector3 d,Vector3 up)=>(d-up*(.8f*Vector3.Dot(d,up))).normalized;
        foreach(int i in belts){var q=w.Bp[i];if(q.output==null)continue;var to=q.output;var way=(to.lpos-q.lpos).normalized;var up=to.lpos.normalized;
            if(q.outputToSlot>1&&to.output!=null)Need(Math.Abs(Vector3.Dot(Low(q.lpos-to.lpos,up),Low(to.output.lpos-to.lpos,up)))<.7071f,$"{name}: belt {i} comes in from behind");
            if(q.input!=null&&!q.input.desc.isBelt)Need(Vector3.Dot(way,q.input.lrot*Vector3.forward)>.6f,$"{name}: belt {i} leaves its machine sideways");}
        // Only the first three pieces behind a machine may touch it.
        var own=new Dictionary<BuildPreview,HashSet<BuildPreview>>();
        foreach(int i in belts)if(w.Bp[i].input!=null&&!w.Bp[i].input.desc.isBelt){var q=w.Bp[i];var set=own[q.input]=new HashSet<BuildPreview>();for(int k=0;k<3&&q!=null;k++,q=q.output)set.Add(q);}
        foreach(int i in belts)for(int k=0;k<w.Count;k++){var o=w.Bp[k];if(o.desc.isBelt||own.TryGetValue(o,out var mine)&&mine.Contains(w.Bp[i]))continue;
            foreach(var b in o.desc.buildColliders)Need(new Block(o.lpos+o.lrot*b.pos,o.lrot*b.q,b.ext).Away(w.Bp[i].lpos+w.Bp[i].lpos.normalized*.2f)>=.23f,$"{name}: belt {i} runs through {o.item.name} {k}");}
        // The game looks at the pieces. The belt between two of them must not run through anything either.
        var hops=belts.Where(i=>w.Bp[i].output!=null).Select(i=>w.Bp[i]).ToArray();
        var near=Pool(f.entityPool,f.entityCursor,x=>x.id).Where(e=>(e.pos-w.Bp[0].lpos).magnitude<60).SelectMany(e=>PlanetFactory.PrefabDescByModelIndex[e.modelIndex].buildColliders.Select(o=>(new Block(e.pos+e.rot*o.pos,e.rot*o.q,o.ext),LDB.items.Select(e.protoId).name))).ToList();
        // From one piece of the player's belts to the next there is belt as well,
        // and neither a belt nor a machine nor a pole belongs into it.
        int laid=near.Count;foreach(var e in Pool(f.entityPool,f.entityCursor,x=>x.id))if(e.beltId>0&&(e.pos-w.Bp[0].lpos).magnitude<60){f.ReadObjectConn(e.id,0,out bool leaves,out int next,out int _);if(!leaves||next<=0)continue;
            var on=f.entityPool[next].pos;near.Add((new Block((e.pos+on)*.5f+e.pos.normalized*.2f,Quaternion.LookRotation(on-e.pos,e.pos),new Vector3(.2f,.2f,(on-e.pos).magnitude*.5f)),"the belt between two pieces of "+LDB.items.Select(e.protoId).name));}
        for(int k=0;k<w.Count;k++)if(!w.Bp[k].desc.isBelt)foreach(var b in w.Bp[k].desc.buildColliders)foreach(var (box,what) in near.Skip(laid).Where(x=>!x.Item2.StartsWith("part")))
            Need(new Block(w.Bp[k].lpos+w.Bp[k].lrot*b.pos,w.Bp[k].lrot*b.q,b.ext).Depth(box)<0,$"{name}: {w.Bp[k].item.name} {k} stands on {what}");
        for(int k=0;k<w.Count;k++)if(!w.Bp[k].desc.isBelt)foreach(var b in w.Bp[k].desc.buildColliders)near.Add((new Block(w.Bp[k].lpos+w.Bp[k].lrot*b.pos,w.Bp[k].lrot*b.q,b.ext),"part "+k));
        foreach(var q in hops){var mineOwn=own.Where(o=>o.Value.Contains(q)).Select(o=>"part "+Array.IndexOf(w.Bp,o.Key)).FirstOrDefault();
            for(int i=1;i<10;i++){var at=Vector3.Lerp(q.lpos,q.output.lpos,i*.1f);at+=at.normalized*.2f;foreach(var (box,what) in near)if(what!=mineOwn)Need(box.Away(at)>=.22f,$"{name}: belt {Array.IndexOf(w.Bp,q)} of {plan.Miners.Count} machines runs through {what} between two pieces");
                foreach(var o in hops)if(o!=q&&o.output!=q&&q.output!=o&&o.output!=q.output&&(o.lpos-q.lpos).magnitude<4)for(int j=0;j<=10;j++)Need((Vector3.Lerp(o.lpos,o.output.lpos,j*.1f)-at+at.normalized*.2f).magnitude>.45f,name+": two belts cross");}}
        int side=search.Side;Need(wish.Side<0||side==wish.Side,$"{name}: leaves on side {side}, wanted {wish.Side}");
        Need(Math.Abs(Mathf.DeltaAngle(search.Yaw,Heading[side]))<=45,$"{name}: runs to {search.Yaw}, that is not side {side}");
        var here=MineSpot.Of(f.veinGroups[group].pos,200.2f,search.Yaw);double Out(Vector3 p)=>Vector3.Dot(p-here.At,here.Forward);
        double edge=Pool(f.veinPool,f.veinCursor,x=>x.id).Where(v=>v.groupIndex==group).Max(v=>Out(v.pos));
        // the side that was asked for, whichever way the belts run
        var off=MineSpot.Of(f.veinGroups[group].pos,200.2f,Heading[side]);double border=Pool(f.veinPool,f.veinCursor,x=>x.id).Where(v=>v.groupIndex==group).Max(v=>Vector3.Dot(v.pos-off.At,off.Forward));var load=new Dictionary<BuildPreview,List<int>>();
        for(int i=0;i<plan.Miners.Count;i++){
            var mine=belts.Where(b=>w.Bp[b].input==w.Bp[i]).ToArray();Need(mine.Length==1,$"{name}: machine {i} has {mine.Length} belts");
            var at=w.Bp[mine[0]];Need(at.inputFromSlot==0&&at.inputToSlot==1,$"{name}: machine {i} is joined from {at.inputFromSlot} to {at.inputToSlot}");
            Need((at.lpos-(w.Bp[i].lpos+w.Bp[i].lrot*w.Bp[i].desc.portPoses[0].position)).magnitude<.1f,$"{name}: the belt of machine {i} starts beside its outlet");
            int steps=0;while(at.output!=null&&steps++<999)at=at.output;Need(steps<999,name+": a belt runs in a ring");
            if(!load.TryGetValue(at,out var l))load[at]=l=new();l.Add(w.Bp[i].paramCount);
        }
        Need(load.Count==plan.Lanes.Count&&belts.Count(b=>w.Bp[b].output==null)==load.Count,$"{name}: {load.Count} ends for {plan.Lanes.Count} belts");
        double each=3600.0*10000*wish.Tech/Model(2301).Period,rate=0,made=0;double carry=3600.0*wish.Belt.Speed/CargoPath.kCargoLength;
        foreach(var x in load){double sum=x.Value.Sum()*each;made+=sum;double can=x.Value.Count==1?carry*Math.Min(4,1+(int)((sum-.01)/1800)):carry;rate+=Math.Min(sum,can);
            Need(x.Value.Count==1||sum<=carry*1.0001,$"{name}: {x.Value.Count} machines bring {sum:0} on a belt for {carry:0}");
            Need(Out(x.Key.lpos)>edge&&Vector3.Dot(x.Key.lpos-off.At,off.Forward)>border,$"{name}: a belt ends inside the field");
            Need(Math.Abs(x.Key.lpos.magnitude-200.2f)<.01f,$"{name}: a belt ends above the ground");
            var ahead=MineSpot.Of(x.Key.lpos,200.2f,(float)(Math.Atan2(Vector3.Dot(here.Forward,MineSpot.Of(x.Key.lpos,1,0).Right),Vector3.Dot(here.Forward,MineSpot.Of(x.Key.lpos,1,0).Forward))*180/Math.PI));
            var free=new Block(ahead.Place(new Vector3(0,.5f,5)),Maths.SphericalRotation(ahead.At,ahead.Yaw),new Vector3(.3f,.3f,4.7f));
            for(int i=0;i<plan.Miners.Count;i++)foreach(var b in w.Bp[i].desc.buildColliders)Need(new Block(w.Bp[i].lpos+w.Bp[i].lrot*b.pos,w.Bp[i].lrot*b.q,b.ext).Depth(free)<0,$"{name}: machine {i} stands in front of an outlet");
            var next=new Block(ahead.Place(new Vector3(0,.2f,1.3f)),Maths.SphericalRotation(ahead.At,ahead.Yaw),new Vector3(.2f,.2f,1.1f));
            foreach(var (box,what) in near)Need(box.Depth(next)<0,$"{name}: {what} stands right in front of an outlet");}
        Need(Math.Abs(plan.Rate-rate)<.01*rate&&Math.Abs(plan.Rate+plan.Blocked-made)<.01*made,$"{name}: says {plan.Rate:0} and {plan.Blocked:0} blocked, {rate:0} of {made:0} fit");
        Need(Math.Abs(plan.Length-length)<1,$"{name}: says {plan.Length:0} m of belt, {length:0} are laid");
    }
    // How long the work takes, without what runs beside this process and beside the search. With all cores busy
    // a slow one makes it up to nine times as long, so only what is too slow three times in a row is slow.
    static double Timed(double most,Action work){
        double best=double.MaxValue;
        for(int i=0;i<3&&best>=most;i++){double cpu=Environment.CpuUsage.TotalTime.TotalSeconds;var clock=Stopwatch.StartNew();work();best=Math.Min(best,Math.Min(clock.Elapsed.TotalSeconds,Environment.CpuUsage.TotalTime.TotalSeconds-cpu));}
        return best;
    }
    // The plain way, worked out without the planner: machines whose ore goes
    // straight on to one of the belts, always the one with the most new veins.
    static List<int> Plain(PlanetFactory f,Sim w,MinePlan plan,int group,int slots){
        var desc=LDB.items.Select(2301).prefabDesc;var mid=MineSpot.Of(f.veinGroups[group].pos,200.2f,0);
        var veins=Pool(f.veinPool,f.veinCursor,x=>x.id).Where(v=>(v.pos-mid.At).magnitude<60&&v.type!=EVeinType.Oil).ToArray();var kind=f.veinGroups[group].type;
        // the belts as the player sees them, from their first piece to the outlet
        var lanes=plan.Lanes.Select(l=>{var list=new List<Vector3>();var into=plan.Knots.Select((k,i)=>(k,i)).ToArray();int at=l.Outlet;list.Add(plan.Knots[at].Spot.At);
            while(true){var back=into.Where(x=>x.k.Next==at&&x.k.Slot==1).Select(x=>x.i).DefaultIfEmpty(-1).First();if(back<0)break;at=back;list.Add(plan.Knots[at].Spot.At);}return list;}).ToArray();
        var spots=new List<(MineSpot s,HashSet<int> own,int all,int lane,Vector3 end)>();
        for(int x=-24;x<=24;x++)for(int z=-24;z<=24;z++)for(int yaw=0;yaw<360;yaw+=15){
            var s=MineSpot.Of(mid.Place(new Vector3(x,0,z)),200.2f,yaw);var from=s.At-s.Forward*1.2f;
            var ids=veins.Where(v=>{var d=v.pos-from;float up=Vector3.Dot(d,s.Up);d-=s.Up*up;return Math.Abs(up)<1.95f&&d.magnitude<7.7f&&Vector3.Dot(d.normalized,-s.Forward)>.74f;}).ToArray();
            if(ids.Length==0||ids.Any(v=>v.type!=kind)||desc.landPoints.Any(q=>f.planet.data.QueryModifiedHeight(s.Place(new Vector3(q.x,0,q.z)))<Dry(f.planet)+.06f))continue;
            var port=s.Place(desc.portPoses[0].position);
            for(int l=0;l<lanes.Length;l++){var hit=lanes[l].Where(p=>{var d=p-port;return d.magnitude>1.2f&&d.magnitude<8&&Vector3.Dot(d.normalized,s.Forward)>.75f;}).OrderBy(p=>(p-port).magnitude).Take(1).ToArray();
                if(hit.Length==1){spots.Add((s,ids.Where(v=>v.groupIndex==group).Select(v=>v.id).ToHashSet(),ids.Length,l,hit[0]));break;}}
        }
        Block[] Boxes(MineSpot s)=>desc.buildColliders.Select(b=>new Block(s.Place(b.pos),Maths.SphericalRotation(s.At,s.Yaw)*b.q,b.ext)).ToArray();
        bool Stands(Block[] boxes)=>boxes.All(b=>veins.All(v=>b.Away(v.pos+v.pos.normalized*.4f)>.56f)&&lanes.All(l=>l.All(p=>b.Away(p+p.normalized*.2f)>.3f)));
        bool Passes(MineSpot s,Vector3 end){var port=s.Place(desc.portPoses[0].position);for(float k=0;k<1;k+=.1f){var p=Vector3.Lerp(port,end,k);if(veins.Any(v=>(v.pos-p).magnitude<1.1f))return false;}return true;}
        var order=spots.OrderByDescending(c=>c.own.Count).ToList();var done=new HashSet<int>();var picked=new List<(MineSpot s,Block[] boxes,Vector3 end)>();var load=new int[lanes.Length];var count=new List<int>();
        while(picked.Count<12){
            var best=order.Where(c=>c.own.Count>0&&(load[c.lane]==0||load[c.lane]+c.all<=slots)).Select(c=>(c,gain:c.own.Count(i=>!done.Contains(i)))).Where(c=>c.gain>0).OrderByDescending(c=>c.gain).Select(c=>c.c).Cast<(MineSpot s,HashSet<int> own,int all,int lane,Vector3 end)?>()
                .FirstOrDefault(c=>{var b=Boxes(c.Value.s);var port=c.Value.s.Place(desc.portPoses[0].position);return Stands(b)&&Passes(c.Value.s,c.Value.end)&&picked.All(p=>p.boxes.All(o=>b.All(n=>n.Depth(o)<-.06f))&&(p.end-c.Value.end).magnitude>1&&
                    Enumerable.Range(0,11).All(k=>{var q=Vector3.Lerp(port,c.Value.end,k*.1f);return p.boxes.All(o=>o.Away(q+q.normalized*.2f)>.3f);})&&Enumerable.Range(0,11).All(k=>{var q=Vector3.Lerp(p.s.Place(desc.portPoses[0].position),p.end,k*.1f);return b.All(o=>o.Away(q+q.normalized*.2f)>.3f);}));});
            if(best==null)break;
            var t=best.Value;picked.Add((t.s,Boxes(t.s),t.end));foreach(int i in t.own)done.Add(i);load[t.lane]+=t.all;count.Add(done.Count);
        }
        return count;
    }
    static void Outlets(){
        var ground=new MineGround(200,200,new Vector3(0,0,-200));
        var search=new MineSearch(ground,Model(2301),1,EVeinType.Iron,Wish(0,2,1));
        // Two branches can be joined at the same distance. An unrelated
        // junction must not push the other merges behind an existing bus.
        var tight=new MineGround(200,200,new Vector3(0,0,-200));
        tight.Walls.Add(new MineBox{At=new Vector3(0,20,-199.2f),X=Vector3.right,Y=Vector3.up,Z=Vector3.forward,Half=new Vector3(24,.65f,2)});
        tight.Index();
        var packed=new MinePlan();
        for(int lane=0;lane<8;lane++){
            packed.Lanes.Add(new MineLane{Machines=1,Outlet=lane,Made=210,Rate=210});
            packed.Knots.Add(new MineKnot{Spot=MineSpot.Of(new Vector3(lane*3-10,0,-200),200.2f,0)});
        }
        new MineSearch(tight,Model(2301),1,EVeinType.Iron,Wish(0,3,1)).Combine(packed);
        Need(packed.Lanes.Count==1&&packed.Lanes[0].Machines==8,$"short merge before a bus left {packed.Lanes.Count} exits");
        // A generator between the two branches does not obstruct either stem.
        var island=new MineGround(200,200,new Vector3(0,0,-200));
        island.Walls.Add(new MineBox{At=new Vector3(0,2,-200.2f),X=Vector3.right,Y=Vector3.up,Z=Vector3.forward,Half=new Vector3(3,2,2)});
        island.Index();
        var stems=new MinePlan();
        foreach(int x in new[]{-6,6}){
            stems.Lanes.Add(new MineLane{Machines=1,Outlet=stems.Knots.Count,Made=750,Rate=750});
            stems.Knots.Add(new MineKnot{Spot=MineSpot.Of(new Vector3(x,0,-200),200.2f,0)});
        }
        new MineSearch(island,Model(2301),1,EVeinType.Iron,Wish(0,3,1)).Combine(stems);
        Need(stems.Lanes.Count==1,"take the junction past the generator");
        // The long exit runs beside a machine. The shorter one can turn
        // in before reaching that machine, but cannot go straight ahead.
        var corner=new MineGround(200,200,new Vector3(0,0,-200));
        corner.Walls.Add(new MineBox{At=new Vector3(9,7,-200.2f),X=Vector3.right,Y=Vector3.up,Z=Vector3.forward,Half=new Vector3(2,2,2)});
        corner.Index();
        var elbow=new MinePlan();
        foreach(var pos in new[]{new Vector3(0,23,-200),new Vector3(8,0,-200)}){
            elbow.Lanes.Add(new MineLane{Machines=1,Outlet=elbow.Knots.Count,Made=900,Rate=900});
            elbow.Knots.Add(new MineKnot{Spot=MineSpot.Of(pos,200.2f,0)});
        }
        new MineSearch(corner,Model(2301),1,EVeinType.Iron,Wish(0,3,1)).Combine(elbow);
        Need(elbow.Lanes.Count==1,"turn the short branch in before the obstruction");
        var plan=new MinePlan();
        foreach(int load in new[]{300,180,420,540}){
            var at=new Vector3(plan.Knots.Count*3,0,-200);
            plan.Lanes.Add(new MineLane{Machines=1,Outlet=plan.Knots.Count,Rate=load,Made=load});
            plan.Knots.Add(new MineKnot{Spot=MineSpot.Of(at,200.2f,0)});
        }
        search.Combine(plan);
        Need(plan.Lanes.Count==2&&plan.Lanes.All(l=>l.Made==720&&l.Rate==720&&l.Machines==2),
            $"four loads of two belts on open ground left {plan.Lanes.Count} outlets");
        var limited=MineSearch.SelectPlan(new[]{plan},4,x=>x.Powered=true,()=>false,true);
        Need(limited.Lanes.Count==4&&limited.Knots.Count==4&&limited.Knots.All(k=>k.Next<0),"preserve unmerged outlets under a blueprint limit");
        // Towers take parts of a blueprint as poles do.
        MinePlan Lone(int covered){var q=new MinePlan{Covered=covered};q.Miners.Add(new MinePose());return q;}
        var big=Lone(6);var little=Lone(5);
        Need(MineSearch.SelectPlan(new[]{big,little},3,x=>{if(x==big)for(int i=0;i<3;i++)x.Towers.Add(default);x.Powered=true;},()=>false,false)==little,"towers are not counted against the blueprint limit");
        var powered=MineSearch.SelectPlan(new[]{plan},-1,x=>x.Powered=x.Lanes.Count>=3,()=>false,true);
        Need(powered.Lanes.Count==3&&powered.Powered,"placement for a pole takes precedence over the last merge");
        for(int i=0;i<4;i++){
            int at=i;
            for(int step=0;step<plan.Knots.Count&&plan.Knots[at].Next>=0;step++)at=plan.Knots[at].Next;
            Need(plan.Lanes.Any(l=>l.Outlet==at),"broken merge");
        }
    }
    // Ordinary miners along belts, on fields of every kind and latitude.
    public static void Lines(string seeds,int wanted){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;Heights();var lines=new List<string>();var kinds=new HashSet<EVeinType>();
        Outlets();
        var missed=new List<string>();List<MinePlan> tight=new(),wide=new();List<(MinePlan Own,MinePlan Top)> sides=new();int fields=0,machines=0,plain=0,covered=0,free=0,high=0,turn=0,checkedPlain=0,own=0,other=0;double slowest=0;
        foreach(var seed in seeds.Split(',')){
            if(fields>=wanted)break;
            var c=new Cosmos(Ground.Desc(int.Parse(seed),32,1));c.D.history.blueprintLimit=1048576;
            foreach(var p in c.D.galaxy.StarById(c.D.galaxy.birthStarId).planets.Where(p=>p.type!=EPlanetType.Gas)){
                if(fields>=wanted)break;
                var f=c.Factory(p);f.landed=true;var w=new Sim(c,f);var paste=new Paste(w);Bodies(f);
                double Far(int i)=>Math.Abs(Math.Asin(f.veinGroups[i].pos.normalized.y)*180/Math.PI);
                var all=Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].count>0&&f.veinGroups[i].type!=EVeinType.Oil).ToArray();
                // the ones nearest to a pole, then one large and one middling field of each kind
                var groups=all.OrderByDescending(Far).Take(2).Concat(all.GroupBy(i=>f.veinGroups[i].type).SelectMany(t=>t.OrderByDescending(i=>f.veinGroups[i].count).Where((_,i)=>i%4==0).Take(2))).Distinct().Take(8).ToArray();
                foreach(int g in groups){
                    if(fields>=wanted)break;
                    var kind=f.veinGroups[g].type;int k=turn++;var wish=Wish(k%5-1,1+k%3,k%4==3?2.6:1);
                    string name=$"{seed}/{p.id} {LDB.veins.Select((int)kind).Name} #{g} at {Math.Asin(f.veinGroups[g].pos.normalized.y)*180/Math.PI:0}° side {wish.Side} belt {k%3+1} x{wish.Tech}";
                    var ground=Read(f,g);var miner=Model(2301);var pole=Model(2201);MineSearch search=null;MinePlan[] made=null;List<List<MinePose>> plans=null;
                    double took=Timed(3,()=>{search=new MineSearch(ground,miner,g,kind,wish);plans=search.Run(()=>false);
                        made=plans.Select(q=>{var plan=search.Plan(q,wish.Tech,1,false);MinePower.Join(ground,plan,miner,pole,()=>false);search.Draw(plan,pole,"mine",GameConfig.gameVersion.ToFullString());return plan;}).ToArray();});
                    fields++;slowest=Math.Max(slowest,took);
                    if(plans.Count==0){Need(!string.IsNullOrEmpty(search.Why),name+": no plan and no reason");lines.Add($"{name}: {search.Why}, {search.Free} veins, {took:0.0} s");continue;}
                    for(int n=0;n<plans.Count;n++){
                        Check(w,paste,f,made[n],plans[n],name);Flow(w,f,made[n],search,wish,g,name);
                        Need(plans[n].All(m=>made[n].Poles.Any(q=>(q.At-m.Spot.At).magnitude<=pole.Cover)||ground.Nodes.Any(q=>(q.At-m.Spot.At).magnitude<=q.Cover)),name+": a machine is out of reach of every pole");
                    }
                    var best=made[search.Enough-1];var plans0=made;var held=new HashSet<MinePlan>();
                    void Wire(MinePlan option){Lead(option);Hold(option);}
                    void Lead(MinePlan option){
                        if(option.Sheet!=null)return;
                        MinePower.Join(ground,option,miner,pole,()=>false);
                        search.Draw(option,pole,"mine",GameConfig.gameVersion.ToFullString());
                    }
                    void Hold(MinePlan option){
                        if(!held.Add(option))return;
                        Check(w,paste,f,option,option.Miners,name);Flow(w,f,option,search,wish,g,name);
                    }
                    // What is built unless the player asks for more: no more machines than the veins take, each
                    // with ore of its own, and no pole.
                    var few=MineSearch.SelectPlan(plans.Select(q=>search.Plan(q,wish.Tech,1,false)),-1,null,()=>false,false);
                    MinePower.Join(ground,few,miner,null,()=>false);search.Draw(few,null,"mine",GameConfig.gameVersion.ToFullString());Check(w,paste,f,few,few.Miners,name);
                    Need(few.Miners.Count==best.Miners.Count&&few.Covered==best.Covered,$"{name}: {few.Miners.Count} machines by default, {best.Miners.Count} work the same veins");
                    foreach(var m in few.Miners)Need(m.Veins.Any(v=>few.Miners.All(o=>o==m||!o.Veins.Contains(v))),name+": a machine without ore of its own by default");
                    Need(few.Poles.Count+few.Towers.Count==0&&few.Sheet.buildings.All(b=>b.itemId!=2201),name+": poles nobody asked for");
                    tight.Add(few);
                    // Left to itself the search does as well as on the best of the four sides.
                    if(sides.Count<(wanted<10?1:6)&&(wish.Side<0||wanted>=10)){
                        MinePlan Free(int to){var s=new MineSearch(ground,miner,g,kind,Wish(to,k%3+1,wish.Tech));var all=s.Run(()=>false);return all.Count==0?null:MineSearch.SelectPlan(all.Select(q=>s.Plan(q,wish.Tech,1,false)),-1,null,()=>false,false);}
                        var auto=Free(-1);var sided=Enumerable.Range(0,4).Select(Free).Where(q=>q!=null).ToList();var top=MineSearch.Ranked(sided,false).First();
                        sides.Add((auto,top));Need(MineSearch.Ranked(new[]{auto,top},false).First()==auto,name+": one side does better than all of them together");lines.Add($"Sides {name}: {auto.Miners.Count} machines {auto.Lanes.Count} belts {auto.Area/auto.Rate:0.00} m² each, best side {top.Miners.Count} {top.Lanes.Count} {top.Area/top.Rate:0.00}");
                    }
                    var narrow=(search,wish);wish=Wish(wish.Side,k%3+1,wish.Tech,true);
                    double again=Timed(3,()=>{search=new MineSearch(ground,miner,g,kind,wish);plans=search.Run(()=>false);made=plans.Select(q=>search.Plan(q,wish.Tech,1,false)).ToArray();});slowest=Math.Max(slowest,again);
                    // The quick run holds only what is chosen against the paste tool, the long ones everything.
                    foreach(var option in made)if(wanted<10)Lead(option);else Wire(option);
                    var peak=MineSearch.SelectPlan(made,-1,Wire,()=>false,true);wide.Add(peak);
                    int limit=made.Min(m=>m.Sheet.buildings.Length);
                    var early=MineSearch.SelectPlan(made,limit,Wire,()=>false,true);
                    Need(early.Sheet.buildings.Length<=limit,name+": smaller, buildable plan ignored");
                    Need(peak.Covered>=best.Covered&&peak.Rate>=best.Rate-.01,name+": default lost ore");
                    Need(!made.Any(m=>m.Covered>=peak.Covered&&m.Rate>peak.Rate+.01),
                        $"{name}: default {peak.Miners.Count} miners at {peak.Rate:0}/min leaves a faster layout unused ({made.Max(m=>m.Rate):0}/min)");
                    double capacity=3600.0*wish.Belt.Speed/CargoPath.kCargoLength;
                    if(peak.Rate+peak.Blocked<=capacity+.01)
                        Need(peak.Lanes.Count==1,$"{name}: {peak.Lanes.Count} outlets for a single belt load of {peak.Rate:0}");
                    lines.Add($"Peak {name}: {peak.Miners.Count} miners, {peak.Rate:0}/min on {peak.Lanes.Count} outlets");
                    (search,wish)=narrow;made=plans0;
                    double each=ResourceSurvey.PerMinute(Model(2301).Period,10000,wish.Tech);var way=Plain(f,w,best,g,(int)Math.Floor(360.0*wish.Belt.Speed/each+1e-6));
                    // For the same ore never more machines than the plain way.
                    if(way.Count>0){int mostly=way[way.Count-1];int need=1+Enumerable.Range(0,made.Length).Where(i=>made[i].Covered>=mostly).DefaultIfEmpty(99).First();
                        Need(need<=way.Count,$"{name}: {need} machines for {mostly} veins, the plain way takes {way.Count}");checkedPlain++;own+=need;other+=way.Count;}
                    Need(made.Take(search.GreedyMachines).Any(m=>m.Covered>=search.GreedyVeins),$"{name}: the plain way takes {search.GreedyMachines} machines for {search.GreedyVeins} veins");
                    if(best.Covered<best.Free)missed.Add($"{name} {best.Covered} of {best.Free}");
                    lines.Add($"{name}: {best.Covered} of {best.Free} veins, {best.Miners.Count} machines (plain {search.GreedyMachines} for {search.GreedyVeins}), {best.Lanes.Count} belts {best.Length:0} m, {best.Poles.Count} poles, {best.Rate:0}/min{(best.Blocked>0?$" and {best.Blocked:0} blocked":"")}, up to {plans.Count}, {took:0.0} s");
                    machines+=best.Miners.Count;plain+=search.GreedyMachines;covered+=best.Covered;free+=best.Free;kinds.Add(kind);if(Far(g)>45)high++;
                }
            }
        }
        foreach(var l in lines)Console.WriteLine("  "+l);foreach(var o in Cosmos.Odd.Distinct().Take(6))Console.WriteLine("odd "+o);
        Need(fields>=wanted,"only "+fields+" fields");Need(high>0,"no field near a pole");Need(checkedPlain>fields/2,"the plain way was found on "+checkedPlain+" fields only");Need(slowest<3,"slowest "+slowest);Need(missed.Count==0,"veins are left over: "+string.Join("; ",missed));
        double small=tight.Sum(q=>q.Area),large=wide.Sum(q=>q.Area);Need(small<large*.6,$"the default takes {small:0} m², the most ore {large:0} m²");
        Console.WriteLine($"  default: {tight.Sum(q=>q.Miners.Count)} machines, {tight.Sum(q=>q.Length):0} m of belt, {small:0} m², {tight.Sum(q=>q.Rate):0}/min; most ore: {wide.Sum(q=>q.Miners.Count)} machines, {wide.Sum(q=>q.Length):0} m, {large:0} m², {wide.Sum(q=>q.Rate):0}/min");
        foreach(var k in new[]{EVeinType.Iron,EVeinType.Copper,EVeinType.Stone,EVeinType.Coal})Need(wanted<10||kinds.Contains(k),"no field of "+k);
        Console.WriteLine($"RESULT {fields} fields with ordinary miners, {high} above 45°, {machines} machines (plain way {plain}) for {covered} of {free} veins, slowest {slowest:0.0} s. For what the way of the check reaches {own} machines, it takes {other} itself, {checkedPlain} fields");
    }
    static MinePlan Line(PlanetFactory f,int g,MineWish wish,out MineSearch search){
        var ground=Read(f,g);var miner=Model(2301);var pole=Model(2201);search=new MineSearch(ground,miner,g,f.veinGroups[g].type,wish);var plans=search.Run(()=>false);if(plans.Count==0)return null;
        var worker=search;var plan=MineSearch.Ranked(plans.Select(poses=>worker.Plan(poses,wish.Tech,1,false)),wish.Full).First();MinePower.Join(ground,plan,miner,pole,()=>false);search.Draw(plan,pole,"mine",GameConfig.gameVersion.ToFullString());return plan;
    }
    // Ticked fields are planned one after the other, each round those before it,
    // from the same state of the planet. Then all are built in that order.
    public static void Batch(string seeds){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;Heights();
        // Three fields in a row, each within reach of the one before only.
        List<KeyValuePair<Vector3,float>> At(float x)=>new(){new(new Vector3(x,0,0),20),new(new Vector3(x+15,0,0),20)};
        var grid=At(0);int Apart(params float[] xs)=>MinePower.Apart(grid,xs.Select(At).ToList()).Count;
        Need(Apart(90,60,30)==0&&Apart(90,30)==1&&Apart(90,60)==2&&Apart(30)==0,"fields without a way to the grid are not counted");
        Need(MinePower.Apart(new(),new(){At(0)}).Count==1,"a planet without a grid joins a field");
        int fields=0,machines=0,alone=0,led=0,shared=0;
        foreach(var seed in seeds.Split(','))foreach(int kind in new[]{2316,2301}){
            var c=new Cosmos(Ground.Desc(int.Parse(seed),32,1));var p=c.D.galaxy.PlanetById(c.D.galaxy.birthPlanetId);c.D.history.blueprintLimit=1048576;
            var f=c.Factory(p);f.landed=true;var w=new Sim(c,f);var paste=new Paste(w);Bodies(f);foreach(int id in new[]{2316,2301,2201,2203})c.D.history.UnlockRecipe(LDB.items.Select(id).maincraft.ID);
            var ore=Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].count>0&&f.veinGroups[i].type!=EVeinType.Oil).ToArray();
            // The fields with the closest neighbours, and those neighbours.
            var pairs=ore.SelectMany(a=>ore.Where(b=>b>a).Select(b=>(a,b,far:(f.veinGroups[a].pos-f.veinGroups[b].pos).magnitude*200))).OrderBy(x=>x.far).Take(3).ToArray();
            var ticked=pairs.SelectMany(x=>new[]{x.a,x.b}).Distinct().ToArray();
            var near=f.veinGroups[ticked[0]].pos*200;var power=Enumerable.Range(0,24).Select(i=>Beside(near,Math.Sin(i*Math.PI/12)*60,Math.Cos(i*Math.PI/12)*60)).First(a=>p.data.QueryModifiedHeight(a)>Dry(p)+.2f);
            w.Build(f,2203,power);
            var machine=Model(kind);var wish=Wish(-1,3,1,kind==2301);wish.Ring=kind==2301;var plans=new List<(int Group,MinePlan Plan,List<MinePose> Poses)>();
            (MinePlan,List<MinePose>) One(int g,MineGround ground){
                var search=new MineSearch(ground,machine,g,f.veinGroups[g].type,wish);var all=search.Run(()=>false);if(all.Count==0)return (null,null);
                var plan=MineSearch.Ranked(all.Select(parts=>search.Plan(parts,1,1,false)),wish.Full).First();var poses=plan.Miners;MinePower.Join(ground,plan,machine,Model(2201),()=>false);search.Draw(plan,Model(2201),"mine",GameConfig.gameVersion.ToFullString());return (plan,poses);
            }
            foreach(int g in ticked){
                var (plan,poses)=One(g,Read(f,g,plans.Select(q=>(q.Plan,machine)).ToArray()));
                if(plan==null)continue;
                plans.Add((g,plan,poses));machines+=plan.Miners.Count;fields++;
                // The same field as if the others were not there, to see that they matter.
                var (own,_)=One(g,Read(f,g));
                var boxes=plans.Take(plans.Count-1).SelectMany(q=>q.Plan.Miners.SelectMany(m=>machine.Boxes.Select(m.Spot.Box)).Concat(MineSearch.Along(q.Plan)).Concat(q.Plan.Poles.SelectMany(s=>Model(2201).Boxes.Select(s.Box)))).ToArray();
                bool Hits(MinePlan q)=>q.Miners.SelectMany(m=>machine.Boxes.Select(m.Spot.Box)).Concat(MineSearch.Along(q)).Concat(q.Poles.SelectMany(s=>Model(2201).Boxes.Select(s.Box))).Any(b=>boxes.Any(o=>MineBox.Meet(b,o,0)));
                Need(!Hits(plan),$"{seed}: field {g} stands in one that was ticked before");if(Hits(own))alone++;
                if(own.Poles.Count>plan.Poles.Count)led++;
                var veins=new HashSet<int>(plans.Take(plans.Count-1).SelectMany(q=>q.Poses.SelectMany(m=>m.Veins)));if(plan.Miners.SelectMany(m=>m.Veins).Any(veins.Contains))shared++;
            }
            Need(plans.Count>2,$"{seed}: only {plans.Count} plans");
            var built=new List<int>();
            foreach(var q in plans){Check(w,paste,f,q.Plan,q.Poses,$"{seed}: ticked field {q.Group}");built.AddRange(Raise(w));}
            foreach(var q in plans)Need(q.Plan.Powered,$"{seed}: field {q.Group} is not joined to the grid, {q.Plan.Gap} m");
            var nets=built.Where(e=>f.entityPool[e].beltId==0).Select(e=>{var x=f.entityPool[e];return x.powerNodeId>0?f.powerSystem.nodePool[x.powerNodeId].networkId:f.powerSystem.consumerPool[x.powerConId].networkId;}).Distinct().ToArray();
            Need(nets.Length==1&&nets[0]>0,$"{seed}: the fields are in networks {string.Join(",",nets)}");
        }
        Need(alone+led>0,"no field takes notice of another, the check shows nothing");
        Console.WriteLine($"RESULT {fields} ticked fields, {machines} machines built one after the other, {alone} would have stood in each other, {led} save poles, {shared} share a vein");
    }
    // Measure the arc left empty around the ore, independent of belt direction
    // and of the order in which the planner added its machines.
    static double EmptyArc(Vector3 middle,MinePlan plan){
        var local=Quaternion.Inverse(Maths.SphericalRotation(middle,0));
        var angles=plan.Miners.Select(m=>local*m.Spot.At).Select(p=>Math.Atan2(p.x,p.z)).OrderBy(a=>a).ToArray();
        double gap=angles[0]+2*Math.PI-angles[angles.Length-1];
        for(int i=1;i<angles.Length;i++)gap=Math.Max(gap,angles[i]-angles[i-1]);
        return gap*180/Math.PI;
    }
    // The original output is still available when the balanced layout
    // needs a pole or a belt over the blueprint limit.
    static void RingLimits(){
        var strong=new MinePlan{Covered=10,Rate=750};
        strong.Miners.AddRange(new[]{new MinePose(),new MinePose()});
        var weak=new MinePlan{Covered=10,Rate=720,ShortMiners=1};
        weak.Miners.Add(new MinePose());
        var slow=new MinePlan{Covered=10,Rate=690,BelowRingRate=true};
        slow.Miners.Add(new MinePose());
        var options=new[]{slow,weak,strong};
        MinePlan Pick(int limit,Action<MinePlan> wire)=>MineSearch.SelectPlan(options,limit,wire,()=>false,true);
        Need(Pick(-1,null)==strong,"ring rejected the balanced plan");
        Need(Pick(1,null)==weak,"ring lost output at a blueprint limit");
        Need(Pick(-1,p=>p.Powered=p!=strong)==weak,"ring lost output to power");
        strong.Rate=weak.Rate;
        Need(Pick(-1,null)==strong,"ring kept a short reach on a tie");
    }
    // The three ways to fill a field side by side.
    public static void Rings(string seeds,int wanted){
        RingLimits();
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;Heights();
        var sums=new double[3,4];int fields=0,rings=0,wide=0,round=0,dense=0,six=0;
        foreach(var seed in seeds.Split(',')){
            var c=new Cosmos(Ground.Desc(int.Parse(seed),32,1));c.D.history.blueprintLimit=1048576;
            foreach(var p in c.D.galaxy.StarById(c.D.galaxy.birthStarId).planets.Where(p=>p.type!=EPlanetType.Gas)){
                var f=c.Factory(p);f.landed=true;var w=new Sim(c,f);var paste=new Paste(w);Bodies(f);
                foreach(int g in Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].count>0&&f.veinGroups[i].type!=EVeinType.Oil).Where((_,i)=>i%5==0)){
                    if(fields>=wanted)break;fields++;
                    var kinds=new MinePlan[3];string line=$"{seed}/{p.id} {f.veinGroups[g].type} #{g} {f.veinGroups[g].count} veins:";
                    for(int k=0;k<3;k++){
                        var wish=Wish(-1,3,1,k>0);wish.Ring=k==1;var ground=Read(f,g);var search=new MineSearch(ground,Model(2301),g,f.veinGroups[g].type,wish);var clock=Stopwatch.StartNew();var found=search.Run(()=>false);
                        if(found.Count==0){line+=" none";continue;}
                        var plan=MineSearch.SelectPlan(found.Select(q=>search.Plan(q,1,1,false)),-1,null,()=>false,k>0);var veins=plan.Miners.Select(m=>m.Veins.Length).OrderBy(x=>x).ToArray();
                        search.Draw(plan,null,"mine",GameConfig.gameVersion.ToFullString());Check(w,paste,f,plan,plan.Miners,line);
                        if(wish.Ring)Flow(w,f,plan,search,wish,g,line);
                        kinds[k]=plan;
                        sums[k,0]+=veins.Length;sums[k,1]+=plan.Length;sums[k,2]+=plan.Area;sums[k,3]+=plan.Rate;
                        line+=$"  | {veins.Length} ({string.Join(",",veins)}) {plan.Covered}/{plan.Free} {plan.Lanes.Count}b {plan.Area:0}m² {plan.Rate:0}/min {clock.Elapsed.TotalSeconds:0.0}s";
                    }
                    Console.WriteLine("  "+line);
                    MinePlan few=kinds[0],ring=kinds[1],most=kinds[2];Need(few!=null&&ring!=null&&most!=null,line+" not three plans");
                    Need(few.Covered==ring.Covered&&ring.Covered==most.Covered,line+" one way leaves veins over");
                    Need(ring.Rate+.01>=few.Rate&&most.Rate+.01>=ring.Rate,line+" more machines bring less ore");
                    var targets=new HashSet<int>(Read(f,g).Veins.Where(v=>v.Group==g&&v.Type==f.veinGroups[g].type&&!v.Taken&&v.Amount>0).Select(v=>v.Id));
                    var hands=ring.Miners.Select(m=>m.Veins.Where(targets.Contains).ToArray()).ToArray();
                    Need(hands.SelectMany(h=>h).Distinct().Count()==ring.Covered,line+" wrong ring coverage");
                    var shortHands=hands.Where(h=>h.Length<4).ToArray();
                    Need(ring.Stages().All(q=>q.ShortMiners==shortHands.Length)&&few.ShortMiners==0&&most.ShortMiners==0,line+" wrong short reach notice");
                    if(shortHands.Length>0){
                        // Prove an exception independently on these fixtures. The longest
                        // chord of the fan, plus both height tolerances, bounds the span.
                        var points=Read(f,g).Veins.Where(v=>targets.Contains(v.Id)).ToArray();
                        double dot=MinerComponent.kFanDot,r=MinerComponent.kFanRadius,h=MinerComponent.kMaxHeightShiftAllow;
                        double span2=Math.Max(r*r,4*r*r*(1-dot*dot))+4*h*h;
                        Need(points.Any(v=>points.Count(u=>(u.At-v.At).sqrMagnitude<=span2+.01)<4),line+" avoidable short reach in the ring");
                        Need(shortHands.All(hand=>hand.Any(v=>hands.Count(a=>a.Contains(v))==1)),line+" a short miner without exclusive ore");
                        Need(ring.Covered==targets.Count,line+" incomplete sparse field");
                        Console.WriteLine("    isolated ore requires a short reach: "+shortHands.Length);
                    }
                    six+=hands.Count(h=>h.Length>=6);
                    if(hands.Length>=4){
                        double gap=EmptyArc(f.veinGroups[g].pos,ring);wide++;
                        Console.WriteLine("    largest empty arc: "+gap.ToString("0.0")+" degrees");
                        // Allow awkward fields, but most rings should leave no third of a turn empty.
                        if(gap<=120){
                            round++;
                            // Complementary machines can share enough ore to beat the old three-vein quota.
                            if(hands.Length*3>ring.Covered&&hands.All(h=>h.Length>=4)&&ring.Rate>few.Rate)dense++;
                        }
                    }
                    if(ring.Miners.Count>few.Miners.Count)rings++;
                }
            }
        }
        Need(fields>=wanted&&rings>fields/2,$"only {rings} rings on {fields} fields");Need(sums[1,0]>sums[0,0]&&sums[1,0]<sums[2,0]&&sums[1,2]<sums[2,2],"a ring is not between the two others");
        Console.WriteLine("RESULT rings with at least four machines: "+wide+", within 120 degrees: "+round+", dense: "+dense);
        Need(dense>0,"no well-spaced ring exceeds one productive machine per three veins");
        Console.WriteLine("RESULT at least six target veins: "+six+" of "+sums[1,0]);
        Need(six*3>=sums[1,0]*2,"less than two thirds of the ring reach six veins");
        Need(round*2>wide,"at least half the rings leave a third of a turn empty");
        for(int k=0;k<3;k++)Console.WriteLine($"RESULT {new[]{"few","ring","most"}[k]}: {fields} fields, {sums[k,0]} machines, {sums[k,1]:0} m, {sums[k,2]:0} m², {sums[k,3]:0}/min");
    }
    // Every field of a planet ticked and built with one press, as the player does on a new one: all
    // planned first, each with those before it in place, then pasted one after the other.
    public static void Deploy(string seeds,int planets){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;Heights();
        int fields=0,placed=0;var bad=new List<string>();
        foreach(var seed in seeds.Split(','))for(int turn=0;turn<planets;turn++)foreach(var (kind,power) in new[]{(2301,false),(2301,true),(2316,false)}){bool full=kind==2301;
            var c=new Cosmos(Ground.Desc(int.Parse(seed),32,1));var all=c.D.galaxy.stars.SelectMany(s=>s.planets).Where(q=>q.type!=EPlanetType.Gas).ToArray();
            var lands=all.GroupBy(q=>q.theme).OrderBy(t=>t.Key).Select(t=>t.First()).ToArray();if(turn>=lands.Length)break;var p=lands[turn];c.D.history.blueprintLimit=1048576;
            var f=c.Factory(p);f.landed=true;var w=new Sim(c,f);var paste=new Paste(w);Bodies(f);
            string where=$"{seed}/{p.id} {LDB.themes.Select(p.theme).displayName} water {p.waterItemId} {(kind==2316?"large":"small")} {(full?"ring":"few")}{(power?", poles":"")}";
            var ore=Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].count>0&&f.veinGroups[i].type!=EVeinType.Oil).OrderBy(i=>f.veinGroups[i].type).ToArray();
            var machine=Model(kind);var wish=Wish(-1,3,1,full);wish.Ring=full;var pole=power?Model(2201):null;var far=power?Model(2202):null;var plans=new List<(int Group,MinePlan Plan,List<MinePose> Poses)>();int none=0;
            foreach(int g in ore){
                fields++;
                var ground=new MineGround(200,p.realRadius,f.veinGroups[g].pos);foreach(var b in plans)ground.Reserve(b.Plan,machine,pole,far);
                if(p.id==c.D.galaxy.birthPlanetId&&c.D.history.SpaceCapsuleExist())ground.Capsule=p.birthPoint; // as MineView.ReadGround
                foreach(var _ in ground.Read(f,ByModel)){}ground.Terrain(p.data,Dry(p));ground.Index();
                var search=new MineSearch(ground,machine,g,f.veinGroups[g].type,wish);var found=search.Run(()=>false);
                var plan=found.Count==0?null:MineSearch.SelectPlan(found.Select(q=>search.Plan(q,1,1,false)),-1,power?x=>MinePower.Join(ground,x,machine,pole,()=>false,far):null,()=>false,full);
                if(plan==null){none++;bad.Add($"{where} field {g} {f.veinGroups[g].type}, {f.veinGroups[g].count} veins: no plan, {search.Why}, free {search.Free}");continue;}
                var poses=plan.Miners;if(!power)MinePower.Join(ground,plan,machine,null,()=>false);search.Draw(plan,pole,"mine",GameConfig.gameVersion.ToFullString(),far);plans.Add((g,plan,poses));
            }
            int stood=0;
            foreach(var q in plans)try{Check(w,paste,f,q.Plan,q.Poses,$"field {q.Group} {f.veinGroups[q.Group].type}");Raise(w);stood++;}
                catch(Exception ex){bad.Add($"{where} {ex.Message}, nearest other field {ore.Where(o=>o!=q.Group).Min(o=>(f.veinGroups[o].pos-f.veinGroups[q.Group].pos).magnitude*200):0} m");}
            placed+=stood;Console.WriteLine($"  {where}: {ore.Length} fields, {plans.Count} planned, {stood} stand, {plans.Sum(q=>q.Plan.Miners.Count)} machines, {plans.Count(q=>q.Plan.Wet+q.Plan.WetPoles>0)} wet");
        }
        foreach(var b in bad.Take(60))Console.WriteLine("  BAD "+b);
        Need(bad.Count==0,$"{bad.Count} of {fields} fields do not stand, {bad.FirstOrDefault()}");
        Console.WriteLine($"RESULT {placed} of {fields} fields stand");
    }
    // The numbers behind the plan, where real fields seldom ask for them: ground
    // that rises, veins high and low, boxes at any place, two ores in one field.
    public static void Rules(string seed){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;Heights();
        var c=new Cosmos(Ground.Desc(int.Parse(seed),32,1));var p=c.D.galaxy.PlanetById(c.D.galaxy.birthPlanetId);c.D.history.blueprintLimit=1048576;
        var f=c.Factory(p);f.landed=true;var w=new Sim(c,f);var paste=new Paste(w);Bodies(f);
        int g=Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type==EVeinType.Iron).OrderByDescending(i=>f.veinGroups[i].count).First();
        // The game looks for veins only in the blocks that hold one of its 17 points. Every place the
        // planner takes a vein from has to be in one, as the game's own search marks them.
        {var logic=p.physics.nearColliderLogic;var any=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
            var marks=(int[])typeof(NearColliderLogic).GetField("activeColHashes",any).GetValue(logic);var many=typeof(NearColliderLogic).GetField("activeColHashCount",any);
            var luck=new System.Random(5);var hits=new int[256];float Roll()=>(float)(luck.NextDouble()*2-1);
            foreach(int model in new[]{2301,2316}){var m=Model(model);int inside=0,unseen=0;
                for(int n=0;n<200000;n++){
                    // Slivers lie where blocks meet on the edges of the cube, so half the places are there.
                    var way=new Vector3(Roll(),Roll(),Roll());if(n%2==0){way=new Vector3(luck.Next(2)*2-1,(luck.Next(11)-5)*.2f+Roll()*.04f,luck.Next(2)*2-1+Roll()*.04f);if(n%3==1)way=new Vector3(way.y,way.x,way.z);if(n%3==2)way=new Vector3(way.x,way.z,way.y);}
                    var up=way.normalized;if(up.sqrMagnitude<.5f)continue;
                    var ahead=Vector3.Cross(up,new Vector3(Roll(),Roll(),Roll()));if(ahead.sqrMagnitude<.01f)continue;ahead=ahead.normalized;
                    var spot=new MineSpot{At=up*200.2f,Up=up,Forward=ahead,Right=Vector3.Cross(up,ahead).normalized};
                    var vein=(spot.At-ahead*(model==2316?10:5)+(ahead*Roll()+spot.Right*Roll())*(model==2316?8:5)).normalized*200;
                    if(MineGround.Covers(m,spot,vein)!=MineGround.Reach.In)continue;inside++;
                    logic.GetVeinsInAreaNonAlloc(spot.At-ahead*(model==2316?10:1.2f),model==2316?18:12,ref hits);
                    bool game=marks.Take((int)many.GetValue(logic)).Contains(PlanetPhysics.HashPhysBlock(vein));if(!game)unseen++;
                    Need(MineGround.Seen(m,spot,vein)==game,$"a vein at {vein} of a {model} at {spot.At}: the game {(game?"sees":"misses")} it");
                }
                Console.WriteLine($"  machine {model}: the game misses {unseen} of {inside} veins in reach");Need(inside>20000,"too few places tried");}}
        // Upgrading the belt must not take miners away from an otherwise
        // unchanged patch or reduce the ore delivered per minute.
        foreach(int i in Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type is EVeinType.Copper or EVeinType.Iron).Take(6)){
            MinePlan prev=null,prevRing=null;
            for(int grade=1;grade<=3;grade++){
                var current=Line(f,i,Wish(-1,grade,1.4,true),out _);
                Need(current!=null,$"field {i}: missing grade {grade}");
                if(prev!=null)Need(current.Covered>=prev.Covered&&current.Rate+.01>=prev.Rate,
                    $"field {i}: belt upgrade to {grade} dropped output from {prev.Rate} to {current.Rate}");
                prev=current;
                var circle=Wish(-1,grade,1.4,true);circle.Ring=true;
                var ring=Line(f,i,circle,out _);
                Need(ring!=null&&ring.Covered==current.Covered&&ring.Rate<=current.Rate+.01,$"field {i}: inconsistent ring at grade {grade}");
                if(prevRing!=null)Need(ring.Covered>=prevRing.Covered&&ring.Rate+.01>=prevRing.Rate,
                    $"field {i}: belt upgrade to {grade} dropped ring output from {prevRing.Rate} to {ring.Rate}");
                Console.WriteLine($"  Field {i} belt {grade}: ring {ring.Rate:0}/min, maximum {current.Rate:0}/min");
                prevRing=ring;
            }
        }
        // All of it under water: the player lays foundations, so the plan is as good as on dry ground and says who needs them.
        foreach(int i in Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type is EVeinType.Iron or EVeinType.Copper)){MineSearch Ask(float dry){var gr=Read(f,i);gr.Terrain(p.data,dry);return new MineSearch(gr,Model(2301),i,f.veinGroups[i].type,Wish(-1,3,1));}
            var land=Ask(0);var sea=Ask(999);var a=land.Run(()=>false);var b=sea.Run(()=>false);Need(a.Count>0&&b.Count==a.Count,$"field {i}: {b.Count} plans under water, {a.Count} on land");
            var q=sea.Plan(b[sea.Enough-1],1,1,false);var r=land.Plan(a[land.Enough-1],1,1,false);Need(q.Covered==r.Covered&&q.Miners.Count==r.Miners.Count,$"field {i}: {q.Covered} veins under water, {r.Covered} on land");
            Need(q.Wet==q.Miners.Count&&r.Wet==0,$"field {i}: {q.Wet} and {r.Wet} of {q.Miners.Count} machines need foundations");}
        // Partly under water: as much ore as ever, and few machines and poles in it.
        int wet=0,dryPart=0,wetPoles=0;foreach(int i in Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type is EVeinType.Iron or EVeinType.Copper or EVeinType.Stone or EVeinType.Coal)){var gr=Read(f,i);
            var tops=gr.Veins.Where(v=>v.Group==i).Select(v=>p.data.QueryModifiedHeight(v.At)).OrderBy(x=>x).ToArray();gr.Terrain(p.data,tops[tops.Length/2]);
            var part=new MineSearch(gr,Model(2301),i,f.veinGroups[i].type,Wish(-1,3,1));var layouts=part.Run(()=>false).Select(r=>part.Plan(r,1,1,false)).ToList();var q=layouts[part.Enough-1];var peak=MineSearch.Ranked(layouts,true).First();
            MinePower.Join(gr,peak,Model(2301),Model(2201),()=>false);
            Need(peak.Covered>=q.Covered&&peak.Rate>=q.Rate&&peak.WetPoles==peak.Poles.Count(s=>!gr.Dry(s,Model(2201))),"wrong shore plan");
            MinePower.Join(gr,q,Model(2301),Model(2201),()=>false);wet+=q.Wet;dryPart+=q.Miners.Count-q.Wet;wetPoles+=q.WetPoles;}
        Need(wet>0&&dryPart>0,"no field is partly under water");Need(wetPoles<20,$"{wetPoles} poles in the water, the shore is as good");
        Console.WriteLine($"  partly under water: {wet} of {wet+dryPart} machines and {wetPoles} poles need foundations");
        // Ore on the bottom of a sea, as on water worlds: foundations lift it, and only then a plan holds.
        foreach(int i in Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type==EVeinType.Iron)){var gr=Read(f,i);for(int v=0;v<gr.Veins.Count;v++)if(gr.Veins[v].Group==i){var x=gr.Veins[v];x.At=x.At.normalized*198.5f;gr.Veins[v]=x;}gr.Index();
            var sunk=new MineSearch(gr,Model(2301),i,EVeinType.Iron,Wish(-1,3,1));Need(sunk.Run(()=>false).Count==0&&sunk.Why.Contains("水面以下"),$"field {i} lies under water, but: {sunk.Why}");}
        // One machine digs more than the belt takes: the others get belts of their own.
        int tight=0;foreach(int i in Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type==EVeinType.Iron)){
            var full=Line(f,i,Wish(1,1,2.6,true),out _);if(full==null||full.Blocked<=0)continue;tight++;
            Need(full.Covered==full.Free,$"field {i}: {full.Blocked:0} blocked on one belt, {full.Covered} of {full.Free} veins");}
        Need(tight>0,"no belt was full");
        var dice=new System.Random(7);float Any(double low,double high)=>(float)(low+(high-low)*dice.NextDouble());
        var ground=Read(f,g);var miner=Model(2301);var desc=LDB.items.Select(2301).prefabDesc;int yes=0,no=0,high=0;
        for(int i=0;i<15000;i++){
            var spot=MineSpot.Of(f.veinGroups[g].pos,200.2f,Any(0,360));var vein=spot.Place(new Vector3(Any(-9,9),0,Any(-11,3)));float rise=Any(-3,3);
            var pose=new Pose(spot.At,Maths.SphericalRotation(spot.At,spot.Yaw));bool near=MinerComponent.IsTargetVeinInRange(vein,pose,desc);
            var said=MineGround.Covers(miner,spot,vein+spot.Up*rise);bool tall=Math.Abs(Vector3.Dot(vein+spot.Up*rise-spot.At,spot.Up))>2;
            if(said==MineGround.Reach.In){yes++;Need(near&&!tall,$"a vein {vein-spot.At} out of reach is counted, {rise} m high");}
            if(said==MineGround.Reach.Out){no++;if(near)high++;Need(!near||tall,$"a vein in reach is left out, {rise} m high");}}
        Need(yes>1000&&no>1000&&high>300,$"{yes} veins in reach, {no} out, {high} of them only by their height");
        // the same field with the ground up to a metre higher
        var data=ground.Heights;for(int i=0;i<data.heightData.Length;i++)data.heightData[i]=(ushort)(data.heightData[i]+(i*7919L%97)*1.2);
        int over=0,hills=0;
        for(int i=0;i<2500;i++){
            var v=ground.Veins[dice.Next(ground.Veins.Count)];var spot=MineSpot.Of(MineSpot.Of(v.At,200.2f,0).Place(new Vector3(Any(-2,2),0,Any(-2,2))),200.2f,0);float lift=ground.Lift(spot);if(lift<0)continue;
            float hill=Math.Max(0,data.QueryModifiedHeight(spot.At)-200.2f);
            // the game asks for the ground under the belt, which is the same place at any height
            bool Hit(float up,float more=0)=>ground.Veins.Any(o=>o.Ball>0&&(o.At+o.At.normalized*o.BallUp-(spot.At+spot.Up*(up+hill+.4f))).magnitude<o.Ball+.5f+more);
            Need(!Hit(lift),"a belt runs through a vein");if(lift>.2f){over++;if(hill>.2f)hills++;Need(Hit(lift-.05f,.08f),$"a belt {lift} m high could run lower");}}
        Need(over>200&&hills>80,$"{over} places above a vein, {hills} of them on a hill");
        int old=ground.Walls.Count;for(int n=0;n<300;n++){var at=MineSpot.Of(MineSpot.Of(f.veinGroups[g].pos,200.2f,0).Place(new Vector3(Any(-30,30),0,Any(-30,30))),200.2f,Any(0,360));
            // some along the axes, where the ends of a long box are next to another cell of the index
            ground.Walls.Add(n%2==0?new MineBox{At=at.At,X=Vector3.right,Y=Vector3.up,Z=Vector3.forward,Half=new Vector3(.1f,.1f,Any(1,4))}:new MineBox{At=at.Place(new Vector3(0,Any(-1,3),0)),X=at.Right,Y=at.Up,Z=at.Forward,Half=new Vector3(Any(.2,3),Any(.2,3),Any(.2,3))});}
        ground.Index();int shut=0,edge=0;var walls=ground.Walls.Skip(old).Concat(ground.Walls.Take(old).Where(b=>(b.At-ground.Middle).magnitude<b.Round+45)).ToArray();
        for(int i=0;i<24000;i++){var spot=MineSpot.Of(MineSpot.Of(f.veinGroups[g].pos,200.2f,0).Place(new Vector3(Any(-30,30),0,Any(-30,30))),200.2f,0);float up=Any(0,2);
            if(i%2==0){var end=ground.Walls[old+i/4%150*2];var to=end.At+end.Z*((end.Half.z+Any(0,.22))*(i%4-1));spot=MineSpot.Of(to,to.magnitude-.2f,0);up=0;}
            var ball=spot.At+spot.Up*(up+.2f);
            bool hit=walls.Any(b=>b.Near(ball,.23f));if(hit)shut++;if(hit&&!walls.Any(b=>b.Near(ball,.02f)))edge++;Need(!hit||!ground.Passes(spot,up),"a belt runs through a wall");}
        Need(shut>400&&edge>100,$"{shut} places in a wall, {edge} at its side");
        // Two pieces of belt side by side, and two that cross.
        {var here=MineSpot.Of(f.veinGroups[g].pos,200.2f,0);MineFeed Way(float x0,float x1)=>new MineFeed{Spots=Enumerable.Range(0,4).Select(i=>MineSpot.Of(here.Place(new Vector3(x0+(x1-x0)*i/3,0,i*1.25f)),200.2f,0)).ToArray()};
        Need(Way(0,0).Apart(Way(1.25f,1.25f))&&!Way(0,2).Apart(Way(2,0))&&!Way(0,0).Apart(Way(2,.5f)),"belts that cross are taken for apart");}
        // A vein right under the first piece of a machine's belt, or a little beside it.
        int turned=0;{var ask=Wish(-1,3,1);
        foreach(var t in new[]{EVeinType.Iron,EVeinType.Copper,EVeinType.Stone,EVeinType.Coal}){int at=Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type==t).OrderByDescending(i=>f.veinGroups[i].count).First();
            foreach(var m in Line(f,at,ask,out _).Miners)foreach(float off in new[]{1.55f,1.8f,2.1f}){
                int id=Pool(f.veinPool,f.veinCursor,x=>x.id).First(v=>v.groupIndex==at).id;var was=f.veinPool[id].pos;var there=m.Spot.Place(new Vector3(0,0,2.77f+off));
                Move(f,id,there.normalized*was.magnitude);var next=Line(f,at,ask,out var found);
                if(next!=null){turned++;Check(w,paste,f,next,next.Miners,"a vein in front of a machine");Flow(w,f,next,found,ask,at,"a vein in front of a machine");}
                Move(f,id,was);}}
        Need(turned>20,"only "+turned+" plans around a vein in front of a machine");}
        // Every fourth vein is of another kind: a machine with both is turned down.
        var ids=Pool(f.veinPool,f.veinCursor,x=>x.id).Where(v=>v.groupIndex==g).Select(v=>v.id).ToArray();var kind=f.veinGroups[g].type;
        for(int i=0;i<ids.Length;i+=4)f.veinPool[ids[i]].type=EVeinType.Titanium;
        var wish=Wish(-1,3,1);var plan=Line(f,g,wish,out var search);Need(plan!=null,"no plan between two ores: "+search.Why);Check(w,paste,f,plan,plan.Miners,"two ores");Flow(w,f,plan,search,wish,g,"two ores");
        foreach(int i in ids)f.veinPool[i].type=kind;
        Console.WriteLine($"RESULT rules: {yes} veins in reach, {over} places above a vein, {shut} in a wall, {turned} plans around a vein in front of a machine");
    }
    // The paste tool finds a vein by its body.
    static void Move(PlanetFactory f,int id,Vector3 to){
        f.planet.physics.RemoveColliderData(f.veinPool[id].colliderId);f.veinPool[id].colliderId=0;f.veinPool[id].pos=to;
        foreach(var c in PlanetFactory.PrefabDescByModelIndex[f.veinPool[id].modelIndex].colliders)f.veinPool[id].colliderId=f.planet.physics.AddColliderData(c.BindToObject(id,f.veinPool[id].colliderId,EObjectType.Vein,to,Quaternion.FromToRotation(Vector3.up,to.normalized)));
    }
    // Buildings on the belt and on the machines, rows of belts and poles, a
    // side that is walled off, a place the game has turned down.
    public static void Near(string seed){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;Heights();
        var c=new Cosmos(Ground.Desc(int.Parse(seed),32,1));var p=c.D.galaxy.PlanetById(c.D.galaxy.birthPlanetId);c.D.history.blueprintLimit=1048576;
        var f=c.Factory(p);f.landed=true;var w=new Sim(c,f);var paste=new Paste(w);Bodies(f);MineSearch search;
        int Best(EVeinType t,int skip=0)=>Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type==t).OrderByDescending(i=>f.veinGroups[i].count).Skip(skip).First();
        int beside=0;
        foreach(int near in new[]{2103,2303,2201,2001})foreach(bool onBelt in new[]{false,true}){
            int g=Best(near==2103||near==2201?EVeinType.Stone:EVeinType.Copper,onBelt?1:2);var wish=Wish(-1,2,1);var before=Line(f,g,wish,out search);Need(before!=null,"no plan on field "+g);
            var at=onBelt?before.Knots[before.Lanes[0].Outlet].Spot.At:before.Miners[0].Spot.At;int made=w.Build(f,near,at);
            var after=Line(f,g,wish,out search);Need(after!=null,$"field {g} beside {near}: {search.Why}");
            Check(w,paste,f,after,after.Miners,$"field {g} beside {LDB.items.Select(near).name}");Flow(w,f,after,search,wish,g,$"field {g} beside {LDB.items.Select(near).name}");beside++;
            f.RemoveEntityWithComponents(made,false);
        }
        // A row of belts, or of poles, along each side of a field, or a belt
        // three metres inside its last vein.
        foreach(var t in new[]{EVeinType.Iron,EVeinType.Copper,EVeinType.Stone,EVeinType.Coal})foreach(var (row,inside) in new[]{(2001,false),(2001,true),(2201,false)})for(int side=0;side<4;side++){
            int g=Best(t);var here=MineSpot.Of(f.veinGroups[g].pos,200.2f,Heading[side]);float edge=Read(f,g).Veins.Where(v=>v.Group==g).Max(v=>Vector3.Dot(v.At-here.At,here.Forward));
            float step=row!=2001?10:inside?2.1f:1.25f;var made=new List<int>();for(float x=-25;x<=25;x+=step)made.Add(w.Build(f,row,here.Place(new Vector3(x,0,inside?edge-3:edge+2.1f+side*.3f)).normalized*200.2f));
            if(row==2001)for(int i=1;i<made.Count;i++)f.WriteObjectConn(made[i-1],0,true,made[i],1);
            foreach(int to in new[]{side,-1}){var wish=Wish(to,3,1);var after=Line(f,g,wish,out search);string name=$"field {g} with a row of {LDB.items.Select(row).name}{(inside?" inside":"")} on side {side}, out on {to}";
                if(after==null){Need(to>=0&&row==2001,name+": "+search.Why);continue;}
                Check(w,paste,f,after,after.Miners,name);Flow(w,f,after,search,wish,g,name);beside++;}
            foreach(int id in made)f.RemoveEntityWithComponents(id,false);}
        // A belt where a pole would stand, one piece on each side of it.
        foreach(var t in new[]{EVeinType.Iron,EVeinType.Copper,EVeinType.Stone,EVeinType.Coal}){int g=Best(t);var wish=Wish(-1,3,1);var before=Line(f,g,wish,out search);Need(before.Poles.Count>0,"no pole on field "+g);
            foreach(int yaw in new[]{0,90}){var spot=MineSpot.Of(before.Poles[0].At,200.2f,yaw);int a=w.Build(f,2001,spot.Place(new Vector3(0,0,-1)).normalized*200.2f),b=w.Build(f,2001,spot.Place(new Vector3(0,0,1)).normalized*200.2f);f.WriteObjectConn(a,0,true,b,1);
                var after=Line(f,g,wish,out search);string name=$"field {g} with a belt where its pole was";Need(after!=null,name+": "+search.Why);Check(w,paste,f,after,after.Miners,name);Flow(w,f,after,search,wish,g,name);beside++;
                f.RemoveEntityWithComponents(a,false);f.RemoveEntityWithComponents(b,false);}}
        // Belts that are ordered and not built yet are read as well.
        {int g=Best(EVeinType.Iron);var here=MineSpot.Of(f.veinGroups[g].pos,200.2f,0);var made=new List<int>();int none=Read(f,g).Runs.Count;
            for(int i=0;i<3;i++){var c1=default(PrebuildData);c1.protoId=2001;c1.modelIndex=(short)LDB.items.Select(2001).ModelIndex;c1.pos=c1.pos2=here.Place(new Vector3(i*1.25f,0,20)).normalized*200.2f;c1.rot=c1.rot2=Maths.SphericalRotation(c1.pos,0);c1.InitParametersArray(0);made.Add(f.AddPrebuildDataWithComponents(c1));}
            for(int i=1;i<3;i++)f.WriteObjectConn(-made[i-1],0,true,-made[i],1);
            int runs=Read(f,g).Runs.Count-none;Need(runs==2,runs+" of 2 ordered belts are read");
            // A link to a belt that is gone.
            f.prebuildConnPool[made[2]*16]=-(made[2]+1);runs=Read(f,g).Runs.Count-none;Need(runs==2,"a belt runs to a place where nothing is");f.prebuildConnPool[made[2]*16]=0;foreach(int id in made)f.RemovePrebuildWithComponents(id);}
        // A piece of belt the game has turned down: the next plan keeps off it.
        {int g=Best(EVeinType.Coal);var wish=Wish(-1,2,1);var before=Line(f,g,wish,out search);var bad=before.Knots[before.Lanes[0].Outlet-2].Spot;
        // Poles seldom come near an outlet, so ask the planner itself what they keep off.
        foreach(var l in before.Lanes){var end=before.Knots[l.Outlet].Spot;Need(MineSearch.Along(before).Any(b=>b.Near(end.At+end.Forward*2.2f+end.Up*.2f,.1f)),"poles may stand in front of an outlet");}
        var ground=Read(f,g);ground.Refused.Add(new KeyValuePair<Vector3,Vector3>(bad.At,bad.Forward));search=new MineSearch(ground,Model(2301),g,EVeinType.Coal,wish);
        var plan=search.Plan(search.Run(()=>false).Last(),1,1,false);Need(plan.Knots.All(k=>(k.Spot.At-bad.At).magnitude>1.9),"the plan runs a belt again where the game has said no");}
        // Walls right behind the last vein: the belt takes another side, and
        // says so when there is none. So thick that no machine works from behind them.
        {int g=Best(EVeinType.Coal);MineSearch Shut(int side,float far,params int[] walls){var ground=Read(f,g);
            foreach(int wall in walls){var here=MineSpot.Of(f.veinGroups[g].pos,200.2f,Heading[wall]);float edge=ground.Veins.Where(v=>v.Group==g).Max(v=>Vector3.Dot(v.At-here.At,here.Forward));
                ground.Walls.Add(new MineBox{At=here.Place(new Vector3(0,0,edge+far+4.5f)),X=here.Right,Y=here.Up,Z=here.Forward,Half=new Vector3(60,8,5)});}
            ground.Index();return new MineSearch(ground,Model(2301),g,EVeinType.Coal,Wish(side,2,1));}
        var shut=Shut(1,1.3f,1);Need(shut.Run(()=>false).Count==0&&shut.Why.Contains("这一侧"),"a belt runs through the wall in the east");
        shut=Shut(-1,1.3f,1,2);Need(shut.Run(()=>false).Count>0&&(shut.Side==0||shut.Side==3),"side "+shut.Side+" is taken, east and south are shut");
        shut=Shut(-1,1.3f,0,1,2,3);Need(shut.Run(()=>false).Count==0&&shut.Why!="","a belt gets out of a closed field");
        shut=Shut(-1,4.4f,0,1,2,3);Need(shut.Run(()=>false).Count==0&&shut.Why.Contains("哪一侧"),"a belt ends in front of a wall, nothing can be joined to it: "+shut.Why);}
        Console.WriteLine($"RESULT {beside} plans beside buildings and rows of them");
    }
    // The ore of four fields counted at the ends of their belts.
    public static void Haul(string seed,double tech){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;Heights();
        var c=new Cosmos(Ground.Desc(int.Parse(seed),32,1));var p=c.D.galaxy.PlanetById(c.D.galaxy.birthPlanetId);c.D.history.blueprintLimit=1048576;c.D.history.miningSpeedScale=(float)tech;
        var f=c.Factory(p);f.landed=true;var w=new Sim(c,f);var paste=new Paste(w);Bodies(f);MineSearch search;
        int Best(EVeinType t,int skip=0)=>Enumerable.Range(1,f.veinGroups.Length-1).Where(i=>f.veinGroups[i].type==t).OrderByDescending(i=>f.veinGroups[i].count).Skip(skip).First();
        var fields=new[]{(g:Best(EVeinType.Iron),tier:1),(g:Best(EVeinType.Copper),tier:2),(g:Best(EVeinType.Stone),tier:3),(g:Best(EVeinType.Coal),tier:1)};
        var runs=new List<(string name,double plan,int[] ends,int item,long[] got)>();var ids=new List<int>();int turn=0;
        foreach(var x in fields){
            var dry=Enumerable.Range(0,24).Select(i=>Beside(f.veinGroups[x.g].pos,Math.Sin(i*Math.PI/12)*45,Math.Cos(i*Math.PI/12)*45)).First(a=>p.data.QueryModifiedHeight(a)>Dry(p)+.2f);
            w.Build(f,2203,dry);var wish=Wish(turn,x.tier,tech,turn>1);string name=$"{(turn>1?"most ore, ":"")}{LDB.veins.Select((int)f.veinGroups[x.g].type).Name} side {turn} belt {x.tier}";
            var plan=Line(f,x.g,wish,out search);Need(plan!=null,name+": "+search.Why);Check(w,paste,f,plan,plan.Miners,name);Flow(w,f,plan,search,wish,x.g,name);
            Need(plan.Powered&&plan.Gap==0,$"{name}: not joined to the grid, {plan.Gap} m");
            var built=Raise(w,turn++%2==1);ids.AddRange(built);
            for(int i=0;i<plan.Miners.Count;i++){var m=f.factorySystem.minerPool[f.entityPool[built[i]].minerId];Need(m.insertTarget>0&&f.entityPool[m.insertTarget].beltId>0,$"{name}: machine {i} sends its ore nowhere");
                int net=f.powerSystem.consumerPool[f.entityPool[built[i]].powerConId].networkId;Need(net>0&&f.powerSystem.netPool[net].generators.Count>0,$"{name}: machine {i} has no power");}
            var ends=plan.Lanes.Select(l=>f.entityPool[built[plan.Miners.Count+l.Outlet]].beltId).ToArray();
            runs.Add((name+$", {plan.Miners.Count} machines, {plan.Lanes.Count} belts, {plan.Blocked:0} blocked",plan.Rate,ends,LDB.veins.Select((int)f.veinGroups[x.g].type).MiningItem,new long[1]));
        }
        LDB.items.Select(2203).prefabDesc.genEnergyPerTick=2000000000L;for(int i=1;i<f.powerSystem.genCursor;i++)f.powerSystem.genPool[i].genEnergyPerTick=2000000000L;
        const int warm=3*3600,time=5*3600;
        for(int i=0;i<warm+time;i++){c.Step();foreach(var r in runs)foreach(int b in r.ends){int item=f.cargoTraffic.TryPickItemAtRear(b,0,null,out byte pile,out byte _);if(item==0)continue;Need(item==r.item,$"{r.name}: item {item} comes out");if(i>=warm)r.got[0]+=pile;}}
        Need(Cosmos.Odd.Count(o=>o.StartsWith("tick"))==0,string.Join("\n",Cosmos.Odd));
        foreach(var r in runs){double rate=r.got[0]*3600.0/time;Console.WriteLine($"  {r.name}: {rate:0} of {r.plan:0} a minute at the ends");}
        foreach(var r in runs){double rate=r.got[0]*3600.0/time;Need(rate>=r.plan*.98&&rate<=r.plan*1.02,$"{r.name}: {rate:0} a minute come out, planned {r.plan:0}");}
        Console.WriteLine($"RESULT hauled {runs.Count} fields");
    }
}
// The routes of a sheet that Workers hands on have no part in this.
namespace FactoryCompass{internal static class Layout{internal static Func<IDisposable> ShareRouting()=>()=>null;}}
