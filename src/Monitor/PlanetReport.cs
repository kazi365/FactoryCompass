using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {
        sealed class Report {
            public int Planet,Item,Sources,Destinations;
            public long Make,Use,Supply,Request,Inventory;
            public string Name;
        }

        static FactoryProductionStat Stats(PlanetFactory f){
            if(f==null||!World.Playing||GameMain.data.statistics==null||GameMain.data.statistics.production==null)return null;
            var pool=GameMain.data.statistics.production.factoryStatPool;
            return pool!=null&&f.index>=0&&f.index<pool.Length?pool[f.index]:null;
        }
        static Report Measure(PlanetFactory f,int item){
            var v=new Report{Item=item,Planet=f.planetId,Name=f.planet.displayName};
            var pool=Stats(f);
            if(pool==null||pool.productPool==null||pool.productIndices==null||item<=0||item>=pool.productIndices.Length)return v;
            int ix=pool.productIndices[item];
            if(ix<=0||ix>=pool.productCursor||ix>=pool.productPool.Length)return v;
            var st=pool.productPool[ix];
            if(st==null||st.itemId!=item||st.total==null||st.total.Length<4)return v;
            // FactoryProductionStat.GameTick updates level 1 every six ticks
            // over 600 bins. Consumption is in the second half of total[].
            v.Make=st.total[1];v.Use=st.total[1+st.total.Length/2];v.Inventory=st.storageCount;
            return v;
        }
        void OpenFactoryMonitor(){
            worldFilter.text="";diagnosticsUi.WorldTab=0;Top("worlds");
            OpenScan();
        }
        IEnumerator<int> worldRead;
        WeakReference reportSession;
        void ReadWorlds(){
            if(worldRead!=null)worldRead.Dispose();
            reportSession=SessionRef();
            worldRead=World.Playing?WorldSample().GetEnumerator():null;
            diagnosticsUi.WorldRows.Clear();
        }
        IEnumerable<int> WorldSample(){
            var rows=new List<Report>();
            var data=GameMain.data;
            for(int i=0;i<data.factoryCount&&i<data.factories.Length;i++){
                yield return 0;
                var f=data.factories[i];if(f==null||f.planet==null)continue;
                var pool=Stats(f);var list=new Dictionary<int,Report>();
                if(pool!=null&&pool.productPool!=null)for(int j=1;j<pool.productCursor;j++){
                    if((j&15)==1)yield return 0;
                    var stat=pool.productPool[j];if(stat!=null&&stat.itemId>0)list[stat.itemId]=Measure(f,stat.itemId);
                }
                var tr=f.transport;
                if(tr!=null&&tr.stationPool!=null)for(int j=1;j<tr.stationCursor;j++){
                    if((j&15)==1)yield return 0;
                    var station=tr.stationPool[j];
                    if(station==null||station.id!=j||station.storage==null)continue;
                    foreach(var slot in station.storage){
                        if(slot.itemId<=0)continue;
                        Report v;if(!list.TryGetValue(slot.itemId,out v))list[slot.itemId]=v=Measure(f,slot.itemId);
                        if(slot.remoteLogic==ELogisticStorage.Supply){v.Supply+=slot.count;v.Sources++;}
                        if(slot.remoteLogic==ELogisticStorage.Demand){v.Request+=slot.count;v.Destinations++;}
                    }
                }
                rows.AddRange(list.Values.Where(x=>x.Sources+x.Destinations>0||x.Make+x.Use+x.Inventory>0));
            }
            diagnosticsUi.WorldRows.AddRange(rows);Dirty();
        }
        void GalaxyPage(){
            int planets=diagnosticsUi.WorldRows.Select(x=>x.Planet).Distinct().Count();
            Section("星球供需");
            Options(body,452,72,348,36,new[]{"全部","消耗大于产出","星际站"},diagnosticsUi.WorldTab,tab=>{diagnosticsUi.WorldTab=tab;Top("worlds");Dirty();},13);
            ButtonAt(body,worldRead!=null?"统计中":"刷新",808,72,72,36,ReadWorlds,worldRead!=null?4:5,13);
            var rows=diagnosticsUi.WorldRows.Where(x=>(diagnosticsUi.WorldTab==0||diagnosticsUi.WorldTab==1&&x.Use>x.Make||diagnosticsUi.WorldTab==2&&x.Sources+x.Destinations>0)
                &&World.Match(x.Name+" "+World.Name(x.Item)+" "+World.Alias(x.Item)+" "+x.Item,worldFilter.text))
                .OrderByDescending(x=>x.Use-x.Make).ThenByDescending(x=>x.Supply).ThenBy(x=>x.Item).ToList();
            Rows(body,"worlds",24,124,856+Wider,396+Taller,rows.Count,54,(host,i)=>{
                var r=rows[i];var row=Round(host,0,0,host.sizeDelta.x,49,Panel,7);
                float edge=row.sizeDelta.x-10;
                Icon(row,r.Item,11,11,27);Title(row,World.Name(r.Item),50,3,296,23,15);
                Label(row,r.Name,50,25,300,20,12,Mute);
                var donor=diagnosticsUi.WorldRows.Where(x=>x.Item==r.Item&&x.Planet!=r.Planet&&x.Supply>0).OrderByDescending(x=>x.Supply).FirstOrDefault();
                long lack=r.Use-r.Make;
                // Idle items show their stock only, not three zeros.
                string flow=r.Make+r.Use==0?"近 1 分钟没有产出和消耗":"产 "+r.Make.ToString("N0")+"  ·  耗 "+r.Use.ToString("N0")+
                    (lack>0?"  ·  差 "+lack.ToString("N0"):"");
                Label(row,flow,358,3,358+Wider/2,23,13,lack>0?Gold:r.Make+r.Use==0?Ghost:Ice);
                string stock=string.Join("  ·  ",new[]{r.Supply>0?"供应塔有货 "+r.Supply.ToString("N0"):"",
                    r.Request>0?"需求塔存 "+r.Request.ToString("N0"):""}.Where(s=>s!="").ToArray());
                Label(row,lack>0&&donor!=null?donor.Name+"有 "+donor.Supply.ToString("N0")+" 件可供":stock,358,25,358+Wider/2,20,12,Mute);
                if(planner.Recipes.ContainsKey(r.Item))ButtonAt(row,lack>0?"规划补产":"规划产线",edge-92,9,92,31,delegate{
                    if(lack>0)Gap(r.Item,lack);else ToProduct(r.Item);
                },0,13);
                if(r.Planet!=LocalId)ButtonAt(row,"导航",edge-164,9,64,31,delegate{if(World.Playing){GameMain.mainPlayer.navigation.indicatorAstroId=r.Planet;Hide();}},0,13);
            });
            if(rows.Count==0)Center(body,!World.Playing?"进入存档后，这里会列出每个建厂星球的产出、消耗和星际库存":
                worldRead!=null?"正在统计…":"没有符合条件的记录，换个筛选条件再看",24,250,856+Wider,60,14,Mute);
            Label(body,(planets>0?"统计 "+planets+" 个星球最近 1 分钟。":"")+"消耗大于产出时，差额可能来自进口或库存。供应塔的货没有扣除正在运输的订单。",24,534+Taller,856+Wider,30,12,Ghost);
        }
        bool MonitorReady(){return hasJob&&World.Playing&&GameMain.localPlanet!=null&&GameMain.localPlanet.factory!=null&&job.World==Location()&&Here(job.Session);}
        void SetBaseline(){
            if(!MonitorReady()||diagnosticsUi.Basis==job.Key+job.World)return;
            diagnosticsUi.Basis=job.Key+job.World;diagnosticsUi.Baseline.Clear();
            foreach(var id in PlanSpec.Parse(job.Spec).Orders.Keys)diagnosticsUi.Baseline[id]=Measure(GameMain.localPlanet.factory,id).Make;
        }
        void OpenMonitor(){Top("watch");SetBaseline();RefreshMonitor();ShowMonitor(MonitorTab.Acceptance);}
        void RefreshMonitor(){
            diagnosticsUi.NextSample=Time.unscaledTime+3;diagnosticsUi.WatchList.Clear();
            if(MonitorReady()){
                ReadScan();
                foreach(var id in PlanSpec.Parse(job.Spec).Orders.Keys)diagnosticsUi.WatchList.Add(Measure(GameMain.localPlanet.factory,id));
            }
            Dirty();
        }
        void MonitorPage(){
            Section("施工验收");
            if(!MonitorReady()){
                MapIcon(Round(body,416+Wider/2,172,72,72,Panel,12),GameIds.AssemblerI,16,16,40);
                Center(body,"还没有可以验收的产线",45,262,814+Wider,42,21,Ice,true);
                Center(body,"在本星用「规划产线」建好产线后，这里会对比实际产量和目标，并找出没达标的原因",42,304,820+Wider,34,13,Mute);
                ButtonAt(body,"去规划产线",372+Wider/2,360,160,42,OpenLines,2,14);return;
            }
            var intent=PlanSpec.Parse(job.Spec);
            if((job.Pages.Single||job.Pages.Modular)&&!job.Pages.IntegratedMall&&!intent.Refill){PlantMonitor(intent);return;}
            Label(body,(job.Pages.IntegratedMall?"一体超市":"已建 "+job.Done.Count+" / "+job.Pages.Level.Count+" 张")+"   ·   "+(intent.Refill?"统计全星库存":"统计本星比建造前多产了多少"),24,68,856+Wider,30,13,Mute);
            DiagnosisBar(PlanetCause(),102,NoCause("本星没有持续异常。"));
            Rows(body,"watch",24,154,856+Wider,346+Taller,diagnosticsUi.WatchList.Count,48,(host,i)=>{
                var r=diagnosticsUi.WatchList[i];int id=r.Item;
                long prior=0;diagnosticsUi.Baseline.TryGetValue(id,out prior);long now=intent.Refill?r.Inventory:r.Make-prior;
                double goal=intent.Orders[id];
                if(intent.Refill&&intent.Limits.ContainsKey(id))goal=intent.Limits[id];
                if(!intent.Refill&&intent.Rates.ContainsKey(id))goal=intent.Rates[id];
                var row=Round(host,0,0,host.sizeDelta.x,44,Panel,7);
                float edge=row.sizeDelta.x-10;
                Icon(row,id,10,9,26);Title(row,World.Name(id),46,0,166,44,15);
                bool enough=now>=goal;
                Label(row,(intent.Refill?"库存 ":"多产 ")+now.ToString("N0")+" / 目标 "+Num(goal)+(intent.Refill?"":" 每分"),220,0,236,44,14,enough?Teal:Gold);
                Label(row,"本星产 "+r.Make.ToString("N0")+"  ·  耗 "+r.Use.ToString("N0"),462,0,190,44,12,Mute);
                if(enough)Right(row,"已达标",edge-92,0,88,44,13,Teal,true);
                else if(!intent.Refill)ButtonAt(row,"规划补产",edge-92,7,92,30,()=>Gap(id,goal-Math.Max(0,now)),0,13);
            });
            Label(body,intent.Refill?"库存包含全星的箱子和物流塔。":"和首次打开这套蓝图时的全星产量相比，旧厂产量变化也会计入。",intent.Refill?24:160,516+Taller,500+Wider,48,12,Ghost);
            if(!intent.Refill)ButtonAt(body,"重新开始对比",24,520+Taller,124,40,delegate{diagnosticsUi.Basis="";SetBaseline();RefreshMonitor();},0,13);
            ButtonAt(body,"返回建造",690+Wider,522+Taller,190,42,ResumeJob,2,14);
        }
    }
}
