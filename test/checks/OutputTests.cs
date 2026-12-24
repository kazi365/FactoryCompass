using System;
using System.Linq;
using System.Collections.Generic;
using FactoryCompass;

public static partial class ChainTests {
    static BlueprintData RoundTrip(BlueprintData page){
        Layout.Validate(page);
        var copy=new BlueprintData();
        A(copy.FromBase64String(page.ToBase64String())==BlueprintDataIOError.OK && copy.buildings.Length==page.buildings.Length,"blueprint IO");
        Layout.Validate(copy);
        foreach(var v in copy.buildings.Where(x=>x.itemId==2020||x.itemId==2040||x.itemId==3009)){
            var src=page.buildings[v.index];
            A(src.parameters.SequenceEqual(v.parameters)&&src.modelIndex==v.modelIndex,"device copy mismatch");
        }
        return copy;
    }
    static void RecoveryTests(){
        var p=Make();int plans=0;
        foreach(int reserve in new[]{0,1,4})foreach(bool shared in new[]{false,true})
        for(int stations=1;stations<=4;stations++)for(int count=1;count<=6;count++){
            int[] ids=new[]{5201,5206,5204,1101,5205,5203}.Take(count).ToArray();
            var s=Inventory(p);s.ArmTier=stations;s.BeltTier=1+count%3;
            var bp=RoundTrip(new Layout(s).Salvage(ids,stations,shared,reserve));
            var parts=bp.buildings;
            A(parts.Length==s.Used.Values.Sum(),"recovery bill mismatch");
            EqualFilterCounts(parts,ids,stations,shared,reserve);plans++;
        }
        Console.WriteLine(plans+" recovery layouts OK, station counts 1-4, materials 1-6, all reservations, separate/shared");
    }
    static void EqualFilterCounts(BlueprintBuilding[] parts,int[] ids,int count,bool shared,int reserve){
        var stations=parts.Where(x=>x.itemId==3009).ToArray();
        A(stations.Length==count,"station count");
        var ends=new HashSet<int>();
        foreach(var station in stations){
            var a=parts.Where(x=>x.inputObj==station&&Stock.Arms.Contains(x.itemId)).ToList();
            A(a.Select(x=>x.filterId).OrderBy(x=>x).SequenceEqual(ids.OrderBy(x=>x)),"missing recovery filter");
            foreach(var arm in a){
                A(arm.parameters[0]>=1&&arm.parameters[0]<=3,"reach");
                A(reserve==0?station.parameters.Length==0:station.parameters.Skip(10).Count(x=>x==arm.filterId)==reserve,"reservation");
                var tail=arm.outputObj;
                int left=parts.Length;
                while(tail.outputObj!=null&&--left>0)tail=tail.outputObj;
                A(left>0&&tail.parameters.Length==2&&tail.parameters[0]==arm.filterId,"routing or loop");
                ends.Add(tail.index);
            }
        }
        A(ends.Count==ids.Length*(shared?1:count),"exit count");
    }
    static void OutletTests(Planner p){
        int plans=0;
        foreach(int rate in new[]{180,720,1800,3600,4100,10000}){
            double direct=0;
            foreach(int style in new[]{0,1,2,3}){
                var inv=Inventory(p);inv.Factory=inv.Single=true;inv.Mode=1;inv.MachineIds[1204]=2318;
                inv.BeltTier=3;inv.ArmTier=4;inv.Outlet=style;
                inv.Spray=1;inv.Grade=3;inv.Doses=60;inv.Bonus=.25;
                var supply=Build(p,inv,Basket(1204),rate,null,1202,1203);
                var q=ChainSheets.One(supply,inv);int before=q.RawOutlets,n=q.Discharge.Count;
                var bp=RoundTrip(q.Layouts.Pages.Single());
                int count=bp.buildings.Count(x=>x.itemId==2020),piled=bp.buildings.Count(x=>x.itemId==2040);
                A(count==q.Splitters&&piled==q.Pilers,"shipping bill");
                A(q.Layouts.Bill.Values.Sum()==bp.buildings.Length,"all parts included");
                A(q.Discharge.Keys.All(k=>bp.buildings[k].outputObj==null&&bp.buildings[k].parameters[0]==1204),"terminal marks");
                if(style==0)A(before==n&&count+piled==0,"direct");
                if(style==1)A(n==2*before&&count==before&&piled==0,"split");
                if(style==2||style==3){
                    int pairs=rate==10000||rate==4100&&style==2?1:0;
                    A(count==pairs&&piled==(before==1&&style==2?1:2*pairs)&&n==before-pairs,"reserved output pairs");
                    A(q.Discharge.Keys.All(k=>bp.buildings[k].parameters[1]<=3240),"10% merge reserve");
                }
                q.Layouts.Pages[0]=bp;
                double flow=q.Forecast(supply,inv).Rate[1204];
                if(style==0)direct=flow;
                Console.WriteLine("goal "+rate+" mode "+style+" ports "+before+"->"+n+" splitter "+count+" piler "+piled+" simulated "+Math.Round(flow,3));
                A(flow>0&&flow<=q.Capacity[1204]+.01,"inflated output");
                Eq(direct,flow);
                if(style==1&&before==1){
                    q.Discharge.Remove(q.Discharge.Keys.First());
                    Eq(flow,q.Forecast(supply,inv).Rate[1204]);
                }
                plans++;
            }
        }
        foreach(bool locked in new[]{false,true}){
            var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.Outlet=3;s.ArmTier=4;s.BeltTier=1;
            s.MachineIds[1204]=2318;
            s.InGame=!locked;s.Unlocked=id=>!locked||id!=2040;s.Bag=id=>id==2020?0:9999;
            var supply=Build(p,s,Basket(1204),720,null,1202,1203);
            var q=ChainSheets.One(supply,s);
            A(q.RawOutlets==2&&q.Pilers+q.Splitters==0,"auto needs both availability and inventory");
        }
        {
            var s=Inventory(p);s.Single=s.Factory=true;s.Mode=1;s.ArmTier=4;s.BeltTier=1;
            s.MachineIds[1204]=2318;
            var supply=Build(p,s,Basket(1204),720,null,1202,1203);
            var direct=ChainSheets.One(supply,s);
            s.Limit=direct.Parts;s.Outlet=3;
            A(ChainSheets.One(supply,s).Parts==direct.Parts,"do not exceed limit for optional packing");
            s.Limit=0;s.InGame=true;s.Bag=id=>id==2001?direct.Layouts.Bill[2001]:9999;
            A(ChainSheets.One(supply,s).Pilers==0,"do not add unaffordable optional belts");
        }
        Console.WriteLine(plans+" output variants OK, locked/short fallback OK");
    }
}
