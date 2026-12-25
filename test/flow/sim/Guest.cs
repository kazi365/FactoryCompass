// Towers of another factory beside the sheet. They ask for everything the sheet makes for itself, and were there first, so they are served first.
using System;using System.Collections.Generic;using System.IO;using System.Linq;using UnityEngine;
class Guest {
    readonly World w;readonly int product;readonly int[] inner,sides;readonly List<int> ids=new();
    Guest(World world,int item,int[] goods,int[] extra){w=world;product=item;inner=goods;sides=extra;}
    public static Guest Next(World w,string[] files,int row,int column,int product){
        var recipes=files.SelectMany(f=>BlueprintData.CreateNew(File.ReadAllText(f).Trim()).buildings).Select(b=>LDB.recipes.Select(b.recipeId)).Where(r=>r!=null).Distinct().ToArray();
        var g=new Guest(w,product,recipes.SelectMany(r=>r.Results).Intersect(recipes.SelectMany(r=>r.Items)).Where(i=>i!=product).OrderBy(i=>i).ToArray(),recipes.Where(r=>r.Results.Length>1).SelectMany(r=>r.Results).ToArray());
        var item=LDB.items.Select(2103);int kinds=item.prefabDesc.stationMaxItemKinds;
        // the product comes last: it is what shows that the drones reach the sheet at all
        for(int n=0;n<g.inner.Length+1;n+=kinds){
            float lat=(row+12*(n/kinds))*BlueprintUtils.GetLatitudeRadPerGrid(200),lng=(column-9)*BlueprintUtils.GetLongitudeRadPerGrid(lat,200);
            var c=default(PrebuildData);c.protoId=2103;c.modelIndex=(short)item.ModelIndex;c.pos=c.pos2=BlueprintUtils.GetDir(lng,lat)*200.2f;c.rot=c.rot2=Maths.SphericalRotation(c.pos,0f);c.InitParametersArray(0);
            g.ids.Add(w.F.entityPool[w.Finish(w.F.AddPrebuildDataWithComponents(c))].stationId);
        }
        return g;
    }
    IEnumerable<StationComponent> All()=>ids.Select(i=>w.F.transport.stationPool[i]);
    public bool Is(StationComponent s)=>ids.Contains(s.id);
    public void Open(){
        var want=inner.Append(product).ToArray();int n=0;
        foreach(var s in All()){
            s.idleDroneCount=s.workDroneDatas.Length;s.deliveryDrones=1;s.tripRangeDrones=-1;
            for(int k=0;k<s.storage.Length&&n<want.Length;k++,n++)s.storage[k]=new StationStore{itemId=want[n],max=want[n]==product?100:5000,localLogic=ELogisticStorage.Demand,remoteLogic=ELogisticStorage.None};
        }
    }
    // it has no pole of its own
    public void Charge(){foreach(var s in All())s.energy=s.energyMax;}
    // a by-product that does not go round is topped up from outside: asked for, never offered
    public string Wrong(List<StationComponent> own){
        var held=own.SelectMany(s=>s.storage).Where(q=>inner.Contains(q.itemId)&&!(sides.Contains(q.itemId)&&q.localLogic==ELogisticStorage.Demand)).Select(q=>q.itemId).Distinct().ToArray();
        if(held.Length>0)return "塔里有半成品："+string.Join("、",held.Select(Name));
        var got=All().SelectMany(s=>s.storage).Where(q=>q.itemId>0&&q.count>0).ToDictionary(q=>q.itemId,q=>q.count);
        var lost=got.Where(p=>p.Key!=product).Select(p=>Name(p.Key)+" "+p.Value).ToArray();
        if(lost.Length>0)return "旁边的塔拿走了半成品："+string.Join("、",lost);
        Console.WriteLine($"guest: {ids.Count} towers, asked for {inner.Length} goods made here, got none, and {got.GetValueOrDefault(product)} of the product");
        return got.ContainsKey(product)?null:"旁边的塔连成品也没收到，这次没有查出什么";
    }
    static string Name(int item)=>LDB.items.Select(item)?.name??item.ToString();
}
