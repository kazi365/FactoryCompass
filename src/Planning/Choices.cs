using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        public bool Balanced;
        public int Variant;
        public FlowResult Trial;
        public int Area {get{return Layouts.Pages.Sum(b=>b.dragBoxSize_x*b.dragBoxSize_y);}}
        public int Parts {get{return Layouts.Pages.Sum(b=>b.buildings.Length);}}
        public int ServiceArea,Installed,Hardest;
        public double FillMinutes;
        // Normalize site comparisons. One service square on each side of
        // each page. Six connection belts per input, or an external supply row.
        void EstimateSpecial(int product,double target){
            SpecialProduct=product;
            SpecialTarget=target;
            int inputs=TowerIn?0:Layouts.Pages.SelectMany(bp=>bp.buildings).Count(b=>
                Stock.Belts.Contains(b.itemId)&&b.parameters!=null&&b.parameters.Length>1&&b.parameters[0]>0&&
                b.outputObj!=null&&b.inputObj==null&&!Discharge.ContainsKey(b.index)&&!SideOutlets.ContainsKey(b.index));
            EstimateSite(inputs,0);
        }
        void EstimateSite(int inputs,int outside){
            int links=Bots?0:6*inputs;
            ServiceArea=Layouts.Pages.Sum(p=>(p.dragBoxSize_x+2)*(p.dragBoxSize_y+2))+links;
            Installed=Parts+links;
            if(Bots&&outside>0){ServiceArea+=(4*outside+4)*6;Installed+=2*outside+(outside+2)/3;}
        }
        void Estimate(SupplyChain plan){
            EstimateSite(Layouts.Strips.Sum(r=>r.Feeds.Length),plan.Active.Count(n=>n.Import>1e-7));
            if(Shelf.Count==0)return;
            var work=new Dictionary<int,double>();
            foreach(var item in Shelf)Plan.Add(work,item.Key,item.Value);
            foreach(var n in plan.Steps){
                double units=PlantBalance.At(work,n.Id);
                if(units<=0)continue;
                if(units/Capacity[n.Id]>FillMinutes){FillMinutes=units/Capacity[n.Id];Hardest=n.Id;}
                var f=n.Recipe;
                for(int j=0;j<f.In.Length;j++){
                    var source=plan.Nodes[f.In[j]];
                    if(source.Recipe==null||source.Input<=0)continue;
                    double local=Math.Max(0,1-source.Borrow/source.Input);
                    Plan.Add(work,source.Id,units*f.Qty[j]*local/(f.Amount(n.Id)*n.Gain));
                }
            }
        }
        public string Title {
            get {
                if(Modular)return (BeltCopies?"独立并行 · ":"塔进塔出 · ")+Level.Count+" 张";
                if(IntegratedMall)return "一体超市";
                if(IsMatrix)return "紧凑矩阵 · "+OutfeedName;
                if(Single)return "一体产线 · "+OutfeedName;
                string shape=Variant>=16?"独立供料":Layouts.Strips.Any(v=>v.Form==6)?"专用共线":Layouts.Strips.Any(v=>v.Form==5)?"双侧直连":Balanced?"分路供铁":Joined?"原矿共线":Layouts.Strips.Any(v=>v.Form==3)?"五带续接":Layouts.Strips.Any(v=>v.Form==2)?"双排":"单排";
                return shape+(Layouts.Pages.Count>1?"分段":"")+" · "+(Bots?"配送":"带运");
            }
        }
        public string Key {
            get {return (Balanced?"P":Joined?"J":"S")+(Bots?"D":"B")+string.Join("",Layouts.Strips.Select(r=>r.Form.ToString()).ToArray());}
        }
        public readonly Dictionary<int,int> Shelf=new Dictionary<int,int>();
        public static List<ChainSheets> Compare(SupplyChain plan,Stock stock) {
            if(stock.IntegratedMall)return new List<ChainSheets>{Mall(plan,stock)};
            if(stock.Single)return new List<ChainSheets>{One(plan,stock)};
            var s=stock.Fresh();s.Suite=true;
            var versions=new List<ChainSheets>();
            bool can=s.CanDeliver&&s.Unlocked(GameIds.Dispenser)&&s.Unlocked(GameIds.LogisticsBot);
            if(s.Mode==2&&!can)throw new InvalidOperationException("配送器或运输机尚未解锁，请改用传送带。");
            var end=plan.Steps.Where(n=>n.IsFinal).OrderBy(n=>n.Id).ToList();
            bool priority=end.Select(n=>n.Id).SequenceEqual(new[]{GameIds.BeltI,GameIds.SorterI,GameIds.AssemblerI}) && end.All(n=>n.Machines.Count==1)
                && end.Select(n=>n.Recipe.Id).SequenceEqual(new[]{84,85,45}) && end[2].Final>=4;
            string last="";
            // Return false only when a merged stage needs its original split.
            // Static throughput cannot predict arrivals at a shared depot.
            Func<Func<ChainSheets>,bool> tryRow=make=>{
                ChainSheets row=null;
                try{
                    row=make();
                    if(row==null || versions.Any(v=>v.Key==row.Key))return true;
                    row.Variant=s.Variant;row.Audit(plan,s);row.Estimate(plan);
                    if(row.Layouts.CombinedProcess){
                        row.Trial=row.Forecast(plan,s);
                        if(!AutoPlan.Verified(row))return false;
                    }
                    versions.Add(row);
                    return true;
                }catch(InvalidOperationException e){last=e.Message;}
                 catch(System.IO.InvalidDataException e){last=e.Message;}
                return row==null || !row.Layouts.CombinedProcess;
            };
            foreach(bool bots in new[]{false,true}) {
                if(bots&&(!can || s.Mode==1 || s.Shape==3 || !s.InGame&&s.Mode==0) || !bots&&s.Mode==2)continue;
                if(s.Feed!=2&&s.Shape<2){
                    if(priority){var p=s.Fresh();p.Balanced=true;tryRow(()=>Compact(plan,p,bots));}
                    tryRow(()=>Compact(plan,s,bots));
                    if(!bots&&s.Shape==0&&end.Select(n=>n.Id).SequenceEqual(new[]{GameIds.BeltI,GameIds.SorterI})){
                        var line=s.Fresh();line.Shape=1;tryRow(()=>Compact(plan,line,false));
                    }
                }
                var shapes=s.Shape==0?(s.Variant>=16?new[]{1}:s.Variant>=10?new[]{s.Variant%2==0?1:2}:new[]{0,1,2}):new[]{s.Shape};
                foreach(int shape in shapes){
                    var variant=s.Fresh();variant.Shape=shape;
                    if(!tryRow(()=>Stages(plan,variant,bots)))
                        tryRow(()=>Stages(plan,variant,bots,false));
                }
            }
            if(versions.Count==0)throw new InvalidOperationException(last!=""?last:"当前无可用布局，请改选供料或降低目标。");
            return versions.OrderBy(x=>x.Missing).ThenBy(x=>x.Constraints.Count)
                    .ThenByDescending(x=>x.Balanced).ThenBy(x=>x.Layouts.Pages.Count)
                    .ThenByDescending(x=>x.Bots).ThenBy(x=>x.Area).ThenBy(x=>x.Parts).ToList();
        }
        void ConfigureStores(SupplyChain plan,Stock s){
            if(s.Limits.Count==0)return;
            var outputs=Layouts.Pages.SelectMany(p=>p.buildings)
                .Where(a=>Stock.Arms.Contains(a.itemId)&&a.outputObj!=null&&a.outputObj.itemId==GameIds.SmallStorage
                        && a.inputObj!=null&&(a.inputObj.recipeId>0||IntegratedMall&&Stock.Belts.Contains(a.inputObj.itemId)))
                .ToLookup(a=>IntegratedMall?(int)a.filterId:a.inputObj.recipeId,a=>a.outputObj);
            foreach(var n in plan.Steps.Where(q=>q.IsFinal)) {
                int desired;
                if(!s.Limits.TryGetValue(n.Id,out desired))continue;
                var boxes=outputs[IntegratedMall?n.Id:n.Recipe.Id].Distinct()
                    .Where(b=>b.parameters!=null&&b.parameters.Length>=40&&b.parameters[10]==n.Id).ToList();
                if(boxes.Count==0)continue;
                int stack=Math.Max(1,s.Stack(n.Id));
                int slots=Math.Max(boxes.Count,Math.Min(boxes.Count*30*Math.Max(1,s.BoxDepth),(int)Math.Ceiling(desired/(double)stack)));
                Shelf[n.Id]=slots*stack;
                for(int i=0;i<boxes.Count;i++) {
                    var b=boxes[i];
                    int take=slots/boxes.Count+(i<slots%boxes.Count?1:0);
                    var bp=Layouts.Pages.First(z=>z.buildings.Contains(b));
                    bool depot=bp.buildings.Any(piece=>piece.itemId==GameIds.Dispenser&&piece.inputObj==b);
                    while(take>0){
                        int now=Math.Min(take,30);take-=now;
                        b.parameters[0]=30-now;
                        for(int j=0;j<30;j++)b.parameters[10+j]=j<now?n.Id:0;
                        if(take==0)break;
                        if(depot||s.Limit>0&&bp.buildings.Length>=s.Limit){Shelf[n.Id]-=take*stack;Warn(Layouts.Pages.IndexOf(bp),"受配送器或蓝图上限限制，已减少库存格");break;}
                        var upper=new BlueprintBuilding{index=bp.buildings.Length,areaIndex=0,itemId=GameIds.SmallStorage,modelIndex=b.modelIndex,
                            localOffset_x=b.localOffset_x,localOffset_x2=b.localOffset_x,localOffset_y=b.localOffset_y,localOffset_y2=b.localOffset_y,
                            tempOutputObjIdx=-1,parameters=new int[110],content=""};
                        upper.parameters[1]=9;Layout.OnTop(upper,b,2);
                        bp.buildings=bp.buildings.Concat(new[]{upper}).ToArray();AddBill(Layouts.Bill,GameIds.SmallStorage,1);b=upper;
                    }
                }
                if(!IntegratedMall&&n.Input>0)Warn(0,s.Name(n.Id)+" 也要供给上游，箱内可用量会变化");
            }
        }
    }
}
