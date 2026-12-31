using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // A band owns one recipe and a continuous set of columns. Rows may
        // combine bands. Nothing in the ribbon planner reserves routing gaps
        // between columns, including at a change of recipe.
        sealed class MatrixRow {
            internal readonly List<Band> Bands=new List<Band>();
            internal int Width,North,South;
            internal readonly List<Ribbon> Rails=new List<Ribbon>();
            internal void Add(Band b) {
                b.Offset=Width+(b.Pitch-1)/2;
                if(Bands.Count>0){
                    var prior=Bands.Last();
                    int gap=(prior.Pitch+b.Pitch+1)/2;
                    b.Offset=Math.Max(b.Offset,prior.Offset+prior.Width+gap);
                }
                Width=b.Offset-(b.Pitch-1)/2;
                Width+=b.Width+b.Pitch;
                North=PadY(b.N.Kind)-1;
                South=b.N.Kind==3?1:North;
                Bands.Add(b);
            }
        }
        List<MatrixRow> matrixRows;
        Dictionary<Route,Circuit> matrixNet;
        int matrixWidth;
        // Centre spacings on the unrotated equatorial grid. The chemical
        // plant's two faces are asymmetric. Refineries face east.
        static int MatrixPitch(int kind,int count) {
            switch(kind){
                case 0:return 4;
                case 1:return 3;
                case 2:return 5;
                case 3:return 7;
                case 4:return 9;
                // Six tiles fit at the equator, but the projected centre
                // spacing contracts in wide latitude spans. Reserve an
                // extra cell where a row can have adjacent refineries.
                case 5:return count>1?7:6;
                default:throw new InvalidOperationException("该设备没有可用的矩阵端口");
            }
        }
        internal static IEnumerable<int> MatrixWidths(SupplyChain plan,Stock setup) {
            double area=0;
            int widest=0,total=0,longest=0;
            foreach(var n in plan.Steps){
                int count=n.Machines.Count,pitch=MatrixPitch(n.Kind,count);
                if(n.Kind==2 && count>0){
                    int h=ArmTransport.LabHeight(setup,n,plan.Data.Machines[n.Recipe.Type].First(m=>m.Id==n.Machines[0].FixedMachine));
                    count=(count+h-1)/h;
                }
                int w=count*pitch;
                area+=w*(2*PadY(n.Kind)-1+Math.Min(4,n.Recipe.In.Length+1));
                widest=Math.Max(widest,pitch);total+=w;longest=Math.Max(longest,w);
            }
            int cap=setup.SiteWidth>0?Math.Max(widest,setup.SiteWidth-2):Math.Max(widest,total);
            double target=Math.Max(Math.Sqrt(area*1.55),area/(area>3000?68:39));
            // When the DAG has many short stages the bus, not the longest
            // producer, dominates total width. Include a narrow fold that
            // allows edge power poles to cover a solid smelter row.
            int reach=2*(int)Math.Floor(7.35);
            foreach(int w in new[]{(int)Math.Ceiling(target),(int)Math.Ceiling(target*1.45),
                longest>2*target?Math.Max(widest,(int)(target/widest)*widest):longest,(int)Math.Ceiling(target*.73),Math.Max(reach,(int)Math.Ceiling(area/72))}
                .Select(v=>Math.Max(widest,Math.Min(cap,v))).Distinct())yield return w;
        }

        // Short bands have few independent arm columns. Size narrow folds
        // from two typical machines, two widest machines and the first
        // equatorial width instead of the production chain's total area.
        internal static int[] FoldWidths(SupplyChain plan,int[] widths){
            var pitch=plan.Steps.Select(n=>MatrixPitch(n.Kind,n.Machines.Count)).OrderBy(x=>x).ToArray();
            int common=pitch[pitch.Length/2],largest=pitch.Last();
            return new[]{Math.Max(largest,2*common),2*largest,widths.Min()}.Distinct().ToArray();
        }

        // Walk the DAG backwards. Partition by downstream belt load first,
        // then balance each partition over the available column count. Keep
        // each lab stack homogeneous and size it for its physical sorters.
        void MatrixDemand(SupplyChain plan,int width,int variant) {
            SelectLineBelt();
            foreach(var n in plan.Steps){
                if(n.Borrow>1e-7 || n.Machines.Count==0)throw new InvalidOperationException("矩阵需要确定的上游供料");
                var loads=LinesFor(n.Id);
                bool lateral=n.Recipe.In.Length==6;
                if(lateral && !n.IsFinal)throw new InvalidOperationException("六输入需独立侧向出口");
                double ratio=Math.Max(1,n.Recipe.Qty.Max()/(n.Gain*n.Recipe.Amount(n.Id)));
                double maxRate=bandwidth/ratio;
                Func<Request,int> layers=q=>n.Kind!=2?1:ArmTransport.LabHeight(s,n,
                    plan.Data.Machines[n.Recipe.Type].First(m=>m.Id==q.FixedMachine));
                int pitch=variant>=12 && n.Kind==5?6:MatrixPitch(n.Kind,n.Machines.Count);
                int columns=lateral?1:Math.Max(1,width/pitch);
                int groups=(n.Machines.Count+columns-1)/columns;
                if(n.Kind!=2)columns=(n.Machines.Count+groups-1)/groups;
                int cursor=0;
                for(double left=n.Final;left>1e-7 && n.IsFinal;){
                    double amount=Math.Min(left,bandwidth);
                    if(lateral){
                        var job=n.Machines[0];
                        amount=Math.Min(amount,Math.Min(maxRate,layers(job)*UnitCapacity(plan,n,job)));
                    }
                    if(amount<1e-7 || loads.Count>160)throw new InvalidOperationException("成品超出矩阵带宽");
                    loads.Add(new Circuit{Id=n.Id,Finish=true,Rate=amount});
                    left-=amount;
                }
                foreach(var path in loads){
                    paths.Add(path);
                    for(double left=path.Rate;left>1e-7;){
                        var first=n.Machines[Math.Min(cursor,n.Machines.Count-1)];
                        int depth=layers(first);
                        var jobs=new List<Request>();
                        double capacity=0;
                        while(capacity+1e-7<left && jobs.Count<columns*depth){
                            var job=n.Machines[Math.Min(cursor,n.Machines.Count-1)];
                            if(n.Kind==2 && job.FixedMachine!=first.FixedMachine)break;
                            double next=capacity+UnitCapacity(plan,n,job);
                            if(jobs.Count>0 && left>maxRate+1e-7 && next>maxRate+1e-7)break;
                            capacity=next;cursor++;jobs.Add(job);
                        }
                        double rate=Math.Min(left,Math.Min(maxRate,capacity));
                        if(rate<1e-7 || rows.Count>=160)throw new InvalidOperationException("矩阵行数超限");
                        AddBand(n,jobs,path,rate,depth,capacity);
                        var b=rows.Last();
                        b.Pitch=pitch;b.Width=(jobs.Count-1)/depth*pitch;
                        path.Peak+=capacity;left-=rate;
                    }
                }
            }
            foreach(var n in plan.Active.Where(t=>t.Recipe==null)){
                var inputs=LinesFor(n.Id,bandwidth);
                if(n.Reused>1e-7)ReuseSide(n,inputs);
                foreach(var c in inputs){c.External=true;paths.Add(c);}
            }
            foreach(var c in paths){
                if(c.Trunk && c.Sinks.Count==0)throw new InvalidOperationException("回用补料缺少接收端");
                if(c.Byproduct && c.Finish){
                    Plan.Add(one.Surplus,c.Id,c.Rate);
                    // The remainder passes through the consumer's gate too.
                    if(c.Sinks.Any(t=>t.Spray))doseCount+=c.Rate;
                }
                foreach(var r in c.Sources.Concat(c.Sinks))matrixNet.Add(r,c);
            }
        }
        static int Affinity(Band a,Band b){
            int value=a.N==b.N?5:0;
            foreach(var p in a.Positions)
                foreach(var q in b.Positions)
                    if(p.Id==q.Id)value+=p.Out!=q.Out?9:3;
            return value;
        }
        void MatrixPack(int width,int variant) {
            var pending=rows.OrderByDescending(b=>b.Width+b.Pitch).ThenByDescending(b=>b.N.Level).ToList();
            while(pending.Count>0){
                var a=pending[0];pending.RemoveAt(0);
                var row=new MatrixRow();row.Add(a);
                if((variant%3!=0 || variant>=8) && a.Positions.Count<6){
                    while(row.Width<width){
                        var partner=pending.Where(b=>PadY(b.N.Kind)==PadY(a.N.Kind) && (b.N.Kind==3)==(a.N.Kind==3) && b.Width+b.Pitch+row.Width<=width &&
                            row.Bands.All(t=>t.N!=b.N) && row.Bands.SelectMany(t=>t.Positions).Concat(b.Positions)
                            .GroupBy(t=>matrixNet[t]).Sum(g=>g.Any(t=>t.Out) && g.Any(t=>t.Spray)?2:1)<=(variant>=FlowFold?(variant==FlowRecycle?4:variant==FlowOuter?6:5):variant>=16?6:variant>=8?4+(variant%2):variant==4?4:variant==5?5:6) && b.Positions.Count<6)
                            .OrderByDescending(b=>row.Bands.Sum(t=>Affinity(t,b))*3+b.Width).FirstOrDefault();
                        if(partner==null)break;
                        row.Add(partner);pending.Remove(partner);
                    }
                }
                matrixWidth=Math.Max(matrixWidth,row.Width);
                matrixRows.Add(row);
            }
            var pool=matrixRows.OrderByDescending(r=>r.Bands.Max(b=>b.N.Level)).ThenByDescending(r=>r.Width).ToList();
            matrixRows.Clear();
            if((variant&1)!=0)pool.Reverse();
            while(pool.Count>0){
                var prior=matrixRows.LastOrDefault();
                var row=prior==null || variant==0?pool[0]:pool.OrderByDescending(r=>
                    prior.Bands.Sum(a=>r.Bands.Sum(b=>Affinity(a,b)))).First();
                if(variant>=4 && prior!=null && prior.Bands.Sum(a=>a.Positions.Count)>=5){
                    var lighter=pool.Where(r=>r.Bands.Sum(b=>b.Positions.Count)<=3).ToArray();
                    if(lighter.Length>0)row=lighter.OrderByDescending(r=>
                        prior.Bands.Sum(a=>r.Bands.Sum(b=>Affinity(a,b)))).First();
                }
                matrixRows.Add(row);pool.Remove(row);
                int slack=matrixWidth-row.Width;
                int delta=variant==FlowFanout || variant==FlowFold?0:
                    (variant%4==2?slack/2:variant%4==3?slack:0);
                foreach(var b in row.Bands)b.Offset+=delta;
            }
        }
        // Cost of crossing the cut after a row. This estimates both total
        // wire and peak track pressure without instantiating belt cells.
        // Put long bands on the two exterior faces. The shortest band
        // becomes a waist where both power masts and bus leads can fit.
        void CoverFaces(){
            var order=matrixRows.OrderByDescending(k=>k.Width).ToArray();
            matrixRows.Clear();
            for(int k=0;k<order.Length;k+=2)matrixRows.Add(order[k]);
            for(int k=order.Length/2*2-1;k>=1;k-=2)matrixRows.Add(order[k]);
        }
        void BalanceCuts(){
            int n=matrixRows.Count;
            if(n<3)return;
            var consumers=new Dictionary<Circuit,int>();
            foreach(var row in matrixRows)foreach(var b in row.Bands)foreach(var tap in b.Positions){
                var c=matrixNet[tap];
                int count;consumers.TryGetValue(c,out count);consumers[c]=count+1;
            }
            var boundary=new Dictionary<Circuit,int>();
            int active=0;
            Action<MatrixRow,int> change=(row,direction)=>{
                foreach(var b in row.Bands)foreach(var tap in b.Positions){
                    var c=matrixNet[tap];int count;boundary.TryGetValue(c,out count);
                    if(count>0 && count<consumers[c])active--;
                    count+=direction;boundary[c]=count;
                    if(count>0 && count<consumers[c])active++;
                }
            };
            for(int pass=0;pass<n;pass++){
                bool moved=false;boundary.Clear();active=0;
                for(int i=0;i<n-1;i++){
                    var a=matrixRows[i];var b=matrixRows[i+1];
                    change(a,1);int old=active;change(a,-1);
                    change(b,1);
                    if(active<old){
                        matrixRows[i]=b;matrixRows[i+1]=a;moved=true;
                    }else{change(b,-1);change(a,1);}
                }
                if(!moved)break;
            }
        }
        internal string MatrixShape(int variant){
            return variant+"|"+string.Join("/",matrixRows.Select(r=>string.Join(",",
                r.Bands.Select(b=>b.N.Id+"@"+b.Offset+"+"+b.Jobs.Count).ToArray())).ToArray());
        }
        void MatrixMachines(){
            foreach(var b in rows){
                for(int i=0;i<b.Jobs.Count;i++){
                    var machine=Machine(b.Jobs[i],b.Offset+i/b.Layers*b.Pitch,b.Y);
                    if(i%b.Layers!=0){OnTop(machine,parts[parts.Count-2],3);continue;}
                    if(b.N.Kind==5)machine.yaw=machine.yaw2=90;
                    b.Units.Add(machine);
                }
            }
        }
    }
}
