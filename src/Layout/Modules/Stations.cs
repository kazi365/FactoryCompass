using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
namespace FactoryCompass {
    internal sealed partial class Layout {
        internal static bool Tower(int id){return id==GameIds.PLS||id==GameIds.ILS;}
        internal const string EquatorAdvice="多塔紧凑排布建议赤道带铺设";
        static int TowerPitch(bool interstellar,bool wide){
            return interstellar?(wide?28:24):(wide?18:12);
        }
        internal static bool CompactTowers(BlueprintData bp){
            var towers=bp.buildings.Where(b=>Tower(b.itemId)).ToArray();
            for(int i=0;i<towers.Length;i++)
                for(int j=0;j<i;j++){
                    var t=towers[i];var other=towers[j];
                    int gap=TowerPitch(t.itemId==GameIds.ILS||other.itemId==GameIds.ILS,true);
                    double dx=t.localOffset_x-other.localOffset_x,dy=t.localOffset_y-other.localOffset_y;
                    if(dx*dx+dy*dy<gap*gap-.01)return true;
                }
            return false;
        }
        internal static string TowerHint(BlueprintData bp){
            return CompactTowers(bp)?EquatorAdvice+"。":"";
        }
        // A plan made for a zone names it, its towers already keep their distance there.
        internal static string TowerHint(BlueprintData bp,Stock s){
            return s.Zone==null?TowerHint(bp):"按南北纬 "+s.Zone.Name+" 排布。";
        }
        // For a sheet whose stages feed each other through towers.
        internal static string FactoryHint(BlueprintData bp,Stock s){
            return TowerHint(bp,s)+"塔的供需已经设好。接通电网，给塔放好运输机。原料要有别的塔供货，副产物要一直取走。";
        }
        internal static string SiteHint(BlueprintData bp,Stock s){
            return (s.Zone==null?ChainSheets.Latitude(bp.dragBoxSize_y)+"。":"")+TowerHint(bp,s);
        }
        // The zone can contain several rings. Recommend one central ring,
        // never a range across a change of grid. Both headings in the north
        // also cover both in the south, since At mirrors the start on a turn.
        internal static string RecommendedCentre(LatitudeFit fit,LatitudeZone zone){
            var band=zone.Bands[(zone.Bands.Length-1)/2];
            int free=band.Rows-fit.Rows;
            int first=band.Low+free/2,last=band.Low+(free+1)/2;
            if(!BothWays(fit,band,first)||!BothWays(fit,band,last))return null;
            // Include one neighbouring snap on each side only if it works.
            // This is a recommendation, not an exhaustive scan of every bid.
            if(BothWays(fit,band,first-1))first--;
            if(BothWays(fit,band,last+1))last++;
            double half=(fit.Rows-1)*.5;
            // Even-height drawings straddle a grid line. Their centre is
            // half a cell from the equator even on the two innermost snaps.
            double low=band.Middle?half-Math.Floor(half):first+half,high=last+half;
            if(high==0)return "赤道";
            string end=band.Degrees(high).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+"°";
            if(low==0)return "赤道至南北纬 "+end;
            string start=band.Degrees(low).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
            return (band.Middle?"赤道两侧 ":"南北纬 ")+(low==high?"":start+"–")+end;
        }
        static bool BothWays(LatitudeFit fit,LatitudeBand band,int row){
            return fit.At(band,row)&&fit.At(band,row,true);
        }
        // Only newly planned pages reach this point. Keep all operating
        // instructions, replacing the provisional hint from the draft.
        internal static void DescribeCentre(BlueprintData page,LatitudeZone zone,string centre){
            if(centre==null)return;
            const string prefix="图纸中心";
            bool exact=page.dragBoxSize_y==zone.Rows;
            string hint=prefix+(exact?"请对准":"建议放在")+centre.Replace("南北纬","北纬或南纬")+
                (exact?"（本圈仅一行）":"")+"，不旋转或转 180°。";
            string text=page.desc??"";
            if(text.StartsWith(hint,StringComparison.Ordinal))return;
            if(text.StartsWith(prefix,StringComparison.Ordinal)){
                const string endNote="，不旋转或转 180°。";
                int stop=text.IndexOf(endNote,StringComparison.Ordinal);
                if(stop>=0)text=text.Substring(stop+endNote.Length);
            }
            text=text.Replace("按南北纬 "+zone.Name+" 排布。","").Replace(EquatorAdvice+"。","");
            // A compacted page can still carry the original height estimate.
            int i=text.IndexOf("赤道带 · 中心 ±",StringComparison.Ordinal);
            if(i>=0){
                int end=text.IndexOf("°。",i,StringComparison.Ordinal);
                if(end>=0)text=text.Remove(i,end+2-i);
            }
            page.desc=hint+text.Replace("中低纬可试放，中心约 38°。","").Replace("跨纬线风险高，建议拆分。","");
        }
        sealed class TowerLane {
            public BlueprintBuilding End,Station;
            public int Material,Order,Origin,Slot,Target,Face;
            public bool Return;
        }
        static void Wire(BlueprintBuilding a,BlueprintBuilding b,int slot=1){
            if(a.outputObj!=null)throw new InvalidDataException("物流接口已使用");
            a.outputObj=b;a.tempOutputObjIdx=b.index;a.outputToSlot=slot;
            if(!Tower(b.itemId)){
                float dx=b.localOffset_x-a.localOffset_x,dy=b.localOffset_y-a.localOffset_y;
                a.yaw=a.yaw2=Math.Abs(dx)>=Math.Abs(dy)?(dx>=0?90:270):(dy>=0?0:180);
            }
        }
        static void ExpectedPortOffset(int port,out double ex,out double ey){
            if(port>=0&&port<=2){ex=(1-port)*.999;ey=2.147;}
            else if(port>=3&&port<=5){ex=-2.148;ey=(4-port)*.999;}
            else if(port>=6&&port<=8){ex=(port-7)*.999;ey=-2.147;}
            else {ex=2.148;ey=(port-10)*.999;}
        }
        // A single setting feeds every outgoing belt. Use the busiest port,
        // preserving the player's cap and a 20% allowance for bursts. Missing
        // port measurements retain the full researched stack. Do this before
        // flow simulation, including when a compact alternative is rebuilt.
        internal static void SizeOutputStacks(BlueprintData page,double peak){
            var outlets=page.buildings.Where(b=>Stock.IsBelt(b.itemId) && b.inputObj!=null &&
                b.inputObj.itemId==GameIds.PLS);
            foreach(var ports in outlets.GroupBy(b=>b.inputObj)){
                var a=ports.Key.parameters;
                int layers=1;
                foreach(var b in ports){
                    if(b.parameters==null || b.parameters.Length<2 || b.parameters[1]<=0){
                        layers=a[328];break;
                    }
                    double flow=peak*b.parameters[1]/(.8*ArmTransport.Belt(b.itemId));
                    layers=Math.Max(layers,(int)Math.Ceiling(flow-1e-7));
                }
                a[328]=Math.Min(a[328],layers);
            }
        }
        BlueprintBuilding TowerAt(int x,int y){
            int id=s.Dock==1?GameIds.PLS:GameIds.ILS;
            var t=Piece(s.Take(new[]{id}),x,y);
            var a=t.parameters=new int[2048];
            a[320]=id==GameIds.PLS?100000:1000000;a[321]=-100000000;a[322]=240000000;
            a[323]=1;a[324]=480000;a[325]=1;a[326]=50;a[327]=50;
            a[328]=Math.Max(1,Math.Min(4,s.StationStack));
            one.Docks++;return t;
        }
        // Check local station coordinates, including after reversing the line
        // or rotating it to fit within one latitude band.
        static void ValidateTowers(BlueprintData data){
            var towers=data.buildings.Where(b=>Tower(b.itemId)).ToList();
            foreach(var tower in towers){
                int slots=tower.itemId==GameIds.PLS?4:5;
                var settings=tower.parameters;
                if(settings==null||settings.Length<329)throw new InvalidDataException("物流塔参数不全");
                var ports=new HashSet<int>();
                var used=new HashSet<int>();
                int turns=((int)Math.Round(tower.yaw/90)+4)%4;
                foreach(var b in data.buildings){
                    if(b==tower)continue;
                    double dx=b.localOffset_x-tower.localOffset_x,dy=b.localOffset_y-tower.localOffset_y;
                    bool feed=b.inputObj==tower;
                    if(!feed&&b.outputObj!=tower){
                        int gap=TowerPitch(tower.itemId==GameIds.ILS||b.itemId==GameIds.ILS,false);
                        if(Tower(b.itemId)&&dx*dx+dy*dy<gap*gap-.01||
                           !Stock.Arms.Contains(b.itemId)&&Math.Abs(dx)<1.99&&Math.Abs(dy)<1.99)
                            throw new InvalidDataException("物流塔间距不足或塔身与建筑相撞");
                        continue;
                    }
                    int port=feed?b.inputFromSlot:b.outputToSlot;
                    if(!Stock.Belts.Contains(b.itemId)||port<0||port>11||!ports.Add(port))
                        throw new InvalidDataException("物流塔带口冲突");
                    int slot=settings[193+4*port]-1,mode=feed?2:1;
                    if(WarperPort(b)){
                        if(settings[192+4*port]!=2||b.parameters==null||b.parameters.Length<1||b.parameters[0]!=GameIds.SpaceWarper)
                            throw new InvalidDataException("翘曲器带口不符");
                    }else if(slot<0||slot>=slots||settings[192+4*port]!=(feed?1:2)||
                       b.parameters==null||b.parameters.Length<1||b.parameters[0]!=settings[slot*6]||
                       settings[slot*6+1]!=mode&&settings[slot*6+2]!=mode)
                        throw new InvalidDataException("物流塔货槽、物料或供需方向不符");
                    if(slot<slots)used.Add(slot);
                    for(int i=0;i<turns;i++){double old=dx;dx=-dy;dy=old;}
                    double ex,ey;
                    ExpectedPortOffset(port,out ex,out ey);
                    if(Math.Abs(dx-ex)>.025||Math.Abs(dy-ey)>.025||b.localOffset_z>.01)
                        throw new InvalidDataException("物流塔带口未对齐");
                }
                if(ports.Count==0||ports.Count>12)throw new InvalidDataException("物流塔缺少可用接口");
                for(int i=0;i<5;i++){
                    bool reservedWarper=tower.itemId==GameIds.ILS&&i==4&&settings[6*i]==GameIds.SpaceWarper&&settings[6*i+1]==2&&settings[6*i+2]==0;
                    if((settings[6*i]>0)!=used.Contains(i)&&!reservedWarper)
                        throw new InvalidDataException("物流塔存在未接带的货槽");
                }
            }
        }
        // Minimize the bank first, then duplicate goods slots and the
        // approach to the median socket. Keeping lane order makes each
        // run routable by the existing monotone west-bank port allocator.
        static List<List<TowerLane>> SharedBank(TowerLane[] lanes,int slots,bool reserveWarper){
            int n=lanes.Length;
            var count=new int[n+1];var used=new int[n+1];
            var span=new long[n+1];var end=new int[n];
            for(int start=n-1;start>=0;--start){
                var goods=new Dictionary<int,bool>();
                count[start]=int.MaxValue;
                for(int j=start;j<n && j<start+12;j++){
                    var lane=lanes[j];
                    bool output;
                    if(goods.TryGetValue(lane.Material,out output) && output!=lane.Return)break;
                    goods[lane.Material]=lane.Return;
                    int room=slots+(reserveWarper && goods.ContainsKey(GameIds.SpaceWarper)?1:0);
                    if(goods.Count>room)break;
                    int towers=1+count[j+1],total=goods.Count+used[j+1];
                    int pivot=lanes[(start+j+1)/2].Target;
                    long length=span[j+1];
                    for(int k=start;k<=j;k++)length+=Math.Abs(lanes[k].Target-pivot);
                    if(towers>count[start] || towers==count[start] &&
                        (total>used[start] || total==used[start] && length>span[start]))continue;
                    count[start]=towers;used[start]=total;span[start]=length;end[start]=j+1;
                }
            }
            var result=new List<List<TowerLane>>();
            for(int i=0;i<n;i=end[i]){
                var pack=new List<TowerLane>();
                for(int j=i;j<end[i];j++)pack.Add(lanes[j]);
                result.Add(pack);
            }
            return result;
        }
        List<List<TowerLane>> PackTowers(TowerLane[] lanes){
            int maxPorts=s.WestBank?12:6;
            int baseSlots=s.Dock==1?4:(s.DockWarper?4:5);
            var own=OwnBank(lanes,maxPorts,baseSlots);
            return mixedDocks==null&&s.SharedWarpers?ShareWarpers(lanes,own.Count)??own:own;
        }
        List<List<TowerLane>> OwnBank(TowerLane[] lanes,int maxPorts,int baseSlots){
            if(s.WestBank && (Joint!=null || s.IntegratedMall))
                return SharedBank(lanes,baseSlots,s.Dock==2 && s.DockWarper);
            var packs=new List<List<TowerLane>>();
            var current=new List<TowerLane>();
            var distinct=new HashSet<int>();
            foreach(var lane in lanes){
                bool addsNew=!distinct.Contains(lane.Material);
                int slotCap=s.Dock==2&&s.DockWarper&&(distinct.Contains(GameIds.SpaceWarper)||lane.Material==GameIds.SpaceWarper)?5:baseSlots;
                if(current.Count>0&&(current.Count>=maxPorts||addsNew&&distinct.Count>=slotCap||
                    s.WestBank&&current.Any(p=>p.Material==lane.Material&&p.Return!=lane.Return))){
                    packs.Add(current);
                    current=new List<TowerLane>();
                    distinct.Clear();
                }
                current.Add(lane);
                distinct.Add(lane.Material);
            }
            if(current.Count>0)packs.Add(current);
            return packs;
        }
        void Docks(){
            if(s.Inlets!=null){FitInlets();return;}
            TowerPorts();
        }

