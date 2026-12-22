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
            Section("星球供需",worldRead!=null?"正在分帧采样…":"近一分钟   ·   "+diagnosticsUi.WorldRows.Select(x=>x.Planet).Distinct().Count()+" 星球");
            Options(body,433,76,303,34,new[]{"全部","净消耗","星际站"},diagnosticsUi.WorldTab,tab=>{diagnosticsUi.WorldTab=tab;Top("worlds");Dirty();},15);
            ButtonAt(body,"刷新",747,76,125,34,ReadWorlds,0,16);
            var rows=diagnosticsUi.WorldRows.Where(x=>(diagnosticsUi.WorldTab==0||diagnosticsUi.WorldTab==1&&x.Use>x.Make||diagnosticsUi.WorldTab==2&&x.Sources+x.Destinations>0)
                &&World.Match(x.Name+" "+World.Name(x.Item)+" "+World.Alias(x.Item)+" "+x.Item,worldFilter.text))
                .OrderByDescending(x=>x.Use-x.Make).ThenByDescending(x=>x.Supply).ThenBy(x=>x.Item).ToList();
            Rows(body,"worlds",32,122,840,322,rows.Count,46,(host,i)=>{
                var r=rows[i];var row=Round(host,0,0,host.sizeDelta.x,43,RowTone(i),5);
                Icon(row,r.Item,8,9,25);Title(row,World.Name(r.Item),43,0,211,22,15);
                Label(row,r.Name,43,21,219,21,12,Mute);
                var donor=diagnosticsUi.WorldRows.Where(x=>x.Item==r.Item&&x.Planet!=r.Planet&&x.Supply>0).OrderByDescending(x=>x.Supply).FirstOrDefault();
                string help=r.Use>r.Make&&donor!=null?"可查 "+donor.Name+" 供应库存 "+donor.Supply:"星际供应库存 "+r.Supply+"    需求站现货 "+r.Request;
                Label(row,"产 "+r.Make+"     耗 "+r.Use+"     净 "+(r.Make-r.Use),265,0,342,22,13,r.Use>r.Make?Gold:Teal);
                Label(row,help,265,21,343,21,12,Mute);
                if(planner.Recipes.ContainsKey(r.Item))ButtonAt(row,r.Use>r.Make?"规划补产":"规划产线",616,6,94,31,delegate{
                    if(r.Use>r.Make)Gap(r.Item,r.Use-r.Make);else ToProduct(r.Item);
                },0,14);
                ButtonAt(row,"指路",717,6,100,31,delegate{if(World.Playing){GameMain.mainPlayer.navigation.indicatorAstroId=r.Planet;Hide();}},1,15);
            });
            if(rows.Count==0)Center(body,World.Playing?"暂无匹配记录，请更换筛选条件。":"进入存档后可查看各个已建厂星球的产销。",40,203,824,145,18,Mute);
            Label(body,"净消耗可能由进口或库存补足。供应库存为远程供应槽现货，未扣在途订单。",35,448,831,37,15,Mute);
            Rule();Center(body,"共 "+rows.Count+" 项",342,519,220,45,13,Mute);
            ButtonAt(body,"查看本星问题",663,516,209,52,OpenScan,2,17);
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
            Section("施工验收",hasJob&&(job.Pages.Single||job.Pages.Modular)&&!job.Pages.IntegratedMall?"设备周期计数    ·    每 3 秒刷新":"本星近一分钟   ·   每 3 秒刷新");
            if(!MonitorReady()){
                Center(body,"进入存档，打开本星的建造页面后再验收。",49,179,806,136,19,Ice);
                Rule();ButtonAt(body,"回到首页",662,516,210,52,delegate{StartHome();Dirty();},2,17);return;
            }
            var intent=PlanSpec.Parse(job.Spec);
            if((job.Pages.Single||job.Pages.Modular)&&!job.Pages.IntegratedMall&&!intent.Refill){PlantMonitor(intent);return;}
            Label(body,(job.Pages.IntegratedMall?"一体超市":"已标记 "+job.Done.Count+" / "+job.Pages.Level.Count+" 张")+"    ·    "+(intent.Refill?"看全星库存":"看本星相对建造前的产量变化"),34,69,811,36,14,Blue);
            DiagnosisBar(PlanetCause(),106,NoCause("暂无本星持续异常。"));
            Rows(body,"watch",32,148,840,285,diagnosticsUi.WatchList.Count,40,(host,i)=>{
                var r=diagnosticsUi.WatchList[i];int id=r.Item;
                long prior=0;diagnosticsUi.Baseline.TryGetValue(id,out prior);long now=intent.Refill?r.Inventory:r.Make-prior;
                double goal=intent.Orders[id];
                if(intent.Refill&&intent.Limits.ContainsKey(id))goal=intent.Limits[id];
                if(!intent.Refill&&intent.Rates.ContainsKey(id))goal=intent.Rates[id];
                var row=Round(host,0,0,host.sizeDelta.x,37,RowTone(i),5);
                Icon(row,id,7,6,25);Title(row,World.Name(id),40,0,148,37,15);
                string deviation=goal>0?DiagnosticClosedLoop.Deviation(now,goal).ToString("+0.0%;-0.0%;0.0%"):"—";
                Label(row,"目标 "+Num(goal)+(intent.Refill?"    库存 ":"    增量 ")+now+"   "+deviation,194,0,248,37,13,now>=goal?Teal:Gold);
                Label(row,"本星产 / 耗  "+r.Make+" / "+r.Use,445,0,159,37,12,Mute);
                if(now<goal&&!intent.Refill)ButtonAt(row,"规划补产",608,4,97,29,()=>Gap(id,goal-Math.Max(0,now)),0,15);
                ButtonAt(row,"查原因",713,4,100,29,OpenScan,1,15);
            });
            Label(body,"基准为首次打开这套蓝图时的全星产量。旧厂波动、进出口、库存和统计延迟都会影响结果。",35,437,829,49,15,Mute);
            Rule();ButtonAt(body,"重新记基准",32,518,157,46,delegate{diagnosticsUi.Basis="";SetBaseline();RefreshMonitor();},0,16);
            ButtonAt(body,"返回建造",662,516,210,52,ResumeJob,2,17);
        }
    }
}
