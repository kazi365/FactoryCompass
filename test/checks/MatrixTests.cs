using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    // Check the decoded sorter tips. Rounding to a belt column conceals
    // collisions between different socket offsets on opposite faces.
    static void MatrixGeometry(BlueprintData bp){
        var parts=bp.buildings;
        Layout.Validate(bp);
        Layout.ValidatePowerClearance(bp);
        GridCheck(bp);
        InletPolicy.CheckStationAisles(bp);
        A(Layout.AccessibleEnds(bp),"obstructed matrix endpoint");
        var belts=parts.Where(b=>Stock.IsBelt(b.itemId)).ToArray();
        A(belts.Length>0 && belts.All(b=>b.localOffset_z>=0 && b.localOffset_z<=1),"matrix bridge height");
        var vertical=parts.Where(b=>Stock.IsArm(b.itemId) &&
            Math.Abs(b.localOffset_x-b.localOffset_x2)<.001f).ToArray();
        foreach(var a in vertical)foreach(var b in vertical){
            if(a.index>=b.index || Math.Min(a.localOffset_y,a.localOffset_y2)>Math.Max(b.localOffset_y,b.localOffset_y2) ||
                Math.Min(b.localOffset_y,b.localOffset_y2)>Math.Max(a.localOffset_y,a.localOffset_y2))continue;
            A(Math.Abs(a.localOffset_x-b.localOffset_x)+1e-5>=.55,"matrix sorter clearance "+a.index+"/"+b.index);
        }
    }

    // Count only directed, level, straight runs connecting opposite rows.
    // Two sorters on the same belt are insufficient if the pickup is upstream.
    static int SharedMatrixRuns(BlueprintData bp){
        var arms=bp.buildings.Where(b=>Stock.IsArm(b.itemId)).ToArray();
        var sinks=arms.Where(a=>a.outputObj.recipeId>0).ToLookup(a=>a.inputObj.index);
        int found=0;
        foreach(var arm in arms.Where(a=>a.inputObj.recipeId>0 && Stock.IsBelt(a.outputObj.itemId))){
            var first=arm.outputObj;
            int remaining=bp.buildings.Length;
            for(var cell=first.outputObj;cell!=null && Stock.IsBelt(cell.itemId) && --remaining>0;cell=cell.outputObj){
                if(cell.localOffset_y!=first.localOffset_y || cell.localOffset_z!=0)break;
                if(sinks[cell.index].Any(a=>a.filterId==arm.filterId &&
                    (arm.inputObj.localOffset_y-first.localOffset_y)*(a.outputObj.localOffset_y-first.localOffset_y)<0)){
                    found++;break;
                }
            }
        }
        return found;
    }

    static string CheckMatrixPlan(Planner planner,Stock stock,RecipeSearch.Cache cache,bool warm){
        var task=new AutoPlan{Recipes=planner,Product=1303,PerMinute=6,Stock=stock.Fresh(),
            Family=k=>k,Outside=new HashSet<int>()};
        var search=new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>(),cache);
        AutoPlan model=null;AutoPlan.Result result=null;
        Action<AutoPlan,AutoPlan.Result> publish=(m,r)=>{if(r.Complete){model=m;result=r;}};
        if(warm)A(search.TryCached(publish) && search.CacheHit && search.SampledDirections==0,"matrix cache miss");
        else {
            search.Run(()=>false,publish);
            A(!search.CacheHit,"matrix cache collision");
        }
        A(result!=null && result.Pick!=null,result==null?"matrix result missing":result.Problem);
        var q=result.Pick;
        // A request can legitimately lose on compactness. The uncoated
        // and tower-fed speed cases must still select actual matrices.
        A(q.Single && AutoPlan.Verified(q) && (!q.IsMatrix || q.PackedSupply),"unverified matrix result");
        // Without coaters shared rows now make it with 79 parts on the same land.
        if(stock.Spray!=1)A(q.IsMatrix||stock.Spray==0 && q.Area<=320 && q.Parts<=84 && q.Power<=1.89+1e-9,
            "known compact mixed input was lost");
        A(q.Trial.Rate[task.Product]+1e-6>=task.PerMinute,"matrix target");
        var intent=new PlanSpec{Factory=true,Matrix=q.IsMatrix,Choice=q.Key,
            Grid=stock.Grid,Ports=stock.Inlets.Choices.ToDictionary(p=>p.Key,p=>p.Value),
            SelfSpray=stock.SelfSpray,Spray=stock.Spray};
        intent.Orders[task.Product]=1;
        intent.Rates[task.Product]=task.PerMinute;
        string encoded=intent.Encode();
        var saved=PlanSpec.Parse(encoded);
        A(saved.Matrix==q.IsMatrix && saved.Choice==q.Key && saved.Encode()==encoded,"matrix diagram intent");
        bool matrix=q.IsMatrix;
        string published=q.Layouts.Pages.Single().ToBase64String().Split('"')[1];
        if(!matrix){
            var fallback=RoundTrip(q.Layouts.Pages.Single());
            Layout.Validate(fallback);
            Layout.ValidatePowerClearance(fallback);
            GridCheck(fallback);
            TransportGraph(fallback,q);
            var actual=InletPolicy.Ports(fallback);
            A(stock.Inlets.Choices.All(p=>actual.ContainsKey(p.Key) && (int)actual[p.Key]==p.Value),"fallback changed ports");
            // Keep testing real endcap spray geometry even when the bid
            // was rejected. This draft is never counted as published.
            ChainSheets raw=null;
            var eq=result.Equipment.Fresh();
            eq.ArmTier=Stock.Arms.Length;eq.BeltTier=Stock.Belts.Length;
            foreach(int v in Enumerable.Range(4,8)){
                foreach(int w in Layout.MatrixWidths(model.Chain,eq)){
                    try{raw=ChainSheets.MatrixBuild(model.Chain,eq,w,v);}
                    catch(InvalidOperationException){}
                    catch(InvalidDataException){}
                    if(raw!=null)break;
                }
                if(raw!=null)break;
            }
            A(raw!=null && raw.IsMatrix,"missing raw coating geometry");
            q=raw;
        }
        var bp=RoundTrip(q.Layouts.Pages.Single());
        MatrixGeometry(bp);
        TransportGraph(bp,q);
        var ports=InletPolicy.Ports(bp);
        A(stock.Inlets.Choices.All(p=>ports.ContainsKey(p.Key) && (int)ports[p.Key]==p.Value),"matrix mixed ports");
        int poles=bp.buildings.Count(b=>b.itemId==GameIds.TeslaTower);
        int satellites=bp.buildings.Count(b=>b.itemId==GameIds.SatelliteSubstation);
        A(poles+satellites>0 && (stock.Grid!=1 || satellites==0) && (stock.Grid!=2 || satellites>0) &&
            (stock.Grid!=3 || poles==0),"matrix power mode "+stock.Grid);
        int shared=SharedMatrixRuns(bp);
        var gates=bp.buildings.Where(b=>b.itemId==GameIds.SprayCoater).ToArray();
        A(q.Coaters==gates.Length,"matrix coater bill");
        if(stock.Spray==0){
            A(shared>0 && q.Paired>0,"matrix lacks directed shared run");
            A(q.Coaters==0 && q.Bottles==0,"unexpected spray");
        }else{
            // This recipe tree has no side exits. Count every sprayed
            // ingredient, including local intermediates, in items/minute.
            var s=result.Equipment;
            double doses=model.Chain.Steps.Where(n=>s.Applies(n.Recipe))
                .Sum(n=>n.Rate*n.Recipe.Qty.Sum()/(n.Gain*n.Recipe.Amount(n.Id)));
            int net=s.Doses+(stock.SelfSpray?(int)(s.Doses*s.Bonus+.1)-1:0);
            A(doses>0 && Math.Abs(q.PlainBottles*s.Doses-doses)<1e-6 &&
                Math.Abs(q.Bottles*net-doses)<1e-6,"matrix spray consumption");
            A(gates.Length>0 && gates.Select(g=>g.localOffset_x).Distinct().Count()==1 &&
                gates[0].localOffset_x<bp.buildings.Where(b=>b.recipeId>0).Min(b=>b.localOffset_x),"matrix endcap spray");
            A(bp.buildings.Any(b=>Stock.IsBelt(b.itemId) && b.localOffset_z==1),"missing raised drug feed");
        }
        Console.WriteLine("grid={0} spray={1} self={2} shared={3} gates={4} bottles={5:0.###} cache={6} selectedMatrix={7}",
            stock.Grid,stock.Spray,stock.SelfSpray,shared,gates.Length,q.Bottles,search.CacheHit,matrix);
        return published;
    }

    public static void MatrixChecks(string file,string blueprints){
        Stock s;var planner=Vanilla(file,out s);
        s.RowPolicy=5;s.InGame=true;s.Limit=3600;s.CanDeliver=true;s.Carry=10;
        s.CourierSpeed=6;s.CourierMaxAngle=80;
        s.Inlets=new InletPolicy(new Dictionary<int,int>{{1001,1},{1002,2},{1003,3}},30);
        foreach(int grid in new[]{0,1,2,3}){
            var cache=new RecipeSearch.Cache();s.Grid=grid;
            var plain=CheckMatrixPlan(planner,s,cache,false);
            var spray=s.Fresh();spray.Spray=1;
            var coated=CheckMatrixPlan(planner,spray,cache,false);
            spray.SelfSpray=true;
            var self=CheckMatrixPlan(planner,spray,cache,false);
            A(self!=coated && coated!=plain,"matrix spray cache isolation");
            A(plain==CheckMatrixPlan(planner,s,cache,true),"matrix warm replay");
            A(self==CheckMatrixPlan(planner,spray,new RecipeSearch.Cache(),false),"matrix independent replay");
            var boosted=s.Fresh();boosted.Spray=2;boosted.Dock=1;
            CheckMatrixPlan(planner,boosted,cache,false);
        }
        if(!String.IsNullOrEmpty(blueprints)){
            var files=Directory.GetFiles(blueprints,"*.txt");
            A(files.Length>0,"empty matrix blueprint directory");
            foreach(var path in files){
                var bp=new BlueprintData();
                A(bp.FromBase64String(File.ReadAllText(path))==BlueprintDataIOError.OK,"matrix blueprint "+path);
                MatrixGeometry(bp);
            }
            Console.WriteLine("Existing matrix pages checked: "+files.Length);
        }
        Console.WriteLine("Matrix checks passed");
    }
}
