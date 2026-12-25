using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass
{
    internal sealed partial class Layout
    {
        // 0 keeps the template. 1 replays it with free-end trimming,
        // -1 preserves leads, larger values explore neighbouring pitches.
        internal int Refinement;

        static bool StepAlong(BlueprintBuilding a, BlueprintBuilding b, int dx, int dy)
        {
            return b!=null && b.itemId==a.itemId && b.inputObj==null &&
                b.localOffset_x==a.localOffset_x+dx && b.localOffset_y==a.localOffset_y+dy;
        }

        // Slide the two half-height transitions inwards until the next
        // projection is occupied. Work from either bank. Keep a straight
        // landing beyond the slope, never move a bend, tap or device stub.
        void ShortenBridges(BlueprintBuilding[] previous, bool[] pinned)
        {
            if(!parts.Any(b=>Stock.IsBelt(b.itemId)&&b.localOffset_z==.5f))return;
            var space=new BeltSpace(parts.Count);
            foreach(var b in parts)if(Stock.IsBelt(b.itemId))space.Check(b);
            space.ProtectOpenPorts(parts);
            for(int pass=0;pass<2;pass++){
                bool reverse=pass!=0;
                foreach(var start in parts){
                    if(start.localOffset_z!=0 || start.inputObj!=null || !Stock.IsBelt(start.itemId))continue;
                    var ramp=reverse?previous[start.index]:start.outputObj;
                    if(ramp==null || ramp.localOffset_z!=.5f)continue;
                    int dx=(int)(ramp.localOffset_x-start.localOffset_x),dy=(int)(ramp.localOffset_y-start.localOffset_y);
                    if(Math.Abs(dx)+Math.Abs(dy)!=1 || !StepAlong(start,ramp,dx,dy))continue;
                    var foot=start;
                    while(!pinned[ramp.index] && ramp.parameters.Length==0){
                        var crest=reverse?previous[ramp.index]:ramp.outputObj;
                        if(!StepAlong(ramp,crest,dx,dy)||crest.localOffset_z!=1 || pinned[crest.index] ||
                            crest.parameters.Length!=0 || space.Crossed(foot,ramp) || space.Crossed(ramp,crest))break;
                        var top=reverse?previous[crest.index]:crest.outputObj;
                        if(!StepAlong(crest,top,dx,dy)||top.localOffset_z!=1 || pinned[top.index] ||
                            top.parameters.Length!=0 || space.Crossed(crest,top))break;
                        var land=reverse?previous[top.index]:top.outputObj;
                        if(!StepAlong(top,land,dx,dy)||land.localOffset_z!=1)break;
                        ramp.localOffset_z=ramp.localOffset_z2=0;
                        crest.localOffset_z=crest.localOffset_z2=.5f;
                        foot=ramp;ramp=crest;
                    }
                }
            }
        }

        // A straight extension of a marked port can be left for the player
        // only if the approach remains clear at every height. Reserve its
        // direction for power placement and check the final rotated page.
        void TrimFreeEnds(BlueprintBuilding[] previous,bool[] pinned,bool[] removed)
        {
            var space=new BeltSpace(parts.Count);
            foreach(var b in parts)if(Stock.IsBelt(b.itemId))space.Check(b);
            space.ProtectOpenPorts(parts);
            foreach(var end in parts){
                if(!Stock.IsBelt(end.itemId)||end.inputObj!=null||end.localOffset_z!=0||
                    end.parameters.Length<2||end.parameters[0]<=0)continue;
                bool exit=end.outputObj==null;
                if(!exit && previous[end.index]!=null)continue;
                int dir=((int)Math.Round(end.yaw/90)+(exit?2:0))&3;
                int dx=AxisX[dir],dy=AxisY[dir];
                var tip=end;
                while(!pinned[tip.index]){
                    var next=exit?previous[tip.index]:tip.outputObj;
                    if(!StepAlong(tip,next,dx,dy)||next.localOffset_z!=0||pinned[next.index]||
                       next.parameters.Length!=0||space.Crossed(tip,next))break;
                    var after=exit?previous[next.index]:next.outputObj;
                    if(!StepAlong(next,after,dx,dy)||after.localOffset_z!=0)break;
                    removed[tip.index]=true;tip=next;
                }
                if(tip==end)continue;
                tip.parameters=end.parameters;
                if(!exit){previous[tip.index]=null;continue;}
                tip.outputObj=null;tip.tempOutputObjIdx=-1;tip.outputToSlot=end.outputToSlot;
                var ports=one.Discharge.ContainsKey(end.index)?one.Discharge:one.SideOutlets;
                int item;
                if(ports.TryGetValue(end.index,out item)){
                    ports.Remove(end.index);ports.Add(tip.index,item);
                }
            }
        }

        // A shorter internal belt should not move the work to the player.
        // Count only actual open ends. Tangent ends already touch the edge.
        internal struct Approach
        {
            internal int Ports, Interior, Cells;
            internal bool Fits(Approach old)
            {
                return Ports<=old.Ports && Interior<=old.Interior && Cells<=old.Cells;
            }
        }

        internal static Approach Approaches(BlueprintData page)
        {
            var result=new Approach();
            var incoming=new bool[page.buildings.Length];
            foreach(var b in page.buildings)
                if(b.outputObj!=null && Stock.IsBelt(b.itemId))incoming[b.outputObj.index]=true;
            foreach(var b in page.buildings){
                if(b.parameters==null || b.parameters.Length<2 || b.parameters[0]<=0 || !Stock.IsBelt(b.itemId))continue;
                bool exit=b.outputObj==null;
                if(!exit && (b.inputObj!=null || incoming[b.index]))continue;
                result.Ports++;
                int x=(int)b.localOffset_x,y=(int)b.localOffset_y;
                int right=page.dragBoxSize_x-1,top=page.dragBoxSize_y-1;
                if(x<=0 || y<=0 || x>=right || y>=top)continue;
                int dir=((int)Math.Round(b.yaw/90)+(exit?0:2))&3;
                result.Interior++;
                result.Cells+=dir==0?top-y:dir==1?right-x:dir==2?y:x;
            }
            return result;
        }

        // The projection of the former PortAudit script, including intermediate points on stretched
        // belts. A tangent port at a boundary can also be reached from outside.
        internal static bool AccessibleEnds(BlueprintData page)
        {
            bool[] incoming;
            var blocked=Occupied(page,out incoming);
            int right=page.dragBoxSize_x-1,top=page.dragBoxSize_y-1;
            foreach(var b in page.buildings){
                if(!Stock.IsBelt(b.itemId)||b.parameters==null||b.parameters.Length<2||b.parameters[0]<=0)continue;
                bool exit=b.outputObj==null;
                if(!exit && (b.inputObj!=null||incoming[b.index]))continue;
                int x=(int)b.localOffset_x,y=(int)b.localOffset_y;
                if(x<=0||x>=right||y<=0||y>=top)continue;
                int dir=((int)Math.Round(b.yaw/90)+(exit?0:2))&3;
                int dx=AxisX[dir],dy=AxisY[dir];
                for(x+=dx,y+=dy;x>=0 && x<=right && y>=0 && y<=top;x+=dx,y+=dy)
                    if(blocked.Contains(GridKey(x,y)))return false;
            }
            return true;
        }
        static HashSet<int> Occupied(BlueprintData page,out bool[] incoming)
        {
            var blocked=new HashSet<int>();
            incoming=new bool[page.buildings.Length];
            foreach(var b in page.buildings){
                if(Stock.IsArm(b.itemId))continue;
                int x=(int)Math.Round(b.localOffset_x),y=(int)Math.Round(b.localOffset_y);
                if(Stock.IsBelt(b.itemId)){
                    ReserveBelt(blocked,b);
                    if(b.outputObj!=null)incoming[b.outputObj.index]=true;
                }else{
                    bool turn=((int)Math.Round(b.yaw/90)&1)!=0;
                    if(b.itemId==GameIds.Refinery)turn=!turn;
                    int w=BodyPadding(b,!turn),h=BodyPadding(b,turn);
                    for(int i=x-w;i<=x+w;i++)for(int j=y-h;j<=y+h;j++)blocked.Add(GridKey(i,j));
                }
            }
            return blocked;
        }
    }

    public sealed partial class ChainSheets
    {
        // Only scalar decisions are needed to rebuild a disposable draft.
        // The original graph, its power memo and its stock are never edited.
        internal FloorPlan FloorMap;
        bool replay,compactGrid,denseGrid,west,tight,narrowCoating;
        int shelfMode,exitMode,routePass;
        internal void RememberRoute(Stock s,bool compact,bool dense,int pass)
        {
            routePass=pass;
            replay=true;compactGrid=compact;denseGrid=dense;
            shelfMode=s.Shelves;west=s.WestBank;pipedWarpers=s.SharedWarpers;tight=s.TightShelves;
            narrowCoating=s.NarrowCoating;exitMode=s.Outlet;
        }

        Stock ReplayStock(Stock setup)
        {
            var stock=setup.Fresh();
            if(replay){
                stock.WestBank=west;stock.SharedWarpers=pipedWarpers;stock.TightShelves=tight;stock.Shelves=shelfMode;
                stock.NarrowCoating=narrowCoating;stock.Outlet=exitMode;
            }
            return stock;
        }

        static int BeltPieces(ChainSheets q)
        {
            return q.Layouts.Pages.Sum(p=>p.buildings.Count(b=>Stock.IsBelt(b.itemId)));
        }

        internal bool DominantLayout(ChainSheets next)
        {
            if(next==null || next==this || next.Area>Area || next.Parts>Parts+WarperBelt(next) || next.LargestPage>LargestPage+WarperBelt(next) ||
                next.Layouts.Pages.Count>Layouts.Pages.Count || next.Missing>Missing ||
                next.Docks>Docks || next.Power>Power+1e-9 || next.Constraints.Count>Constraints.Count ||
                (Coaters>0 && next.Coaters==0) || next.TransportBound<.999999 ||
                next.NetInlets.Count!=NetInlets.Count || NetInlets.Any(p=>!next.NetInlets.ContainsKey(p.Key) ||
                    Math.Abs(p.Value-next.NetInlets[p.Key])>1e-7) ||
                next.TotalMW>TotalMW+1e-9 || BeltPieces(next)>BeltPieces(this)+WarperBelt(next))return false;
            int high=RaisedBelts(next),old=RaisedBelts(this);
            if(WarperBelt(next)>0)old=Math.Max(old,Math.Min(high,old+8));
            return high<=old && (next.Area<Area || next.Parts<Parts || high<old ||
                next.Layouts.Pages.Count<Layouts.Pages.Count || next.Docks<Docks);
        }

        internal bool VerifyProcess(AutoPlan model,Stock setup,Func<bool> stop,ref int forecasts,ChainSheets prior=null)
        {
            var page=RoundTripModule(Layouts.Pages.Single(),true);
            if(Docks==0 && !Layout.AccessibleEnds(page))return false;
            Layouts.Pages[0]=page;
            var plan=model.Chain;
            forecasts++;
            Trial=ForecastLine(plan,setup,stop,false,true);
            if(!AutoPlan.Verified(this) || PlantBalance.At(Trial.Rate,model.Product)<model.PerMinute*FlowResult.Target ||
                plan.Steps.Where(n=>n.IsFinal).Any(n=>PlantBalance.At(Trial.Delivered,n.Id)+1e-6<n.Rate*FlowResult.Target))
                return false;
            var feed=plan.Active.Where(n=>n.Recipe==null && n.Import>1e-8).ToDictionary(n=>n.Id,n=>n.Import);
            forecasts++;
            PackedSupply=PassSupply(plan,setup,feed,stop,model.Product,model.PerMinute) &&
                StableIntakes(model,setup,feed,stop,prior??this);
            return PackedSupply;
        }

        // Screen cheap geometry before serializing and simulating. A module's
        // six-hour check must run on the complete reassembled set.
        internal ChainSheets PolishPage(SupplyChain plan,Stock setup,Func<bool> stop,bool module,
            ref int forecasts,AutoPlan model=null,bool shared=false)
        {
            if(stop())throw new OperationCanceledException();
            if(plan==null || !module && model==null || !Single || Modular || SpecialLine || IntegratedMall || !AutoPlan.Verified(this) ||
                setup.KeepLanes || setup.PreferHistory || (!replay && FloorMap==null) ||
                setup.Limit>0 && setup.Limit<=150 && !setup.Unlocked(GameIds.SorterII))return this;

            var old=Layouts.Pages[0];
            var approach=Docks==0?Layout.Approaches(old):new Layout.Approach();
            // Compare lead work only with a usable bill. At a hard cap an
            // over-limit template cannot be pasted at all. The replacement
            // still needs clear projected approaches and full validation.
            bool compareLeads=Docks==0 && (setup.Limit<=0 || Parts<=setup.Limit);
            // A flat packed tower already used anchored stretches and
            // compact power. It has no open approaches or ramps to shorten.
            if(module && shelfMode>0 && compactGrid && RaisedBelts(this)==0)return this;
            if(shared && (Coaters==0 || setup.KeepOrder || setup.RowPolicy!=0 ||
                setup.Feed!=0 || setup.Outlet!=0))return this;
            var candidates=new List<ChainSheets>();
            int remaining=2;
            Action<Stock,FloorPlan,int> probe=(s,map,pass)=>{
                if(stop())throw new OperationCanceledException();
                try{
                    bool alternate=pass>=2 && !(shared && s.Shelves==0);
                    int cap=candidates.Count<remaining?Area:
                        candidates.Select(p=>p.Area).OrderBy(a=>a).ElementAt(remaining-1);
                    var line=AssembleOne(plan,s,false,map==null&&(alternate||compactGrid),map,
                        map==null&&(alternate||denseGrid),null,pass,cap,Parts);
                    var bp=line.Layouts.Pages[0];
                    if(!FitsPage(bp,setup) || !DominantLayout(line) || shared && line.Coaters>Coaters ||
                        compareLeads && !Layout.Approaches(bp).Fits(approach) ||
                        bp.dragBoxSize_y>old.dragBoxSize_y && (setup.Narrow || old.dragBoxSize_y<=44 && bp.dragBoxSize_y>44) ||
                        line.Docks>0 && Layout.CompactTowers(bp) && !Layout.CompactTowers(old) ||
                        module && !ModuleOutputs(bp).SetEquals(ModuleOutputs(old)))return;
                    candidates.Add(line);
                }catch(InvalidOperationException){}catch(InvalidDataException){}
            };
            var stock=ReplayStock(setup);
            if(shared){
                if(shelfMode==0){
                    var serial=stock.Fresh();
                    serial.Shelves=0;
                    probe(serial.Fresh(),null,5);
                    probe(serial,null,6);
                    // Continuous feeds always outrank shelf proposals. Test
                    // them immediately, spending the very same two slots.
                    var line=TryPolish(candidates,plan,setup,stop,module,model,ref forecasts,ref remaining);
                    if(line!=this || remaining==0)return line;
                    candidates.Clear();
                }
                // Both panels draw from one elevated drug belt. Single-use
                // module rails also admit a short inline feed at the tower.
                // Retain the incumbent shelf family. Rank the other shapes by
                // drug corridor and aisle width before routing the best four.
                // Replaying the source on a tower also tests its inline feed.
                int keep=module || shelfMode>0?6:0;
                var alternatives=Enumerable.Range(keep,(module?6:12)-keep)
                    .OrderBy(i=>Layout.CoatingSpace(i+5)+1+(i+5)%3).Take(4).OrderBy(i=>i);
                foreach(int i in Enumerable.Range(0,keep).Concat(alternatives)){
                    var alt=setup.Fresh();
                    alt.WestBank=module;
                    alt.TightShelves=i%2==0;
                    alt.NarrowCoating=true;
                    alt.Shelves=module?(i%3==0?1:i%3==1?6:8):
                        i<6 && shelfMode>0?shelfMode:1+i%9;
                    probe(alt,null,i+5);
                }
            }else probe(stock,FloorMap,1);
            // FloorLine has no free-end pass, so both signs replay the same page.
            if(!shared && !module && Docks==0 && FloorMap==null && candidates.Count==0)probe(stock.Fresh(),null,-1);
            // Rebuild up to three neighbouring shelf contours. Fit the
            // horizontal pitch to actual cell demand, including coated rails.
            if(!shared && !module && !Planar && setup.Dock==0 && setup.Feed==0 && setup.Outlet==0 &&
                !setup.KeepOrder && setup.RowSpan==0 && setup.RowPolicy==0 && Parts<=3200 &&
                (Coaters>0 || Area>=260) && plan.Stages>=3){
                for(int i=0;i<3;i++){
                    var alt=setup.Fresh();
                    alt.TightShelves=true;alt.NarrowCoating=Coaters>0;
                    alt.Shelves=shelfMode>0 && i==0 ? shelfMode : i+1;
                    probe(alt,null,i+2);
                }
                if(Coaters==0 && !candidates.Any(q=>q.Area<=Area*.8))
                    foreach(var map in FloorPlan.Facing(plan,setup,stop,true).Take(3))probe(setup.Fresh(),map,1);
            }
            return TryPolish(candidates,plan,setup,stop,module,model,ref forecasts,ref remaining);
        }

        ChainSheets TryPolish(List<ChainSheets> candidates,SupplyChain plan,Stock setup,Func<bool> stop,
            bool module,AutoPlan model,ref int forecasts,ref int remaining){
            foreach(var line in candidates.OrderBy(q=>q.Area).ThenBy(q=>q.Parts).ThenBy(RaisedBelts)){
                if(stop())throw new OperationCanceledException();
                if(remaining==0)break;
                remaining--;
                try{
                    if(module){
                        line.Layouts.Pages[0]=RoundTripModule(line.Layouts.Pages[0],false);
                        forecasts++;
                        line.Trial=line.Forecast(plan,setup,stop,false,0,true);
                        if(!AutoPlan.Verified(line) || plan.Steps.Any(n=>
                            PlantBalance.At(line.Trial.Delivered,n.Id)+1e-6<n.Rate*FlowResult.Target))continue;
                    }else if(!line.VerifyProcess(model,setup,stop,ref forecasts,this))continue;
                    line.Raw=module?Raw:RawValuation.Total(plan.Data,line.NetInlets);
                    line.FloorArm=line.Planar?setup.ArmTier:0;
                    return line;
                }catch(InvalidOperationException){}catch(InvalidDataException){}
            }
            return this;
        }
    }
}
