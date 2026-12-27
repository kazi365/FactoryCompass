// A shop on an empty planet until every shelf is full. Belts bring their goods without end. What comes by courier waits in a box
// with a dispenser beside the sheet, and the couriers of the shop fetch it. A tower of the shop only takes in, and its slots never run dry.
using System;using System.Collections.Generic;using System.Diagnostics;using System.IO;using System.Linq;using System.Text.Json;using UnityEngine;
public static partial class Scene {
    /// <summary>The folder with the sheet and its list of shelves, the longest time in minutes, output folder.</summary>
    public static void Shop(string sheets,string minutes,string to){
        Directory.CreateDirectory(to);Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));
        var place=Path.Combine(sheets,"place.json");var spot=(File.Exists(place)?JsonDocument.Parse(File.ReadAllText(place)).RootElement.GetProperty("at").Deserialize<Spot[]>():Spots(sheets)).Single();
        var file=Path.Combine(sheets,spot.file);var list=File.ReadAllLines(Path.ChangeExtension(file,".shelf")).Select(l=>l.Split(':')).ToArray();
        var due=list.Where(l=>l[0]=="shelf").ToDictionary(l=>int.Parse(l[1]),l=>int.Parse(l[2]));var fleet=list.Where(l=>l[0]=="box").ToDictionary(l=>int.Parse(l[1]),l=>int.Parse(l[2]));double forecast=double.Parse(list.Single(l=>l[0]=="seconds")[1])/60;
        var w=new World(200,78.4f/8f,4);var h=w.D.history;h.logisticCourierCarries=(int)Env("SIM_COURIERLOAD",100);h.logisticCourierSpeedScale=(float)(Env("SIM_COURIERSPEED",24)/h.logisticCourierSpeed);
        w.D.mainPlayer.deliveryPackage.Init();w.F.transport.playerDeliveryPackage=w.D.mainPlayer.deliveryPackage;
        string text=File.ReadAllText(file).Trim();var bp=BlueprintData.CreateNew(text);string why=w.Preview(bp,spot.row,spot.column,spot.turned);if(why!=null)throw new Exception(why);
        w.Place(bp,spot.row,spot.column,spot.turned);int parts=w.Count,own=w.F.entityCursor;var tr=w.F.transport;var asking=new List<DispenserComponent>();
        for(int i=1;i<tr.dispenserCursor;i++){var d=tr.dispenserPool[i];if(d!=null&&d.id==i&&d.storageMode==EStorageDeliveryMode.Demand&&fleet.ContainsKey(d.filter))asking.Add(d);}
        if(asking.Select(d=>d.filter).Distinct().Count()!=fleet.Count)throw new Exception("the sheet lacks a box of its list");
        // The same boxes once more, west of the sheet, that offer what the shop asks for.
        var giving=new List<DispenserComponent>();
        if(fleet.Count>0){
            var side=BlueprintData.CreateNew(text);var pair=side.buildings.Where(b=>b.itemId==2107&&b.parameters[1]==2&&fleet.ContainsKey(b.filterId)).ToArray();
            foreach(var b in pair)b.parameters[1]=1;
            side.buildings=pair.SelectMany(b=>new[]{b.inputObj,b}).ToArray();for(int i=0;i<side.buildings.Length;i++)side.buildings[i].index=i;
            int out_=spot.turned?w.Width+4:(int)Math.Ceiling(pair.Max(b=>b.localOffset_x))+6;w.Place(side,spot.row,spot.column-out_,spot.turned);
            for(int i=1;i<tr.dispenserCursor;i++){var d=tr.dispenserPool[i];if(d!=null&&d.id==i&&d.entityId>=own)giving.Add(d);}
            if(giving.Count!=pair.Length||giving.Any(d=>d.storage==null||d.storageMode!=EStorageDeliveryMode.Supply))throw new Exception("the boxes beside the shop are not ready");
        }
        var towers=new List<StationComponent>();for(int i=1;i<tr.stationCursor;i++){var s=tr.stationPool[i];if(s!=null&&s.id==i)towers.Add(s);}
        w.Power();foreach(var d in asking)d.idleCourierCount=fleet[d.filter];tr.RefreshDispenserTraffic(-10000);
        var shelves=new List<StorageComponent>();var pool=w.F.factoryStorage;for(int i=1;i<pool.storageCursor;i++){var s=pool.storagePool[i];if(s!=null&&s.id==i&&s.entityId<own)shelves.Add(s);}
        int Held(int item)=>shelves.Sum(s=>s.GetItemCount(item));
        bool why_=Env("SIM_WHY",0)>0;var lack=new Dictionary<(int,int),int>();var run=new Dictionary<int,int[]>();
        if(why_)Console.WriteLine("OUT "+string.Join(" ",w.Out.Select(m=>Name(m.item)+" "+m.rate)));
        var t=Stopwatch.StartNew();long end=(long)(double.Parse(minutes,System.Globalization.CultureInfo.InvariantCulture)*3600),full=-1;var filled=new Dictionary<int,double>();var first=new Dictionary<int,double>();double since=double.Parse(Environment.GetEnvironmentVariable("SIM_SINCE")??"0",System.Globalization.CultureInfo.InvariantCulture)*3600;var fetched=new Dictionary<int,long>();var belts=new Dictionary<int,long>();
        while(w.T<end){
            if(w.T%4==0)foreach(var s in towers)for(int k=0;k<s.storage.Length;k++){ref var q=ref s.storage[k];if(q.itemId>0&&q.localLogic!=ELogisticStorage.Supply&&q.remoteLogic!=ELogisticStorage.Supply&&q.count<q.max/2)q.count=q.max;}
            foreach(var m in w.In){byte pile=(byte)(m.rate>1800?4:1);if(w.F.cargoTraffic.TryInsertItemAtHead(m.belt,m.item,pile,0))belts[m.item]=belts.GetValueOrDefault(m.item)+pile;}
            // Nobody takes by-products away: a shop has to run without that.
            if(w.T%60==0)foreach(var d in giving){d.energy=d.energyMax;int short_=100-d.storage.GetItemCount(d.filter);if(short_>0)fetched[d.filter]=fetched.GetValueOrDefault(d.filter)+d.storage.AddItem(d.filter,short_,0,out _);}
            w.Step();if(w.T%60!=0)continue;
            if(why_)Watch(w,lack,run);
            if(why_&&w.T%18000==0&&Env("SIM_ITEM",0)>0){int want=(int)Env("SIM_ITEM",0);var fs=w.F.factorySystem;var line="AT "+w.T/3600+" held "+Held(want)+":";
                for(int i=1;i<fs.assemblerCursor;i++){ref var m=ref fs.assemblerPool[i];if(m.id!=i||m.recipeId<=0)continue;var x=LDB.recipes.Select(m.recipeId);
                    if(x.Results[0]!=want&&!x.Items.Contains(want))continue;int k=Array.IndexOf(x.Items,want);var has=m.served;var c=Cell(w.F.entityPool[m.entityId].pos);
                    line+=$" {x.name}@{c.x:0},{c.y:0}:{(m.replicating?"on":"-")}{(k>=0?" has "+m.served[k]:" out "+m.produced[0]+" of "+string.Join("/",x.Items.Select((id,j)=>Name(id)+has[j])))}";}
                Console.WriteLine(line);}
            foreach(var p in due)if(!first.ContainsKey(p.Key)&&Held(p.Key)>0)first[p.Key]=w.T/3600.0;
            if(since>0&&w.T>=since){run.Clear();lack.Clear();since=0;}
            foreach(var p in due)if(!filled.ContainsKey(p.Key)&&Held(p.Key)>=p.Value)filled[p.Key]=w.T/3600.0;
            if(due.All(p=>Held(p.Key)>=p.Value)){full=w.T;break;}
        }
        // Belts and machines are full now. Take all goods away and see how long the next filling lasts.
        long again=-1,seen=-1;
        if(full>0&&Env("SIM_AGAIN",0)>0){
            foreach(var p in due)foreach(var s in shelves){int item=p.Key,count=p.Value*4;s.TakeTailItems(ref item,ref count,out _);}
            Console.WriteLine("EMPTIED "+due.Sum(p=>Held(p.Key))+" left");
            var back=new HashSet<int>();
            for(long stop=w.T+(long)Env("SIM_AGAIN",0)*3600;w.T<stop&&again<0;){
                if(w.T%4==0)foreach(var s in towers)for(int k=0;k<s.storage.Length;k++){ref var q=ref s.storage[k];if(q.itemId>0&&q.localLogic!=ELogisticStorage.Supply&&q.remoteLogic!=ELogisticStorage.Supply&&q.count<q.max/2)q.count=q.max;}
                foreach(var m in w.In)w.F.cargoTraffic.TryInsertItemAtHead(m.belt,m.item,(byte)(m.rate>1800?4:1),0);
                w.Step();if(w.T%60!=0)continue;
                foreach(var p in due)if(Held(p.Key)>0&&back.Add(p.Key)&&back.Count==due.Count)seen=w.T-full;
                if(due.All(p=>Held(p.Key)>=p.Value))again=w.T-full;
            }
            Console.WriteLine($"AGAIN first {(seen<0?"none":(seen/3600.0).ToString("0.0"))} full {(again<0?"none":(again/3600.0).ToString("0.0"))}");
        }
        // What was made of each part against what the shelves took. The rest lies on belts and in machines.
        if(why_){
            var by=new Dictionary<int,RecipeProto>();foreach(int r in run.Keys){var x=LDB.recipes.Select(r);by[x.Results[0]]=x;}
            var need=new Dictionary<int,double>();void Ask(int i,double n){need[i]=need.GetValueOrDefault(i)+n;if(by.TryGetValue(i,out var x))for(int k=0;k<x.Items.Length;k++)Ask(x.Items[k],n*x.ItemCounts[k]/x.ResultCounts[0]);}
            foreach(var p in due)Ask(p.Key,p.Value);
            Console.WriteLine("MADE/NEED "+string.Join(" ",need.Where(p=>by.ContainsKey(p.Key)&&!due.ContainsKey(p.Key)).OrderByDescending(p=>w.Made[p.Key]/p.Value).Select(p=>$"{Name(p.Key)} {w.Made[p.Key]}/{p.Value:0}={w.Made[p.Key]/p.Value:0.0}")));
            Console.WriteLine("SHELVES HOLD "+string.Join(" ",due.Select(p=>$"{Name(p.Key)} {Held(p.Key)}/{p.Value} made {w.Made[p.Key]}"))+" size "+string.Join(",",shelves.Select(s=>s.size-s.bans).Distinct()));
            int[] on=new int[12000];var ct=w.F.cargoTraffic;for(int i=1;i<ct.pathCursor;i++){var path=ct.pathPool[i];if(path==null||path.id!=i)continue;
                for(int j=0;j+5<path.bufferLength;j++)if(path.buffer[j]==250){int c=path.buffer[j+1]-1+(path.buffer[j+2]-1)*100+(path.buffer[j+3]-1)*10000+(path.buffer[j+4]-1)*1000000;ref var g=ref ct.container.cargoPool[c];on[g.item]+=g.stack;j+=5;}}
            Console.WriteLine("ON BELTS "+string.Join(" ",on.Select((n,i)=>(n,i)).Where(x=>x.n>0).OrderByDescending(x=>x.n).Take(24).Select(x=>Name(x.i)+" "+x.n)));
        }
        if(why_){var st=w.F.factoryStorage;for(int i=1;i<st.tankCursor;i++){ref var k=ref st.tankPool[i];if(k.id==i)Console.WriteLine($"TANK {Name(k.fluidId)} {k.fluidCount} of {k.fluidCapacity}");}
            Console.WriteLine("REFINERIES "+string.Join(" ",Enumerable.Range(1,w.F.factorySystem.assemblerCursor-1).Where(i=>w.F.factorySystem.assemblerPool[i].id==i&&w.F.factorySystem.assemblerPool[i].recipeId==16).Select(i=>{ref var m=ref w.F.factorySystem.assemblerPool[i];return (m.replicating?"on":"off")+string.Join("/",m.produced)+"<"+string.Join("/",m.served);})));}
        // The machines that ran least for want of a part, with the part, and those that could not get rid of theirs.
        if(why_)foreach(var r in run.OrderByDescending(r=>r.Value[1]+r.Value[2]).Take(40)){int n=r.Value.Sum();var x=LDB.recipes.Select(r.Key);
            Console.WriteLine($"  {x.name} ran {100*r.Value[0]/n}% lacked {100*r.Value[1]/n}% full {100*r.Value[2]/n}%: "+string.Join(" ",x.Items.Select(i=>Name(i)+" "+100*lack.GetValueOrDefault((r.Key,i))/n+"%")));}
        var short2=due.Where(p=>Held(p.Key)<p.Value).Select(p=>Name(p.Key)+" "+Held(p.Key)+"/"+p.Value).ToArray();
        var idle=fleet.Keys.Where(i=>fetched.GetValueOrDefault(i)<=100).Select(Name).ToArray();
        string note=full<0?w.T/3600+" 分钟后还缺 "+string.Join("、",short2):full/3600.0>forecast*1.1+1?$"{full/3600.0:0.#} 分钟才装满，预计 {forecast:0.#} 分钟":idle.Length>0?"配送机没有送过："+string.Join("、",idle):null;
        Save(Path.Combine(to,"result.json"),new{ok=note==null,note,shelves=due.Count,minutes=Math.Round((full<0?w.T:full)/3600.0,1),forecast=Math.Round(forecast,1),parts,couriers=fleet.Values.Sum(),
            last=first.Count<due.Count?(double?)null:Math.Round(first.Values.Max(),1),first=first.OrderBy(p=>p.Value).Select(p=>new object[]{Name(p.Key),Math.Round(p.Value,1)}),
            filled=filled.OrderBy(p=>p.Value).Select(p=>new object[]{Name(p.Key),Math.Round(p.Value,1)}),fetched=fetched.Select(p=>new object[]{Name(p.Key),p.Value}),belts=belts.Select(p=>new object[]{Name(p.Key),p.Value}),seconds=Math.Round(t.ElapsedMilliseconds/1000.0,1)});
        if(first.Count>0)Console.WriteLine("FIRST last "+(first.Count<due.Count?"none":first.Values.Max().ToString("0.0"))+" median "+first.Values.OrderBy(v=>v).ElementAt(first.Count/2).ToString("0.0")+" | "+string.Join(" ",first.OrderByDescending(p=>p.Value).Take(10).Select(p=>$"{Name(p.Key)} {p.Value:0.0}")));
        Console.WriteLine($"SHOP {due.Count-short2.Length} of {due.Count} shelves full after {(full<0?w.T:full)/3600.0:0.0} min, forecast {forecast:0.0}, {t.ElapsedMilliseconds/1000.0:0.0} s"+(note==null?"":" | "+note));
    }
    static void Watch(World w,Dictionary<(int,int),int> lack,Dictionary<int,int[]> run){
        var fs=w.F.factorySystem;
        for(int i=1;i<fs.assemblerCursor;i++){ref var m=ref fs.assemblerPool[i];if(m.id!=i||m.recipeId<=0)continue;
            if(!run.TryGetValue(m.recipeId,out var n))run[m.recipeId]=n=new int[3];
            if(m.replicating){n[0]++;continue;}
            if(m.produced!=null&&m.produced.Length>0&&(m.produced[0]>m.recipeExecuteData.productCounts[0]*2||m.produced.Length>1&&m.produced[1]>m.recipeExecuteData.productCounts[1]*2)){n[2]++;continue;}
            n[1]++;var x=LDB.recipes.Select(m.recipeId);
            for(int k=0;k<x.Items.Length;k++)if(m.served[k]<m.recipeExecuteData.requireCounts[k]){var key=(m.recipeId,x.Items[k]);lack[key]=lack.GetValueOrDefault(key)+1;}}
    }
}