        void TowerPorts(){
            if(s.Dock==0)return;
            var demand=parts.Where(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>1&&b.parameters[0]>0&&
                b.outputObj!=null&&b.inputObj==null&&!one.Discharge.ContainsKey(b.index)&&!one.SideOutlets.ContainsKey(b.index)).ToArray();
            var inputs=demand.Select(b=>new TowerLane{End=b,Material=b.parameters[0],Target=(int)b.localOffset_y}).OrderBy(l=>l.Target).ToArray();
            var outputs=one.Discharge.Concat(one.SideOutlets).Select(k=>new TowerLane{End=parts[k.Key],Material=k.Value,Target=(int)parts[k.Key].localOffset_y}).OrderBy(l=>l.Target).ToArray();
            if(inputs.Length==0||outputs.Length==0)throw new InvalidOperationException("物流塔缺少进出料口");
            int west=(int)Math.Floor(parts.Min(b=>b.localOffset_x)),east=(int)Math.Ceiling(parts.Max(b=>b.localOffset_x));
            int tower=s.Dock==1?GameIds.PLS:GameIds.ILS;
            if(!s.Unlocked(tower))throw new InvalidOperationException(s.Name(tower)+" 未解锁，请选择纯带模式");
            if(s.WestBank){
                foreach(var lane in outputs)lane.Return=true;
                var lanes=inputs.Concat(outputs).OrderBy(l=>l.Target).ToArray();
                if(lanes.Select(l=>l.Target).Distinct().Count()!=lanes.Length)
                    throw new InvalidDataException("同侧进出带重叠");
                var packs=PackTowers(lanes);
                if(s.InGame&&s.Left(tower)<packs.Count)
                    one.NoteTowerStock("要 "+packs.Count+" 座"+s.Name(tower)+"，背包里不够，也可以改用传送带进料");
                Mount(lanes,packs,west,-1);
                return;
            }
            var inPacks=s.DockSide==2?new List<List<TowerLane>>():PackTowers(inputs);
            var outPacks=s.DockSide==1?new List<List<TowerLane>>():PackTowers(outputs);
            if(s.InGame){
                int need=inPacks.Count+outPacks.Count;
                if(s.Left(tower)<need)one.NoteTowerStock("要 "+need+" 座"+s.Name(tower)+"，背包里不够，也可以改用传送带进料");
            }
            // Small module pages can turn just beyond the two-cell port stub.
            // Keep the full approach for the collider's extended body.
            shortDock=s.ShortDock&&!parts.Any(p=>p.itemId==GameIds.ParticleCollider);
            if(s.DockSide==0){
                int w=DockMargin(inputs.Length),e=DockMargin(outputs.Length);
                east=Math.Max(east,west+TowerPitch(s.Dock==2,true)-w-e);
            }
            if(s.DockSide!=2)Mount(inputs,inPacks,west,-1);
            if(s.DockSide!=1)Mount(outputs,outPacks,east,1);
        }
        // A side port can turn east at any clear row at least three
        // cells from the tower centre. Fit the existing inlet rows to
        // actual sockets before adding a separate turning corridor.
        static int? StraightWest(TowerLane[] lanes)
        {
            if (lanes.Length>9) return null;
            int mid = lanes[lanes.Length/2].Target;
            int? best = null;
            int bestCost = int.MaxValue;
            for (int y=lanes.First().Target; y<=lanes.Last().Target; ++y)
            {
                if (lanes.Any(l=>Math.Abs(l.Target-y)==2) ||
                    lanes.Count(l=>l.Target<y-1)>3 || lanes.Count(l=>l.Target>y+1)>3) continue;
                int cost = lanes.Sum(l=>Math.Abs(l.Target-y)) + Math.Abs(mid-y);
                if (cost < bestCost) { best=y; bestCost=cost; }
            }
            return best;
        }

