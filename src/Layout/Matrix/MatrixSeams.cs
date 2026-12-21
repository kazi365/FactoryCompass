using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        static bool SeamBelt(BlueprintBuilding b){return b!=null && Stock.IsBelt(b.itemId);}

        // The working grid is integral. Restore each compressed flat 3-cell
        // span first. No tap can reference its movable midpoint.
        void SeamUnstretch(){
            int count=parts.Count;
            for(int i=0;i<count;i++){
                var b=parts[i];var c=b.outputObj;
                if(!SeamBelt(b)||!SeamBelt(c))continue;
                if(b.localOffset_x!=(int)b.localOffset_x || b.localOffset_y!=(int)b.localOffset_y)continue;
                if(c.localOffset_x==(int)c.localOffset_x && c.localOffset_y==(int)c.localOffset_y)continue;
                var d=c.outputObj;
                int dx=Math.Sign(c.localOffset_x-b.localOffset_x),dy=Math.Sign(c.localOffset_y-b.localOffset_y);
                if(!SeamBelt(d) || Math.Abs(dx)+Math.Abs(dy)!=1 || b.localOffset_z!=d.localOffset_z ||
                    d.localOffset_x-b.localOffset_x!=3*dx || d.localOffset_y-b.localOffset_y!=3*dy)
                    throw new InvalidDataException("不支持特殊接口");
                c.localOffset_x=c.localOffset_x2=b.localOffset_x+dx;
                c.localOffset_y=c.localOffset_y2=b.localOffset_y+dy;
                var e=Piece(b.itemId,c.localOffset_x+dx,c.localOffset_y+dy,c.yaw,c.localOffset_z);
                s.Used[b.itemId]++;
                e.inputToSlot=1;
                c.outputObj=null;
                Wire(c,e);Wire(e,d);
            }
        }

        // Retain one straight, untapped tile on each accessible perimeter
        // port. Neither external deposit nor product label is lost.
        void SeamTrim(){
            var anchored=new HashSet<int>();
            var prev=new BlueprintBuilding[parts.Count];
            foreach(var b in parts){
                if(Stock.IsArm(b.itemId)){
                    anchored.Add(b.inputObj.index);anchored.Add(b.outputObj.index);
                }
                if(SeamBelt(b)&&SeamBelt(b.outputObj))prev[b.outputObj.index]=b;
            }
            var remove=new bool[parts.Count];
            foreach(var b in parts){
                if(!SeamBelt(b)||b.parameters.Length<2 || b.parameters[0]<=0 ||
                    anchored.Contains(b.index)||b.localOffset_z!=0)continue;
                bool output=b.outputObj==null;
                if(!output&&prev[b.index]!=null)continue;
                var next=output?prev[b.index]:b.outputObj;
                if(!SeamBelt(next)||next.localOffset_z!=0||next.parameters.Length!=0||anchored.Contains(next.index))continue;
                var far=output?prev[next.index]:next.outputObj;
                if(!SeamBelt(far)||(far.localOffset_z!=0 && b.parameters[0]!=one.Drug) || far.localOffset_x+b.localOffset_x!=2*next.localOffset_x ||
                    far.localOffset_y+b.localOffset_y!=2*next.localOffset_y)continue;
                remove[b.index]=true;next.parameters=b.parameters;
                // A free drug lead can start at the foot of its two-step ramp.
                if(!output && b.parameters[0]==one.Drug && far.localOffset_z==.5f){
                    var after=far.outputObj;
                    if(SeamBelt(after)&&after.localOffset_z==1 && SeamBelt(after.outputObj)&&after.outputObj.localOffset_z==1 &&
                        !anchored.Contains(far.index)&&!anchored.Contains(after.index) &&
                        b.localOffset_x+after.outputObj.localOffset_x==2*far.localOffset_x &&
                        b.localOffset_y+after.outputObj.localOffset_y==2*far.localOffset_y){
                        far.localOffset_z=far.localOffset_z2=0;
                        after.localOffset_z=after.localOffset_z2=.5f;
                        remove[next.index]=true;far.parameters=b.parameters;
                    }
                }
                if(!output)continue;
                next.outputObj=null;next.tempOutputObjIdx=-1;next.outputToSlot=b.outputToSlot;
                var map=one.Discharge.ContainsKey(b.index)?one.Discharge:one.SideOutlets;
                map.Remove(b.index);map.Add(next.index,b.parameters[0]);
            }
            if(remove.Contains(true))RemoveBeltCells(remove);
        }

        struct SeamBox {
            internal int Lo,Hi,Bottom,Top;
        }
        // An edge i -> j bounds the extra translation of j by the
        // unoccupied gap between their projected envelopes. Rigid sockets
        // use zero both ways. Flat unpinned belt nodes may be absorbed
        // into the preceding geometric neighbour, never into another lane.
        void SeamShift(bool horizontal){
            int n=parts.Count;
            var cells=new SeamBox[n];
            var bounds=new int[n];
            var anchors=new bool[n];
            var before=new BlueprintBuilding[n];
            var merge=Enumerable.Repeat(-1,n).ToArray();
            var graph=new List<ShiftLimit>[n];
            Action<int,int,int> edge=(i,j,d)=>graph[i].Add(new ShiftLimit{Target=j,Slack=d});
            Action<int,int> tie=(i,j)=>{edge(i,j,0);edge(j,i,0);};
            Func<BlueprintBuilding,int> axis=b=>(int)Math.Round(horizontal?b.localOffset_x:b.localOffset_y);
            Func<BlueprintBuilding,int> other=b=>(int)Math.Round(horizontal?b.localOffset_y:b.localOffset_x);
            int first=parts.Where(b=>!Stock.IsArm(b.itemId)).Min(axis);
            int limit=parts.Max(axis)-first;
            for(int i=0;i<n;i++)graph[i]=new List<ShiftLimit>();
            foreach(var b in parts){
                int i=b.index;
                bool horiz=horizontal!=TurnedBody(b);
                int x=axis(b),y=other(b),r=BodyPadding(b,horiz),s2=BodyPadding(b,!horiz);
                var box=new SeamBox{Lo=x-r,Hi=x+r,Bottom=y-s2,Top=y+s2};
                bounds[i]=Math.Max(0,x-first);
                if(Stock.IsArm(b.itemId)){
                    int a=b.inputObj.index,c=b.outputObj.index;
                    tie(i,a);tie(i,c);
                    anchors[a]=anchors[c]=true;
                    int u=(int)Math.Round(horizontal?b.localOffset_x2:b.localOffset_y2);
                    int v=(int)Math.Round(horizontal?b.localOffset_y2:b.localOffset_x2);
                    box=new SeamBox{Lo=Math.Min(x,u),Hi=Math.Max(x,u),Bottom=Math.Min(y,v),Top=Math.Max(y,v)};
                }else if(SeamBelt(b)&&SeamBelt(b.outputObj))before[b.outputObj.index]=b;
                if(!Stock.IsArm(b.itemId)&&b.inputObj!=null)tie(i,b.inputObj.index);
                cells[i]=box;
            }
            foreach(var b in parts){
                if(!SeamBelt(b)||!SeamBelt(b.outputObj))continue;
                var c=b.outputObj;
                var lo=axis(b)<axis(c)?b:c;
                var hi=lo==b?c:b;
                var a=before[hi.index];var d=hi.outputObj;
                bool flat=!anchors[hi.index] && hi.parameters.Length==0 && SeamBelt(a)&&SeamBelt(d) &&
                    hi.itemId==a.itemId && hi.itemId==d.itemId &&
                    hi.localOffset_z==a.localOffset_z && hi.localOffset_z==d.localOffset_z &&
                    axis(hi)-axis(lo)==1 && axis(d)+axis(a)==2*axis(hi) &&
                    other(a)==other(hi) && other(d)==other(hi);
                if(flat)merge[hi.index]=lo.index;
                edge(lo.index,hi.index,flat?1:0);
                edge(hi.index,lo.index,0);
            }
            for(int i=0;i<n;i++)for(int j=0;j<i;j++){
                var a=parts[i];var b=parts[j];
                if(cells[i].Bottom>cells[j].Top || cells[j].Bottom>cells[i].Top)continue;
                if(SeamBelt(a)&&SeamBelt(b)&&Math.Abs(a.localOffset_z-b.localOffset_z)>=1)continue;
                if(Stock.IsArm(a.itemId)&&SeamBelt(b) || Stock.IsArm(b.itemId)&&SeamBelt(a))continue;
                int left=cells[i].Lo<cells[j].Lo?i:j,right=left==i?j:i;
                if(merge[right]==left)continue;
                int safety=a.recipeId>0 && b.recipeId>0 &&
                    (Stock.Pools[0].Contains(a.itemId)||Stock.Pools[0].Contains(b.itemId))?1:0;
                int diff=cells[right].Lo-cells[left].Hi-1-safety;
                if(diff<0)tie(i,j);else if(diff<limit)edge(left,right,diff);
            }
            var todo=new Queue<int>(Enumerable.Range(0,n));
            var queued=Enumerable.Repeat(true,n).ToArray();
            while(todo.Count>0){
                int i=todo.Dequeue();queued[i]=false;
                foreach(var e in graph[i]){
                    int j=e.Target;
                    if(bounds[j]<=bounds[i]+e.Slack)continue;
                    bounds[j]=bounds[i]+e.Slack;
                    if(queued[j])continue;
                    queued[j]=true;todo.Enqueue(j);
                }
            }
            var remove=new bool[n];
            foreach(var b in parts){
                int i=b.index,d=bounds[i];
                if(merge[i]>=0 && d>bounds[merge[i]])remove[i]=true;
                if(horizontal){b.localOffset_x-=d;b.localOffset_x2-=d;}
                else{b.localOffset_y-=d;b.localOffset_y2-=d;}
            }
            foreach(var b in parts)if(!remove[b.index]&&SeamBelt(b)){
                while(b.outputObj!=null&&remove[b.outputObj.index])b.outputObj=b.outputObj.outputObj;
            }
            if(remove.Contains(true))RemoveBeltCells(remove);
        }
        internal Draft SeamDraft(ChainSheets target,BlueprintData source,StripInfo original,int mode){
            one=target;
            foreach(var b in source.buildings){
                if(GridPiece(b))continue;
                if(b.index!=parts.Count)throw new InvalidDataException("电网顺序");
                parts.Add(b);
                int k;s.Used.TryGetValue(b.itemId,out k);s.Used[b.itemId]=k+1;
            }
            SeamUnstretch();
            SeamTrim();
            if(mode==2)SeamShift(false);
            if(mode>0)SeamShift(true);
            s.Shelves=1;StretchLines();GridPower(compactEnds:true,turnedBody:TurnedBody);
            var jobs=new List<Request>(original.Orders);
            var page=Finish(jobs,false);
            page.shortDesc=source.shortDesc;page.desc=source.desc;
            var draft=new Draft{Bill=s.Used,Short=s.Miss};
            var strip=new StripInfo{Orders=jobs,Form=7,Feeds=original.Feeds.ToArray()};
            foreach(var pair in original.InputRates)strip.InputRates.Add(pair.Key,pair.Value);
            draft.Strips.Add(strip);draft.Pages.Add(page);draft.Delivery.Add(false);
            return draft;
        }
    }
    public sealed partial class ChainSheets {
        public bool IsSeam {get;private set;}

        // This is a fallback for an existing shelf with direct transfers.
        // Keep the exact original topology, per-item rates and build intent.
        // A compressed shelf is still a shelf, not a matrix result.
        internal ChainSheets SeamBid(AutoPlan m,Stock equipment,Func<bool> stop,ref int forecasts){
            if(IsMatrix || IsSeam || !Single || Modular || SpecialLine || IntegratedMall || HasMixedPorts || Couriers!=0 ||
                Docks!=0 || Splitters!=0 || Pilers!=0 || FeedSplitters!=0 || FeedPilers!=0 || Linked==0 ||
                equipment.KeepLanes || equipment.KeepOrder || equipment.PreferHistory || equipment.RowSpan!=0 ||
                Parts>900 || !AutoPlan.Verified(this))return this;
            var original=Layouts.Pages.Single();
            if(original.buildings.Any(b=>!Stock.IsBelt(b.itemId)&&!Stock.IsArm(b.itemId)&&!Layout.GridPiece(b) &&
                b.itemId!=GameIds.SprayCoater && b.recipeId==0))return this;
            var old=new MatrixCost(this);
            var baseline=new FlowResult[4];
            var seen=new HashSet<string>();
            string encoded=original.ToBase64String();
            int remaining=2;
            // Leave a coater bank completely stationary. Only its external
            // lead and the other free perimeter labels can be shortened.
            foreach(int mode in Coaters>0?new[]{0}:new[]{2,1,0}){
                if(stop())throw new OperationCanceledException();
                try{
                    var bp=new BlueprintData();
                    if(bp.FromBase64String(encoded)!=BlueprintDataIOError.OK)return this;
                    var stock=equipment.Fresh();
                    var q=new ChainSheets(stock.Facilities){Raw=Raw,Joined=Joined,Perimeter=Perimeter,Planar=Planar,
                        Routing=Routing,Linked=Linked,Paired=Paired,Variant=Variant,RawOutlets=RawOutlets,
                        Staggered=Staggered,Reversed=Reversed,Turned=Turned,IsSeam=true,
                        Coaters=Coaters,Drug=Drug,Bottles=Bottles,PlainBottles=PlainBottles};
                    foreach(var p in Discharge)q.Discharge.Add(p.Key,p.Value);
                    foreach(var p in SideOutlets)q.SideOutlets.Add(p.Key,p.Value);
                    foreach(var p in Reuse)q.Reuse.Add(p.Key,p.Value);
                    foreach(var p in Surplus)q.Surplus.Add(p.Key,p.Value);
                    q.Constraints.AddRange(Constraints);
                    var draft=new Layout(stock).SeamDraft(q,bp,Layouts.Strips[0],mode);
                    var page=draft.Pages[0];
                    if(page.dragBoxSize_x>original.dragBoxSize_x || page.dragBoxSize_y>original.dragBoxSize_y ||
                       !FitsPage(page,stock) || !Layout.PasteClearance(page) || !Layout.AccessibleEnds(page))continue;
                    Layout.ValidatePowerClearance(page);
                    q.Append(draft,0);q.ReadUnits(m.Chain);q.Flights.Add("");
                    q.Missing=q.Layouts.Short=stock.Miss;
                    q.Audit(m.Chain,stock);q.Estimate(m.Chain);
                    if(q.Key!=Key || q.TransportBound<.999999 || q.Area>=Area ||
                        !new MatrixCost(q).Beats(old) || UpgradesTransport(this,q,Stock.Arms) ||
                        UpgradesTransport(this,q,Stock.Belts) || !seen.Add(page.ToBase64String().Split('"')[1]))continue;
                    if(remaining--<=0)break;
                    if(q.MatrixTrial(m,equipment,this,0,stop,ref forecasts,baseline))return q;
                }catch(InvalidOperationException ex){if(m.Trace!=null)m.Trace("Seam "+ex.Message);}
                 catch(InvalidDataException ex){if(m.Trace!=null)m.Trace("Seam "+ex.Message);}
            }
            return this;
        }
    }
}
