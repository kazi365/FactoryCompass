using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace FactoryCompass {
    // A station is whichever tower suits the sheet, the last two are one kind.
    internal enum InletKind { Auto, Belt, Box, Station, Planet, Star }

    // Map contains explicit choices only. Mode zero retains the per-page default.
    internal sealed class InletPolicy {
        internal readonly Dictionary<int,int> Choices;
        internal readonly int Distance;
        internal InletPolicy(IDictionary<int,int> choices,int distance){
            Choices=new Dictionary<int,int>(choices);
            if(Choices.Any(p=>p.Key<=0 || p.Value<1 || p.Value>MostKinds) || distance<1 || distance>650)
                throw new InvalidOperationException("进料方式或配送距离无效");
            Distance=distance;
        }
        internal const int MostKinds=5;
        // How the goods come in. Which tower brings them is up to Tower().
        internal InletKind Get(int item){
            int k;
            return !Choices.TryGetValue(item,out k)?InletKind.Auto:k>3?InletKind.Station:(InletKind)k;
        }
        // The one tower that may bring these goods, or 0.
        internal static int Tower(Stock s,int item){
            int k;
            if(s.Inlets==null||!s.Inlets.Choices.TryGetValue(item,out k)||s.TransferGoods!=null&&s.TransferGoods.Contains(item))return 0;
            return k==(int)InletKind.Planet?GameIds.PLS:k==(int)InletKind.Star?GameIds.ILS:0;
        }
        // Takes the tower that all of the goods agree on. False when two kinds
        // are asked for, or another than the one that stands there already.
        internal static bool Agree(Stock s,IEnumerable<int> goods){
            var asked=goods.Select(id=>Tower(s,id)).Where(id=>id>0).Distinct().ToArray();
            if(asked.Length==0)return true;
            if(asked.Length>1)return false;
            UseTower(s,asked[0]);
            return true;
        }
        internal static void UseTower(Stock s,int tower){
            if(!s.Unlocked(tower))throw new InvalidOperationException("未解锁"+s.Name(tower));
            s.Dock=tower==GameIds.PLS?1:2;
            s.DockWarper=s.Dock==2&&(s.DockWarper||s.Facilities!=null&&s.Facilities.WarpDrive&&s.Unlocked(GameIds.SpaceWarper));
        }
        internal static InletKind Kind(Stock s,int item){
            if(s.TransferGoods!=null && s.TransferGoods.Contains(item))return InletKind.Station;
            InletKind k=s.Inlets==null?InletKind.Auto:s.Inlets.Get(item);
            if(k==InletKind.Auto){
                if(s.Dock!=0&&s.DockSide!=2)return InletKind.Station;
                return s.IntegratedMall&&s.Mode==2?InletKind.Box:InletKind.Belt;
            }
            return k;
        }
        internal static bool TowerFeed(Stock s,int item){
            return s.Inlets==null?s.Dock!=0&&s.DockSide!=2:Kind(s,item)==InletKind.Station;
        }
        // Whether towers bring every ingredient, and the proliferator too.
        internal static bool TowerFed(Stock s,Formula f){
            return s.Inlets==null||f.In.All(id=>TowerFeed(s,id))&&(!s.Applies(f)||TowerFeed(s,GameIds.Proliferator(s.Grade)));
        }
        // A joined sheet puts other modules around a belt head. Its straight
        // way out has to stay free, and no belt may run into a tower.
        internal static bool Reachable(BlueprintData bp){
            if(!Layout.AccessibleEnds(bp))return false;
            try{CheckStationAisles(bp);Ports(bp);return true;}
            catch(InvalidOperationException){return false;}
            catch(InvalidDataException){return false;}
        }
        internal static string Name(InletKind k){
            return k==InletKind.Box?"配送箱":k==InletKind.Station?"物流塔":k==InletKind.Planet?"行星塔":k==InletKind.Star?"星际塔":k==InletKind.Belt?"传送带":"自动";
        }
        internal static bool ExternalBox(BlueprintBuilding b){
            return b.itemId==GameIds.Dispenser && b.parameters!=null && b.parameters.Length>3 &&
                b.parameters[1]==2 && b.inputObj!=null && b.inputObj.itemId==GameIds.SmallStorage;
        }
        internal static void CheckStationAisles(BlueprintData bp){
            // Recheck after the regular compactor has contracted the grid.
            // A radial lead is legitimate. Crossing the station body sideways
            // is not, even when that belt is elevated.
            foreach(var station in bp.buildings.Where(x=>Layout.Tower(x.itemId))){
                foreach(var b in bp.buildings){
                    if(!Stock.IsBelt(b.itemId) || b.inputObj==station || b.outputObj==station)continue;
                    double x=Math.Abs(b.localOffset_x-station.localOffset_x);
                    double y=Math.Abs(b.localOffset_y-station.localOffset_y);
                    if(x>=3.1 || y>=3.1)continue;
                    var next=b.outputObj;
                    // Side ports can turn through (2,3) and (3,3). Reject
                    // only crossings in front of the three central sockets.
                    bool lateral=next!=null && Stock.IsBelt(next.itemId) &&
                        (x<.5 && Math.Abs(next.localOffset_x-b.localOffset_x)>.5 ||
                         y<.5 && Math.Abs(next.localOffset_y-b.localOffset_y)>.5);
                    if(b.localOffset_z>.01 || lateral)
                        throw new InvalidOperationException("进料带侵入物流塔端口预留区");
                }
            }
        }
        // Read the final physical graph, not the requested selector or a page-wide flag.
        internal static Dictionary<int,InletKind> Ports(BlueprintData bp){
            var a=bp.buildings;
            var taken=new HashSet<int>(a.Where(b=>b.outputObj!=null).Select(b=>b.outputObj.index));
            var ports=new Dictionary<int,InletKind>();
            Action<int,InletKind> add=(id,k)=>{
                InletKind prior;
                if(ports.TryGetValue(id,out prior)&&prior!=k)throw new InvalidDataException("同一材料存在冲突的进料方式");
                ports[id]=k;
            };
            foreach(var b in a){
                if(ExternalBox(b))add(b.filterId,InletKind.Box);
                if(!Stock.IsBelt(b.itemId) || b.parameters==null || b.parameters.Length<2 ||
                    b.parameters[0]<=0 || b.outputObj==null)continue;
                if(b.inputObj!=null && Layout.Tower(b.inputObj.itemId))add(b.parameters[0],InletKind.Station);
                else if(b.inputObj==null&&!taken.Contains(b.index))add(b.parameters[0],InletKind.Belt);
            }
            return ports;
        }
    }

    // Distances are route estimates, never inferred from this one page.
    // Use round trips, a handling allowance at each end and 20% reserve.
    internal sealed class BoxSupply {
        internal int Count,Delay;
        internal double PerSecond;
        internal static BoxSupply Size(Stock s,int id,double rate){
            int distance=s.Inlets.Distance;
            if(!s.CanDeliver)throw new InvalidOperationException("尚未解锁物流配送科技，请改用传送带或物流塔");
            if(!s.Unlocked(GameIds.Dispenser)||!s.Unlocked(GameIds.SmallStorage)||
                !s.Unlocked(GameIds.LogisticsBot)||!(s.CourierSpeed>0)||s.Carry<1)
                throw new InvalidOperationException("请先解锁小型储物仓、配送器和配送运输机");
            if(!(distance/200.0*180/Math.PI<=s.CourierMaxAngle+1e-6))
                throw new InvalidOperationException(s.Name(id)+" 超出配送航程，请调低预估距离或改用传送带");
            int leg=1+(int)Math.Ceiling(distance/s.CourierSpeed);
            double energy=DispenserComponent.courierEnergyTakeOff+2.0*distance*DispenserComponent.courierEnergyPerMeter;
            double charge=150000*60.0/Math.Max(1,energy);
            double speed=.8*s.Carry/(2.0*leg);
            int count=Math.Max(1,(int)Math.Ceiling(rate/(60*speed)-1e-8));
            double supply=Math.Min(charge*s.Carry*.8,count*speed);
            if(count>10 || rate>60*supply+1e-6)
                throw new InvalidOperationException(s.Name(id)+" 配送运力不足，请缩短配送距离或改用带或塔");
            return new BoxSupply{Count=count,Delay=2*leg,PerSecond=supply};
        }
    }

    internal sealed partial class Layout {
        sealed class PortLead {
            internal BlueprintBuilding Stub,Target;
            internal PatchBoard.Gap Path;
            internal bool Exit;
        }
        // What stands on the ground, and what a raised belt has to avoid.
        HashSet<int> MarkParts(PatchBoard board,int l,int d0,int r,int top){
            var occupied=new HashSet<int>();
            foreach(var b in parts){
                if(Stock.IsArm(b.itemId))continue;
                bool belt=Stock.IsBelt(b.itemId);
                // Finished sections hold machines that were turned already.
                bool turn=!belt&&TurnedBody(b);
                int padx=belt?0:Math.Max(1,BodyPadding(b,!turn)),pady=belt?0:Math.Max(1,BodyPadding(b,turn));
                // The native collider extends through the third cell on
                // every face. Only the tower's own leads may enter this zone.
                if(Tower(b.itemId))padx=pady=3;
                int bx=(int)Math.Round(b.localOffset_x),by=(int)Math.Round(b.localOffset_y);
                for(int i=Math.Max(l,bx-padx);i<=Math.Min(r,bx+padx);i++)
                for(int j=Math.Max(d0,by-pady);j<=Math.Min(top,by+pady);j++){
                    int cell=board.At(i-l,j-d0);
                    if(occupied.Add(cell))board.Reserve(cell);
                    if(!belt||b.localOffset_z!=0)board.Roof(cell);
                }
            }
            return occupied;
        }
        // Prepare real endpoints BEFORE compaction. The original belts are
        // immutable obstacles on a routing board. The new exterior leads use
        // precisely the same negotiated connector solver as folded shelves.
        void FitInlets(){
            one.HasMixedPorts=true;
            var exits=one.Discharge.Concat(one.SideOutlets).ToDictionary(p=>p.Key,p=>p.Value);
            var incoming=new HashSet<int>(parts.Where(b=>b.outputObj!=null).Select(b=>b.outputObj.index));
            var heads=parts.Where(b=>Stock.IsBelt(b.itemId)&&b.parameters.Length>1&&b.parameters[0]>0&&
                b.outputObj!=null&&b.inputObj==null&&!incoming.Contains(b.index)&&!exits.ContainsKey(b.index)).ToList();
            var boxes=heads.Where(b=>InletPolicy.Kind(s,b.parameters[0])==InletKind.Box).ToList();
            var towers=heads.Where(b=>InletPolicy.Kind(s,b.parameters[0])==InletKind.Station).ToList();
            var direct=heads.Except(towers).Except(boxes).ToList();
            // Goods for the next section of a closed line leave on their belts.
            // A shop keeps its by-products in tanks, not in a tower that fills up.
            Func<int,bool> open=id=>s.BeltGoods!=null&&(s.BeltGoods.Contains(id)||s.ShopClosed&&Layout.Stored(id));
            one.TowerOut=s.Dock!=0&&s.DockSide!=1&&exits.Values.Any(id=>!open(id));
            bool cut=exits.Values.Any(open);
            one.TowerIn=towers.Count!=0;
            if(towers.Count==0&&boxes.Count==0&&!one.TowerOut&&!cut)return;
            // Pages with ordinary tower ports only still use the original
            // bank and all its direct connectors, including inter-page goods.
            var asked=towers.Select(b=>InletPolicy.Tower(s,b.parameters[0])).ToArray();
            bool plain=asked.All(id=>id==0||id==(s.Dock==1?GameIds.PLS:GameIds.ILS));
            if(s.Dock!=0 && s.DockSide==0 && direct.Count==0 && boxes.Count==0 && !cut && plain){
                TowerPorts();return;
            }
            int savedDock=s.Dock;
            bool savedWarper=s.DockWarper;
            try{
            // Goods without a wish of their own go where the others go.
            if(s.Dock==0 && towers.Count>0){
                int most=asked.FirstOrDefault(id=>id>0);
                if(most>0)InletPolicy.UseTower(s,most);
                else s.Dock=s.Unlocked(GameIds.PLS)?1:2;
            }
            if((one.TowerIn||one.TowerOut)&&!s.Unlocked(s.Dock==1?GameIds.PLS:GameIds.ILS))
                throw new InvalidOperationException("未解锁所需物流塔");
            var targets=towers.Concat(one.TowerOut?exits.Where(p=>!open(p.Value)).Select(p=>parts[p.Key]):Enumerable.Empty<BlueprintBuilding>())
                .OrderBy(b=>b.localOffset_y).ThenBy(b=>b.index).ToList();
            // Towers of one kind stand together in the bank.
            int main=s.Dock==1?GameIds.PLS:GameIds.ILS;
            Func<int,bool,int> towerOf=(id,exit)=>{int own=exit?0:InletPolicy.Tower(s,id);return own>0?own:main;};
            bool two=targets.Select(b=>towerOf(exits.ContainsKey(b.index)?exits[b.index]:b.parameters[0],exits.ContainsKey(b.index))).Distinct().Count()>1;
            if(two)targets=targets.OrderBy(b=>towerOf(b.parameters[0],exits.ContainsKey(b.index))).ToList();
            int x0=(int)Math.Floor(parts.Min(b=>b.localOffset_x));
            int x1=(int)Math.Ceiling(parts.Max(b=>b.localOffset_x));
            int y0=(int)Math.Floor(parts.Min(b=>b.localOffset_y));
            int y1=(int)Math.Ceiling(parts.Max(b=>b.localOffset_y));
            CheckSite(x1-x0,y1-y0);
            var leads=new List<PortLead>();
            if(targets.Count>0){
                var lanes=new List<TowerLane>();
                int left=x0-4,y=Math.Min(y0,(y0+y1-targets.Count)/2)-1;
                for(int i=0;i<targets.Count;i++){
                    var b=targets[i];
                    y=Math.Max(y+1,Math.Min((int)b.localOffset_y,y1+1-targets.Count+i));
                    var stub=FeedCell(null,left,y);
                    bool exit=exits.ContainsKey(b.index);
                    stub.parameters=b.parameters;b.parameters=NoParameters;
                    lanes.Add(new TowerLane{Target=y,End=stub,Return=exit,Material=stub.parameters[0]});
                    if(exit){
                        var map=one.Discharge.ContainsKey(b.index)?one.Discharge:one.SideOutlets;
                        map.Remove(b.index);map.Add(stub.index,exits[b.index]);
                    }
                    leads.Add(new PortLead{Stub=stub,Target=b,Exit=exit});
                }
                bool west=s.WestBank;
                s.WestBank=true;
                try{
                    var ordered=lanes.ToArray();
                    if(two)MountBoth(ordered,lane=>towerOf(lane.Material,lane.Return),left);
                    else Mount(ordered,PackTowers(ordered),left,-1);
                }finally{s.WestBank=west;}
            }
            // Each footprint includes the demand storage, the stacked
            // dispenser, its sorter reach and its own belt injection cell.
            // Spread adjacent box requests over available faces of the page.
            var depots=new List<BlueprintBuilding>();
            var peak=boxes.GroupBy(p=>p.parameters[0]).ToDictionary(g=>g.Key,g=>g.Max(p=>Math.Max(1,p.parameters[1])));
            foreach(var b in boxes.OrderByDescending(p=>p.parameters[1])){
                int id=b.parameters[0],rate=Math.Max(1,b.parameters[1]);
                BoxSupply supply;
                if(!one.BoxSupplies.TryGetValue(id,out supply)){
                    // Multiple heads of the same item use equal fleets. Budget
                    // for the busiest head, including any split lane.
                    supply=BoxSupply.Size(s,id,peak[id]);
                    one.BoxSupplies.Add(id,supply);
                }
                int best=int.MaxValue,x=0,y=0,side=-1;
                for(int k=0;k<4;k++){
                    if(k==1 && targets.Count!=0)continue;
                    bool horizontal=k==1 || k==3;
                    int low=horizontal?y0:x0,high=horizontal?y1:x1;
                    for(int j=low-1;j<=high+1;j++){
                        int bx=horizontal?(k==1?x0-5:x1+5):j;
                        int by=horizontal?j:(k==0?y0-5:y1+5);
                        int cost=(int)(Math.Abs(bx-b.localOffset_x)+Math.Abs(by-b.localOffset_y));
                        if(cost>=best||depots.Any(d=>Math.Abs(d.localOffset_x-bx)<4&&Math.Abs(d.localOffset_y-by)<4))continue;
                        best=cost;x=bx;y=by;side=k;
                    }
                }
                if(side<0)throw new InvalidOperationException("入口太密，配送箱缺少安装位置");
                var box=Store(x,y,id,true,true);
                depots.Add(box);
                var depot=parts.Last();
                depot.parameters[0]=0;depot.parameters[3]=0;
                int dx=side==1?1:side==3?-1:0,dy=side==0?1:side==2?-1:0;
                var stub=FeedCell(null,x+2*dx,y+2*dy);
                Arm(new End(box,side,0),new End(stub,stub.localOffset_x),id);
                if(ArmTransport.Rate(s,parts.Last())+1e-6<rate)
                    throw new InvalidOperationException(s.Name(id)+" 需求箱出料不足，请升级分拣器或改用带或塔");
                if(!s.ExternalSender){
                    s.Take(new[]{GameIds.LogisticsBot},supply.Count);
                    one.Couriers+=supply.Count;
                }
                b.parameters=NoParameters;
                leads.Add(new PortLead{Stub=stub,Target=b});
            }
            // Only exposed ports are allowed to reach the perimeter. A box
            // injection loses its open-head label, so it can never be supplied
            // a second time as an unrestricted external belt.
            int l=(int)Math.Floor(parts.Min(b=>b.localOffset_x))-3;
            int r=(int)Math.Ceiling(parts.Max(b=>b.localOffset_x))+3;
            int d0=(int)Math.Floor(parts.Min(b=>b.localOffset_y))-3;
            int top=(int)Math.Ceiling(parts.Max(b=>b.localOffset_y))+3;
            var board=new PatchBoard(r-l+1,top-d0+1,false){Hug=s.ExitLanes!=null};
            Func<BlueprintBuilding,int> at=b=>board.At((int)Math.Round(b.localOffset_x)-l,(int)Math.Round(b.localOffset_y)-d0);
            MarkParts(board,l,d0,r,top);
            foreach(var b in direct)leads.Add(new PortLead{Target=b});
            foreach(var p in exits.Where(p=>!one.TowerOut||open(p.Value)))leads.Add(new PortLead{Target=parts[p.Key],Exit=true});
            foreach(var run in leads){
                int from=run.Stub==null?0:at(run.Stub),to=at(run.Target);
                run.Path=run.Exit?board.Join(to,from):board.Join(from,to);
            }
            board.Connect();
            foreach(var run in leads){
                var first=run.Exit?run.Target:run.Stub;
                var end=run.Exit?run.Stub:run.Target;
                var tip=first;
                foreach(int cell in run.Path.Cells){
                    tip=FeedCell(tip,board.X(cell)+l,board.Y(cell)+d0,board.Z(cell));
                    if(first==null)first=tip;
                }
                if(tip==null)throw new InvalidDataException("进料端口缺少带头");
                if(end!=null)Wire(tip,end);
                if(run.Stub!=null)continue;
                if(run.Exit){
                    var map=one.Discharge.ContainsKey(first.index)?one.Discharge:one.SideOutlets;
                    int id=map[first.index];map.Remove(first.index);map.Add(tip.index,id);
                    tip.parameters=first.parameters;first.parameters=NoParameters;
                }else{
                    first.parameters=end.parameters;end.parameters=NoParameters;
                }
            }
            }finally{s.Dock=savedDock;s.DockWarper=savedWarper;}
        }
        // The kind of each tower of a bank with both kinds.
        int[] mixedDocks;
        void MountBoth(TowerLane[] lanes,Func<TowerLane,int> kind,int edge){
            int dock=s.Dock;bool warper=s.DockWarper;
            var packs=new List<List<TowerLane>>();
            var docks=new List<int>();
            foreach(var group in lanes.GroupBy(kind)){
                InletPolicy.UseTower(s,group.Key);
                foreach(var pack in PackTowers(group.ToArray())){packs.Add(pack);docks.Add(group.Key);}
            }
            mixedDocks=docks.ToArray();
            try{Mount(lanes,packs,edge,-1);}
            finally{mixedDocks=null;s.Dock=dock;s.DockWarper=warper;}
        }
    }

    public sealed partial class ChainSheets {
        internal readonly Dictionary<int,BoxSupply> BoxSupplies=new Dictionary<int,BoxSupply>();
        internal bool HasMixedPorts;
        internal string PortNote(Stock s){
            string text="按物品标记接入带头和物流塔。";
            if(BoxSupplies.Count==0)return text;
            text+="同星配送，单程约 "+s.Inlets.Distance+" 米。";
            if(s.ExternalSender)return text+"由图外供货端派机。";
            return text+"每个需求箱配机 "+string.Join("、",BoxSupplies.OrderBy(p=>p.Key)
                .Select(p=>s.Name(p.Key)+"×"+p.Value.Count).ToArray())+"。";
        }
        internal bool IntakeNetwork { get {return TowerIn||HasMixedPorts;} }
        internal void CheckInlets(Stock s){
            if(s.Inlets==null)return;
            var actual=new Dictionary<int,InletKind>();
            foreach(var bp in Layouts.Pages){
                if(!Layout.AccessibleEnds(bp))throw new InvalidOperationException("混合进料口受阻，请更换进料方式");
                if(HasMixedPorts && bp.buildings.Any(x=>Layout.Tower(x.itemId)))
                    InletPolicy.CheckStationAisles(bp);
                foreach(var pair in InletPolicy.Ports(bp)){
                    if(!NetInlets.ContainsKey(pair.Key))continue;
                    var choice=s.Inlets.Get(pair.Key);
                    if(choice!=InletKind.Auto&&choice!=pair.Value)
                        throw new InvalidOperationException(s.Name(pair.Key)+" 无法按指定方式进料，请调整入口");
                    actual[pair.Key]=pair.Value;
                }
            }
            foreach(var bp in Layouts.Pages)foreach(var b in bp.buildings){
                if(b.inputObj==null||!Layout.Tower(b.inputObj.itemId)||b.parameters==null||b.parameters.Length<2||
                    !NetInlets.ContainsKey(b.parameters[0]))continue;
                int tower=InletPolicy.Tower(s,b.parameters[0]);
                if(tower>0&&tower!=b.inputObj.itemId)
                    throw new InvalidOperationException(s.Name(b.parameters[0])+" 无法用"+s.Name(tower)+"进料，请调整入口");
            }
            foreach(var id in NetInlets.Keys)
                if(!actual.ContainsKey(id))throw new InvalidOperationException(s.Name(id)+" 缺少实际进料口");
        }
    }
}