        // Build the physical polyline first, then orient each connection.
        void WestPorts(TowerLane[] lanes, int edge)
        {
            // Slide the bank as a unit. Maintain tower pitch, prefer
            // fewer overlapping bends, and never extend the existing
            // vertical envelope. The extra straight cell after each
            // fractional stub is required by native paste clearance.
            int[] goals = lanes.Select(l => l.Target).ToArray();
            int[] starts = lanes.Select(l => l.Origin).ToArray();
            var towers = lanes.Select(l => l.Station).Distinct().ToArray();
            int lo = Math.Min(goals.Min(),Math.Min(starts.Min(),(int)towers.Min(t=>t.localOffset_y)));
            int hi = Math.Max(goals.Max(),Math.Max(starts.Max(),(int)towers.Max(t=>t.localOffset_y)));
            int shift = 0, cost = int.MaxValue;
            int[] turns = null;
            for (int delta = -3; delta <= 3; delta++)
            {
                if (starts.Min()+delta<lo || starts.Max()+delta>hi ||
                    towers.Any(t=>t.localOffset_y+delta<lo || t.localOffset_y+delta>hi)) continue;
                var candidate = ShopTurns(starts.Select(y=>y+delta).ToArray(),goals);
                int score = candidate.Max() * (hi-lo+1) + lanes.Sum(l=>Math.Abs(l.Target-l.Origin-delta));
                if (score >= cost) continue;
                cost = score; shift = delta; turns = candidate;
            }
            foreach (var lane in lanes) lane.Origin += shift;
            foreach (var t in towers) t.localOffset_y = t.localOffset_y2 = t.localOffset_y + shift;
            for (int i = 0; i < turns.Length; ++i) if (turns[i] > 0) turns[i]++;
            // Keep a full cell after each fractional socket. Use the
            // actual body, not the nearest belt, to bound the station
            // approach. Refineries and chemical plants overhang their
            // sorter runs, and the collider extends two cells farther.
            int x = edge - 3 - Math.Max(turns.Max(),1);
            foreach (var p in parts)
                if (p.recipeId > 0)
                    x = Math.Min(x,(int)p.localOffset_x-BodyPadding(p,true)-4);
            foreach (var t in lanes.Select(l => l.Station).Distinct())
                t.localOffset_x = t.localOffset_x2 = x;
            foreach (var lane in lanes)
            {
                var tower = lane.Station;
                int cy = (int)tower.localOffset_y;
                double dx, dy;
                ExpectedPortOffset(lane.Slot, out dx, out dy);
                var stub = Piece(s.Take(Stock.Belts), x + (float)dx, cy + (float)dy,
                    lane.Face == 0 ? 270 : lane.Face > 0 ? 180 : 0);
                stub.inputToSlot = 1;
                var run = new List<BlueprintBuilding> { stub };
                int y = lane.Origin;
                if (lane.Face != 0)
                {
                    int column = x + (int)Math.Round(dx);
                    // The three rear ports fan around the outside of the
                    // north/south ports. Their stub points west.
                    if (lane.Slot >= 3 && lane.Slot <= 5)
                    {
                        stub.yaw = stub.yaw2 = 90;
                        column = x - 3 - (lane.Slot == 4 ? 1 : 0);
                        for (int i = x - 3; i >= column; --i)
                            run.Add(ShopBelt(i, cy + (int)Math.Round(dy), 270));
                        for (int j = cy + (int)Math.Round(dy) + lane.Face; j != y + lane.Face; j += lane.Face)
                            run.Add(ShopBelt(column, j, 0));
                    }
                    else
                        for (int j = cy + lane.Face * 3; j != y + lane.Face; j += lane.Face)
                            run.Add(ShopBelt(column, j, 0));
                    for (int i = column + 1; i <= x + 2; i++) run.Add(ShopBelt(i, y, 90));
                }
                int bend = x + 2 + turns[lane.Order];
                for (int i = x + 3; i < lane.End.localOffset_x; i++)
                {
                    run.Add(ShopBelt(i, y, 90));
                    if (i == bend)
                        while (y != lane.Target)
                        {
                            y += Math.Sign(lane.Target - y);
                            run.Add(ShopBelt(i, y, 90));
                        }
                }
                if (y != lane.Target) throw new InvalidDataException("塔带转弯空间不足");
                run.Add(lane.End);
                stub.parameters = lane.End.parameters;
                lane.End.parameters = new int[0];
                if (lane.Return)
                {
                    run.Reverse();
                    Wire(stub, tower, lane.Slot);
                    var outlets = one.SideOutlets.ContainsKey(lane.End.index) ? one.SideOutlets : one.Discharge;
                    outlets.Remove(lane.End.index);
                    outlets.Add(stub.index, lane.Material);
                }
                else
                {
                    stub.inputObj = tower;
                    stub.tempInputObjIdx = tower.index;
                    stub.inputFromSlot = lane.Slot;
                }
                for (int i = 1; i < run.Count; i++) Wire(run[i - 1], run[i]);
            }
        }

