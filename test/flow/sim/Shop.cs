// A shop on an empty planet until every shelf is full. Belts bring their goods without end. What comes by courier waits in a box
// with a dispenser beside the sheet, and the couriers of the shop fetch it.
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
        w.Power();foreach(var d in asking)d.idleCourierCount=fleet[d.filter];tr.RefreshDispenserTraffic(-10000);
        var shelves=new List<StorageComponent>();var pool=w.F.factoryStorage;for(int i=1;i<pool.storageCursor;i++){var s=pool.storagePool[i];if(s!=null&&s.id==i&&s.entityId<own)shelves.Add(s);}
        int Held(int item)=>shelves.Sum(s=>s.GetItemCount(item));
        var t=Stopwatch.StartNew();long end=(long)(double.Parse(minutes,System.Globalization.CultureInfo.InvariantCulture)*3600),full=-1;var filled=new Dictionary<int,double>();var fetched=new Dictionary<int,long>();var belts=new Dictionary<int,long>();
        while(w.T<end){
            foreach(var m in w.In){byte pile=(byte)(m.rate>1800?4:1);if(w.F.cargoTraffic.TryInsertItemAtHead(m.belt,m.item,pile,0))belts[m.item]=belts.GetValueOrDefault(m.item)+pile;}
            foreach(var m in w.Out)w.F.cargoTraffic.TryPickItemAtRear(m.belt,0,null,out byte _,out byte _);
            if(w.T%60==0)foreach(var d in giving){d.energy=d.energyMax;int short_=100-d.storage.GetItemCount(d.filter);if(short_>0)fetched[d.filter]=fetched.GetValueOrDefault(d.filter)+d.storage.AddItem(d.filter,short_,0,out _);}
            w.Step();if(w.T%60!=0)continue;
            foreach(var p in due)if(!filled.ContainsKey(p.Key)&&Held(p.Key)>=p.Value)filled[p.Key]=w.T/3600.0;
            if(due.All(p=>Held(p.Key)>=p.Value)){full=w.T;break;}
        }
        var short2=due.Where(p=>Held(p.Key)<p.Value).Select(p=>Name(p.Key)+" "+Held(p.Key)+"/"+p.Value).ToArray();
        var idle=fleet.Keys.Where(i=>fetched.GetValueOrDefault(i)<=100).Select(Name).ToArray();
        string note=full<0?w.T/3600+" 分钟后还缺 "+string.Join("、",short2):full/3600.0>forecast*1.1+1?$"{full/3600.0:0.#} 分钟才装满，预计 {forecast:0.#} 分钟":idle.Length>0?"配送机没有送过："+string.Join("、",idle):null;
        Save(Path.Combine(to,"result.json"),new{ok=note==null,note,shelves=due.Count,minutes=Math.Round((full<0?w.T:full)/3600.0,1),forecast=Math.Round(forecast,1),parts,couriers=fleet.Values.Sum(),
            filled=filled.OrderBy(p=>p.Value).Select(p=>new object[]{Name(p.Key),Math.Round(p.Value,1)}),fetched=fetched.Select(p=>new object[]{Name(p.Key),p.Value}),belts=belts.Select(p=>new object[]{Name(p.Key),p.Value}),seconds=Math.Round(t.ElapsedMilliseconds/1000.0,1)});
        Console.WriteLine($"SHOP {due.Count-short2.Length} of {due.Count} shelves full after {(full<0?w.T:full)/3600.0:0.0} min, forecast {forecast:0.0}, {t.ElapsedMilliseconds/1000.0:0.0} s"+(note==null?"":" | "+note));
    }
}