        // The foot of a tower is a cross. Three cells from its middle a turning
        // lane only touches the arm, two rows to either side. The game lets the
        // first three cells of a lane lie under the docks of its own tower: the
        // port, the cell in front and one more. On a side port that is the
        // first step after the bend.
        static bool PassesFoot(TowerLane l,BlueprintBuilding station){
            int y=(int)Math.Round(station.localOffset_y),step=Math.Sign(l.Target-l.Origin);
            int first=station!=l.Station?0:l.Face==0?2:1;
            for(int row=l.Origin+first*step;(l.Target-row)*step>=0;row+=step)
                if(Math.Abs(row-y)<=2)return true;
            return false;
        }
        // How far a passing belt keeps from the middle of a tower, in metres.
        const double TowerFoot=4+LatitudePair.Ball+.02;
        bool shortDock;
        int DockMargin(int lanes){
            if(shortDock)return lanes+3;
            // The collider's outer body reaches the port stub even at a
            // seven-cell centre distance. Keep the full routing corridor.
            bool straight=lanes==1&&!s.IntegratedMall&&s.StationStack>1&&!one.SpecialLine&&
                !parts.Any(p=>p.itemId==GameIds.ParticleCollider);
            return straight?4:lanes+7;
        }
        void Mount(TowerLane[] lanes,List<List<TowerLane>> packs,int edge,int side){
            // West bank feeds the plant. East bank exports. Up to 3 facing ports
            // plus up to 3 north/south wrap ports per tower keep strictly monotonic Y.
            // The normal station bank must be usable outside the equatorial
            // strip. Only an explicit narrow-site request can shrink it.
            bool feed=side<0,bus=feed&&s.IntegratedMall;
            // A shop stacks its stations from south to north, where a row has
            // the same height at every latitude.
            bool wide=s.WestBank ? !s.Narrow : s.Narrow||s.SiteWidth>0||s.SiteHeight>0&&!bus;
            int pitch=TowerPitch(s.Dock==2||mixedDocks!=null,wide),last=-999;
            // One straight connection needs no wrapping corridor. The
            // station still owns its fractional port stub and one full cell.
            int x=edge+side*DockMargin(lanes.Length);
            bool shop=bus;
            // Preserve the original spare cell for two-shop banks.
            if(shop&&!wide&&packs.Count==2&&s.SiteHeight<=0)pitch++;
            int firstY=lanes[lanes.Length/2].Target;
            if(s.WestBank){
                var origins=packs.Select((p,i)=>p[p.Count/2].Target-i*pitch).ToArray();
                firstY=(int)Math.Round(origins.Average());
            }
            int? straight=s.WestBank && packs.Count==1 ? StraightWest(lanes) : null;
            // Interstellar stations stand 24 rows or more apart. A column of
            // three or more only fits near the equator, so every second one
            // moves out and the bank needs half the height.
            // The same helps on a low site, with a step that leaves the outer
            // station a free row past its neighbours.
            bool low=shop&&!s.WestBank&&s.SiteHeight>0&&(packs.Count-1)*pitch+3>s.SiteHeight;
            bool zigzag=shop&&!s.WestBank&&(s.Dock==2&&packs.Count>2||low&&packs.Count>1);
            int rise=!zigzag?pitch:low&&s.Dock==1?7:pitch/2,outside=26;
            if(low){
                double apart=s.Dock==2?29.1:15.1,up=rise*Latitude.Row;
                outside=(int)Math.Ceiling(Math.Sqrt(apart*apart-up*up)/(s.Zone==null?Latitude.Row:s.Zone.Narrowest));
            }
            int bank=0;
            int orderIndex=0;
            var banked=new List<BlueprintBuilding>();
            foreach(var pack in packs){
                int y=Math.Max(last+pitch,pack[pack.Count/2].Target);
                bool centered=shop&&packs.Count>1;
                if(centered)y=(int)Math.Floor((shopTop-rise*(packs.Count-1))*.5)+bank*rise;
                if(s.WestBank)y=Math.Max(last+pitch,Math.Min(y,firstY+bank*pitch));
                if(straight.HasValue)y=straight.Value;
                last=y;
                if(mixedDocks!=null)InletPolicy.UseTower(s,mixedDocks[bank]);
                var t=TowerAt(x,y);int[] a=t.parameters;
                var goods=pack.Select(p=>p.Material).Distinct().ToList();
                int southCount=pack.Count>=5?1:0;
                if(centered&&bank==0)southCount=0;
                if(centered&&bank==packs.Count-1)southCount=Math.Max(0,pack.Count-3);
                if(s.WestBank)southCount=Math.Max(0,(pack.Count-3)/2);
                bank++;
                bool hasRemote=false;
                for(int j=0;j<pack.Count;j++){
                    var p=pack[j];int ix=goods.IndexOf(p.Material);
                    if(straight.HasValue){
                        int delta=p.Target-y;
                        p.Origin=p.Target;
                        if(delta < -1){
                            p.Face=-1;
                            p.Slot=9-pack.Count(l=>l.Target<y-1)+j;
                        }else if(delta>1){
                            p.Face=1;
                            p.Slot=j-pack.Count(l=>l.Target<=y+1);
                        }else{
                            p.Face=0;
                            p.Slot=10+delta;
                        }
                    }else if(pack.Count<=3){
                        int delta=j-pack.Count/2;
                        p.Face=0;p.Slot=feed?10+delta:4-delta;p.Origin=y+delta;
                    }else if(j<southCount){
                        int extra=southCount-1-j;
                        p.Face=-1;p.Slot=feed?(extra<3?8-extra:5):6;p.Origin=y-3-extra;
                    }else if(j<southCount+3){
                        int delta=(j-southCount)-1;
                        p.Face=0;p.Slot=feed?10+delta:4-delta;p.Origin=y+delta;
                    }else{
                        int nk=j-(southCount+3);
                        p.Face=1;p.Slot=feed?nk:2-nk;p.Origin=y+3+nk;
                    }
                    p.Station=t;p.Order=orderIndex++;
                    int mode;s.Trade.TryGetValue(p.Material,out mode);
                    bool demand=feed&&!p.Return;
                    int flow=demand?2:1;
                    a[6*ix]=p.Material;
                    a[6*ix+1]=s.Dock==2&&mode==2?0:flow;
                    a[6*ix+2]=s.Dock==1||mode==1?0:flow;
                    if(a[6*ix+2]!=0)hasRemote=true;
                    a[6*ix+3]=s.Dock==1?1000:5000;
                    a[192+4*p.Slot]=demand?1:2;a[193+4*p.Slot]=ix+1;
                }
                banked.Add(t);
                bool fetches=warperHubs==null?hasRemote:warperHubs[banked.Count-1]==banked.Count-1;
                if(s.Dock==2&&s.DockWarper&&fetches&&!goods.Contains(GameIds.SpaceWarper)){
                    a[6*WarperSlot]=GameIds.SpaceWarper;
                    a[6*WarperSlot+1]=2;
                    a[6*WarperSlot+2]=0;
                    a[6*WarperSlot+3]=100;
                }
            }
            if(s.WestBank){
                WestPorts(lanes,edge);
                LinkWarpers(banked.ToArray());
                warperHubs=null;
                return;
            }
            int[] turns=null;
            int exit=2;
            if(shop){
                turns=ShopTurns(lanes.Select(l=>l.Origin).ToArray(),lanes.Select(l=>l.Target).ToArray());
                // Two tiles for the station port and a straight exit. A lane
                // that turns beside a station has to pass its foot.
                foreach(var l in lanes.Where(l=>l.Origin!=l.Target))
                    if(lanes.Any(o=>PassesFoot(l,o.Station)))
                        exit=Math.Max(exit,(int)Math.Ceiling(TowerFoot/(s.Zone==null?Latitude.Row:s.Zone.Narrowest))-turns[l.Order]);
                x=edge-1-exit-turns.Max();
                int column=0;
                foreach(var t in lanes.Select(l=>l.Station).Distinct())
                    t.localOffset_x=t.localOffset_x2=zigzag&&column++%2==1?x-outside:x;
            }
            foreach(var l in lanes){
                int originY=l.Origin;
                int bend=shop?x+exit+turns[l.Order]:x-side*((shortDock?3:5)+(l.Target>originY?lanes.Length-1-l.Order:l.Order));
                var t=l.Station;
                int ty=(int)Math.Round(t.localOffset_y),tx=(int)Math.Round(t.localOffset_x);
                double ex,ey;
                ExpectedPortOffset(l.Slot,out ex,out ey);
                float stubYaw=l.Face==0?90:l.Face>0?(feed?0:180):(feed?180:0);
                var stub=Piece(s.Take(Stock.Belts),tx+(float)ex,ty+(float)ey,stubYaw);
                stub.inputToSlot=1;
                BlueprintBuilding tip=feed?stub:l.End;
                if(feed){
                    stub.inputObj=t;stub.tempInputObjIdx=t.index;stub.inputFromSlot=l.Slot;
                    if(l.Face!=0){
                        int dirY=l.Face;
                        int portX=tx+(int)Math.Round(ex);
                        var step=Piece(s.Take(Stock.Belts),portX,ty+3*dirY,dirY>0?0:180);
                        step.inputToSlot=1;
                        Wire(stub,step);
                        tip=step;
                        if(originY!=ty+3*dirY)tip=FeedCell(tip,portX,originY);
                        for(int px=portX+1;px<=tx+2;px++)tip=FeedCell(tip,px,originY);
                    }
                }
                int row=feed?originY:l.Target,dest=feed?l.Target:originY;
                if(shop){
                    int finish=(int)l.End.localOffset_x;
                    if(tx+3<finish){
                        var start=ShopBelt(tx+3,row,90);Wire(tip,start);tip=start;
                    }else{
                        Wire(tip,l.End);stub.parameters=l.End.parameters;l.End.parameters=new int[0];continue;
                    }
                    if(row!=dest){
                        tip=ShopRun(tip,bend,row);
                        tip=ShopRun(tip,bend,dest);
                    }
                    ShopRun(tip,finish,dest,l.End);
                    stub.parameters=l.End.parameters;l.End.parameters=new int[0];
                    continue;
                }
                int begin=feed?x+3:(int)l.End.localOffset_x+1;
                int end=feed?(int)l.End.localOffset_x-1:x-3;
                for(int xx=begin;xx<=end;xx++){
                    var cell=Piece(s.Take(Stock.Belts),xx,row,90);cell.inputToSlot=1;
                    Wire(tip,cell);tip=cell;
                    if(xx==bend)while(row!=dest){row+=Math.Sign(dest-row);tip=FeedCell(tip,xx,row);}
                }
                if(row!=dest)throw new InvalidDataException("无法对齐物流带");
                if(feed){
                    Wire(tip,l.End);stub.parameters=l.End.parameters;l.End.parameters=new int[0];
                }else{
                    if(l.Face!=0){
                        int dirY=l.Face;
                        int portX=x+(int)Math.Round(ex);
                        for(int px=x-2;px<=portX;px++)tip=FeedCell(tip,px,originY);
                        if(originY!=ty+3*dirY)tip=FeedCell(tip,portX,ty+3*dirY);
                    }
                    Wire(tip,stub);Wire(stub,t,l.Slot);
                    stub.parameters=l.End.parameters;l.End.parameters=new int[0];
                    var outlets=one.SideOutlets.ContainsKey(l.End.index)?one.SideOutlets:one.Discharge;
                    outlets.Remove(l.End.index);
                    outlets.Add(stub.index,l.Material);
                }
            }
        }
    }
}
