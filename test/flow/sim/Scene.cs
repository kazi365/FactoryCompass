// One order on an empty planet. Writes map.json once, live.jsonl while it runs and result.json at the end, for the page.
using System;using System.Collections.Generic;using System.Diagnostics;using System.Globalization;using System.IO;using System.Linq;using System.Text.Json;using UnityEngine;
public static partial class Scene {
    static double Env(string n,double d)=>double.TryParse(Environment.GetEnvironmentVariable(n),NumberStyles.Float,CultureInfo.InvariantCulture,out var v)?v:d;
    static string Name(int item)=>LDB.items.Select(item)?.name??item.ToString();
    // what is drawn as one box: a machine, or labs on top of each other
    class Box { public double X,Y,W,H;public int Recipe,Kind;public List<int> Ids=new();public int On,Lack,Full; }
    static (double x,double y) Cell(Vector3 p){double lat=Math.Asin(Mathf.Clamp(p.normalized.y,-1f,1f)),lng=Math.Atan2(p.x,-p.z)-Seam;if(lng<0)lng+=2*Math.PI;const double cell=2*Math.PI/1000;return(lng*Wide/cell,lat/cell);}
    // one width for the whole drawing, so that columns stay straight
    static double Wide=1,Seam=-Math.PI;
    static Box BoxOf(World w,int entity){
        ref var e=ref w.F.entityPool[entity];var c=Cell(e.pos);var s=LDB.items.Select(e.protoId).prefabDesc.blueprintBoxSize;if(s.x<1)s=new Vector2(3,3);
        // the longer side lies along the rows or across them, depending on the way the building faces
        var up=((Vector3)e.pos).normalized;var north=(Vector3.up-up*up.y).normalized;bool turned=Math.Abs(Vector3.Dot(((Quaternion)e.rot)*Vector3.forward,north))<.7f;
        return new Box{X=Math.Round(c.x,2),Y=Math.Round(c.y,2),W=turned?s.y:s.x,H=turned?s.x:s.y};
    }
    static readonly JsonSerializerOptions Plain=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    static void Save(string file,object o)=>File.WriteAllText(file,JsonSerializer.Serialize(o,Plain));

    // only compiles and loads the tables
    public static void Ready(string a,string b,string c){Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Console.WriteLine("items "+LDB.items.dataArray.Length+" recipes "+LDB.recipes.dataArray.Length);foreach(var o in Load.Odd.Take(9))Console.WriteLine("odd "+o);}

    // sheets (a folder), the longest time in minutes, output folder. Goods that nothing here makes are topped up, goods nothing here uses are taken away.
    public static void Plan(string sheets,string minutes,string to){
        Directory.CreateDirectory(to);Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));var w=new World((int)Env("SIM_CARRY",200),(float)Env("SIM_SPEED",78.4)/8f,(int)Env("SIM_STACK",4));var t=Stopwatch.StartNew();
        var files=Directory.GetFiles(sheets,"*.txt").OrderBy(f=>f,StringComparer.Ordinal).ToArray();if(files.Length==0)throw new Exception("no sheets in "+Path.GetFileName(sheets));
        var first=Path.GetFileNameWithoutExtension(files[0]).Split('-');int product=int.Parse(first[0]);double goal=double.Parse(first[1],CultureInfo.InvariantCulture);
        int row;bool limitRows=int.TryParse(Environment.GetEnvironmentVariable("SIM_ROW"),out row);
        int top=(int)Env("SIM_ROWTOP",row),parts=0;
        var sheetsToPlace=files.Select(f=>{
            string text=File.ReadAllText(f).Trim();var bp=BlueprintData.CreateNew(text);
            if(bp==null||!bp.isValid)throw new InvalidDataException("bad sheet "+f);
            string[] limits=File.ReadAllLines(Path.ChangeExtension(f,".rows"));
            if(limits.Length==0||limits[0]!=text.Substring(text.LastIndexOf('"')+1))throw new InvalidDataException("wrong latitude data for "+f);
            var rows=limits.Skip(1).Select(v=>v.Split(':')).GroupBy(v=>int.Parse(v[0],CultureInfo.InvariantCulture),
                v=>{if(v.Length!=2||v[1]!="0"&&v[1]!="180")throw new InvalidDataException("bad orientation for "+f);return v[1]=="180";}).ToArray();
            return new{bp,rows};
        }).ToArray();
        // Check all sheets before committing any of them. An early placement
        // may leave no room for a later sheet on a neighbouring ring.
        var used=new List<(int r,int c,int w,int h,bool flip)>();
        string why="no room";int deepest=0,tries=0;
        bool Fit(int i){
            if(i==files.Length)return true;
            if(i>deepest){deepest=i;why="no room";}
            var s=sheetsToPlace[i];int wide=s.bp.dragBoxSize_x,high=s.bp.dragBoxSize_y;
            // SIM_ROW can narrow the planner's list, never bypass it.
            foreach(var site in s.rows){
                int r=site.Key;
                int requested=row>0&&r<0?-(r+high-1):r;
                if(limitRows&&(requested<row||requested>top))continue;
                int ring=(int)Math.Round(2*Math.PI/BlueprintUtils.GetLongitudeRadPerGrid((r+(high-1)/2f)*BlueprintUtils.GetLatitudeRadPerGrid(200),200));
                var side=used.Where(u=>u.r<r+high+2&&r<u.r+u.h+2).ToList();
                int c=side.Count==0?10:side.Max(u=>u.c+u.w)+3;
                if(c+wide-(side.Count==0?c:side.Min(u=>u.c))>ring-3)continue;
                foreach(bool flip in site){
                    if(++tries>4096){why="placement search limit";return false;}
                    string error=w.Preview(s.bp,r,c,flip);
                    if(error!=null){if(i==deepest)why=error;continue;}
                    used.Add((r,c,wide,high,flip));
                    if(Fit(i+1))return true;
                    used.RemoveAt(i);
                    if(tries>4096)return false;
                    break; // the other orientation occupies the same rectangle
                }
            }
            return false;
        }
        if(!Fit(0)){
            why=Path.GetFileName(files[deepest])+": "+why;
            Save(Path.Combine(to,"result.json"),new{ok=false,product,goal,why});Console.WriteLine("does not fit: "+why);return;
        }
        for(int i=0;i<used.Count;i++){
            var u=used[i];
            Console.WriteLine($"placing {Path.GetFileName(files[i])} row {u.r} column {u.c} yaw {(u.flip?180:0)}");
            w.Place(sheetsToPlace[i].bp,u.r,u.c,u.flip);parts+=w.Count;
        }
        // cut the round planet open in the middle of its widest empty strip, so no sheet is torn apart on the drawing
        var lngs=Enumerable.Range(1,w.F.entityCursor-1).Where(i=>w.F.entityPool[i].id==i).Select(i=>Math.Atan2(w.F.entityPool[i].pos.x,-w.F.entityPool[i].pos.z)).OrderBy(x=>x).ToArray();double strip=0;
        for(int i=0;i<lngs.Length;i++){double next=i+1<lngs.Length?lngs[i+1]:lngs[0]+2*Math.PI;if(next-lngs[i]>strip){strip=next-lngs[i];Seam=lngs[i]+strip/2;}}if(Seam>Math.PI)Seam-=2*Math.PI;
        Wide=Math.Cos(Enumerable.Range(1,w.F.entityCursor-1).Where(i=>w.F.entityPool[i].id==i).Average(i=>Math.Abs(Math.Asin(Mathf.Clamp(((Vector3)w.F.entityPool[i].pos).normalized.y,-1f,1f)))));
        w.Power();var tr=w.F.transport;double charge=Env("SIM_CHARGE",0),more=Env("SIM_MAX",1);int send=(int)Env("SIM_SEND",0);var towers=new List<StationComponent>();
        for(int i=1;i<tr.stationCursor;i++){
            var s=tr.stationPool[i];if(s==null||s.id!=i)continue;s.idleDroneCount=s.workDroneDatas.Length;if(send>0)s.deliveryDrones=send;
            if(charge>0)w.F.powerSystem.consumerPool[s.pcId].workEnergyPerTick=s.energyPerTick=(long)(charge*1e6/60);
            if(more!=1)for(int k=0;k<s.storage.Length;k++)if(s.storage[k].localLogic==ELogisticStorage.Demand)s.storage[k].max=(int)(s.storage[k].max*more);
            towers.Add(s);
        }
        tr.RefreshStationTraffic(0);var fs=w.F.factorySystem;

        var makes=new HashSet<int>();var uses=new HashSet<int>();var boxes=new List<Box>();var at=new Dictionary<int,Box>();
        for(int i=1;i<fs.assemblerCursor;i++){ref var m=ref fs.assemblerPool[i];if(m.id!=i)continue;var b=BoxOf(w,m.entityId);b.Recipe=m.recipeId;b.Ids.Add(i);boxes.Add(b);}
        var below=new Dictionary<int,int>();for(int i=1;i<fs.labCursor;i++)if(fs.labPool[i].id==i&&fs.labPool[i].nextLabId>0)below[fs.labPool[i].nextLabId]=i;
        for(int i=1;i<fs.labCursor;i++){if(fs.labPool[i].id!=i)continue;int g=i;while(below.TryGetValue(g,out int d))g=d;if(!at.TryGetValue(g,out var b)){b=at[g]=BoxOf(w,fs.labPool[g].entityId);b.Kind=1;b.Recipe=fs.labPool[g].recipeId;boxes.Add(b);}b.Ids.Add(i);}
        foreach(var b in boxes){var r=LDB.recipes.Select(b.Recipe);if(r==null)continue;foreach(int x in r.Results)makes.Add(x);foreach(int x in r.Items)uses.Add(x);}
        var kinds=boxes.Select(b=>b.Recipe).Where(r=>r>0).Distinct().OrderBy(r=>r).ToList();var kind=kinds.Select((r,i)=>(r,i)).ToDictionary(p=>p.r,p=>p.i);kind[0]=-1;
        var belts=new List<double>();for(int i=1;i<w.F.entityCursor;i++){ref var e=ref w.F.entityPool[i];if(e.id!=i||e.beltId<=0)continue;var c=Cell(e.pos);belts.Add(Math.Round(c.x,1));belts.Add(Math.Round(c.y,1));}
        double left=belts.Where((_,i)=>i%2==0).Concat(boxes.Select(b=>b.X)).Min(),low=belts.Where((_,i)=>i%2==1).Concat(boxes.Select(b=>b.Y)).Min();
        double lowPower=0,power=0;var goods=towers.SelectMany(s=>s.storage).Where(q=>q.itemId>0).Select(q=>q.itemId).Distinct().OrderBy(q=>q).ToList();
        Save(Path.Combine(to,"map.json"),new{product,name=Name(product),goal,parts,sheets=files.Length,towerCount=towers.Count,machines=boxes.Sum(b=>b.Ids.Count),left,low,
            recipes=kinds.Select(r=>new{id=r,name=LDB.recipes.Select(r).name,n=boxes.Where(b=>b.Recipe==r).Sum(b=>b.Ids.Count)}),
            boxes=boxes.Select(b=>new object[]{Math.Round(b.X-left,1),Math.Round(b.Y-low,1),b.W,b.H,kind.TryGetValue(b.Recipe,out int k)?k:-1,b.Ids.Count}),
            towers=towers.Select(s=>{var b=BoxOf(w,s.entityId);return new[]{Math.Round(b.X-left,1),Math.Round(b.Y-low,1)};}),belts=belts.Select((v,i)=>Math.Round(v-(i%2==0?left:low),1)),
            goods=goods.Select(g=>new{id=g,name=Name(g)})});
        Console.WriteLine("built "+parts+" parts on "+files.Length+" sheets in "+t.ElapsedMilliseconds+" ms, towers "+towers.Count+", machines "+boxes.Sum(b=>b.Ids.Count));

        var fed=new SortedDictionary<int,long>();var taken=new SortedDictionary<int,long>();void Add(SortedDictionary<int,long> d,int k,long v){d.TryGetValue(k,out var a);d[k]=a+v;}
        long end=(long)(double.Parse(minutes,CultureInfo.InvariantCulture)*3600);bool whole=Env("SIM_WHOLE",0)>0;const int say=1800;double begun=-1;double pause=0,still=0;var made=new List<long>{0};var rate=new List<double>();string stop="limit";
        var trips=Env("SIM_TRIPS",0)>0?new Dictionary<(int from,int to,int item),(int n,long load,int empty,float metres)>():null;
        var ledger=trips!=null?new List<string>():null;
        t.Restart();using var o=new StreamWriter(Path.Combine(to,"live.jsonl"));var miss=new SortedDictionary<int,int>();var shares=new List<long[][]>();var fedAt=new List<Dictionary<int,long>>();var takenAt=new List<Dictionary<int,long>>();int seen=0;var draw=new double[towers.Count];var dry=new long[towers.Count];var drawAt=new List<double[]>();
        while(w.T<end){
            if(w.T%4==0)foreach(var s in towers)for(int k=0;k<s.storage.Length;k++){ref var q=ref s.storage[k];if(q.itemId==0)continue;
                if(q.itemId==1120){if(q.localLogic==ELogisticStorage.Demand&&q.count<12){q.count+=24;Add(fed,1120,24);}else if(q.localLogic!=ELogisticStorage.Demand&&q.count>=q.max*9/10){Add(taken,1120,q.count-q.max/2);q.count=q.max/2;}}
                else if(!makes.Contains(q.itemId)){if(q.count<q.max/2){Add(fed,q.itemId,q.max-q.count);q.count=q.max;}}
                else if(!uses.Contains(q.itemId)&&q.count>q.max/2){Add(taken,q.itemId,q.count);q.count=0;q.inc=0;}}
            foreach(var m in w.In){byte pile=(byte)(m.rate>1800?4:1);if(w.F.cargoTraffic.TryInsertItemAtHead(m.belt,m.item,pile,0))Add(fed,m.item,pile);}
            foreach(var m in w.Out){int got=w.F.cargoTraffic.TryPickItemAtRear(m.belt,0,null,out byte pile,out byte _);if(got>0)Add(taken,got,pile);}
            w.Step();if(begun<0&&w.Made[product]>0)begun=w.T/60.0;
            if(trips!=null)foreach(var s in towers)for(int i=0;i<s.workDroneCount;i++){ref var d=ref s.workDroneDatas[i];if(d.gene!=s._tmp_iter_local||d.direction<=0||d.t>-1.4f)continue;var key=(s.id,d.endId,d.itemId);trips.TryGetValue(key,out var v);trips[key]=(v.n+1,v.load+d.itemCount,v.empty+(d.itemCount==0?1:0),d.maxt);}
            if(w.T%60==0){
                foreach(var b in boxes)foreach(int i in b.Ids){
                    bool on,full;int recipe;int[] have,need;
                    if(b.Kind==0){ref var m=ref fs.assemblerPool[i];on=m.replicating;recipe=m.recipeId;have=m.served;need=m.recipeExecuteData?.requireCounts;full=m.produced!=null&&m.produced.Length>0&&m.produced[0]>m.recipeExecuteData.productCounts[0]*2;}
                    else{ref var m=ref fs.labPool[i];on=m.replicating;recipe=m.recipeId;have=m.served;need=m.recipeExecuteData?.requireCounts;full=m.produced!=null&&m.produced.Length>0&&m.produced[0]>m.recipeExecuteData.productCounts[0]*2;}
                    if(on){b.On++;continue;}if(full){b.Full++;continue;}b.Lack++;
                    if(need!=null&&have!=null)for(int k=0;k<need.Length&&k<have.Length;k++)if(have[k]<need[k]){int item=LDB.recipes.Select(recipe).Items[k];miss.TryGetValue(item,out int a);miss[item]=a+1;}
                }
                for(int i=0;i<towers.Count;i++){var s=towers[i];if(s.energy<800000){lowPower++;dry[i]++;}draw[i]+=s.energyPerTick*60/1e6;}
                seen++;
            }
            if(w.T%say!=0)continue;
            made.Add(w.Made[product]);still=made[^2]>0&&made[^1]==made[^2]?still+.5:0;pause=Math.Max(pause,still);double now=made.Count>2?made[^1]-made[^3]:(made[^1]-made[0])*(3600.0/w.T);bool minute=w.T%3600==0;if(minute)rate.Add(made[^1]-made[^3]);
            // one letter per box: a-j how much of the time it ran when it waited for goods, A-J when its output was full
            var state=string.Create(boxes.Count,boxes,(span,all)=>{for(int i=0;i<all.Count;i++){var b=all[i];int n=Math.Max(1,b.On+b.Lack+b.Full);span[i]=(char)((b.Full>b.Lack?'A':'a')+Math.Min(9,b.On*10/n));}});
            var share=kinds.Select(k=>{long a=0,l=0,f=0;foreach(var b in boxes)if(b.Recipe==k){a+=b.On;l+=b.Lack;f+=b.Full;}long n=Math.Max(1,a+l+f);return new[]{100*a/n,100*l/n,100*f/n};}).ToArray();shares.Add(share);fedAt.Add(new(fed));takenAt.Add(new(taken));
            foreach(var b in boxes)b.On=b.Lack=b.Full=0;drawAt.Add(draw.Select(x=>x/Math.Max(1,seen)).ToArray());Array.Clear(draw);
            power=0;var ps=w.F.powerSystem;for(int i=1;i<ps.netCursor;i++)if(ps.netPool[i]!=null&&ps.netPool[i].id==i)power+=ps.netPool[i].energyRequired*60/1e6;
            var stock=goods.Select(g=>{int a=0,am=0,d=0,dm=0,none=0,n=0;foreach(var s in towers)foreach(var q in s.storage){if(q.itemId!=g)continue;if(q.localLogic==ELogisticStorage.Supply){a+=q.count;am+=q.max;}else if(q.localLogic==ELogisticStorage.Demand){d+=q.count;dm+=q.max;n++;if(q.count<1)none++;}}return new[]{a,am,d,dm,none,n};}).ToArray();
            o.WriteLine(JsonSerializer.Serialize(new{t=w.T/60,rate=now,made=made[^1],fly=towers.Sum(s=>s.workDroneCount),mw=Math.Round(power,1),ms=Math.Round(t.ElapsedMilliseconds/(double)w.T,3),state,share,stock,miss=miss.OrderByDescending(p=>p.Value).Take(6).Select(p=>new object[]{Name(p.Key),Math.Round(p.Value/(double)Math.Max(1,seen),1)})},Plain));o.Flush();miss.Clear();seen=0;
            if(ledger!=null&&w.T%36000==0)foreach(int g in Enumerable.Range(1,11999))if(w.Made[g]+w.Used[g]>0)ledger.Add($"{w.T/3600}\t{g}\t{Name(g)}\t{w.Made[g]}\t{w.Used[g]}");
            if(whole||!minute)continue;
            // enough when five minutes in a row reach the goal, or when the rate has stood still below it for a long time
            int n5=rate.Count;if(goal>0&&n5>=6&&rate.Skip(n5-5).Average()>=goal*.985&&rate.Skip(n5-5).Min()>=goal*.9){stop="settled";break;}
            if(n5>=26){double a=rate.Skip(n5-10).Average(),b=rate.Skip(n5-20).Take(10).Average();if(a>0&&a<b*1.004&&a>b*.98){stop="flat";break;}}
        }
        int last=stop=="settled"?5:Math.Max(1,Math.Min(rate.Count,stop=="flat"?20:rate.Count/3));double steady=rate.Count==0?0:rate.Skip(rate.Count-last).Average();
        // what went in and out per minute, and which recipes stood still, over the same last minutes
        int back=Math.Min(shares.Count-1,last*2);object[] Flow(List<Dictionary<int,long>> at)=>at.Count<2?new object[0]:at[^1].Select(p=>new object[]{Name(p.Key),Math.Round((p.Value-at[^(back+1)].GetValueOrDefault(p.Key))/(back/2.0),1)}).ToArray();
        long Mean(int k,int i)=>shares.Count==0?0:(long)shares.Skip(shares.Count-Math.Max(1,back)).Average(x=>x[k][i]);
        // A line that reaches its goal in the end may still have kept the player waiting: ten minutes for the first product, five for a pause.
        string slow=goal<=0?null:begun<0?"没有出成品":begun>600?$"首个成品等了 {begun/60:0} 分钟":pause>5?$"中途停产 {pause:0} 分钟":null;
        Save(Path.Combine(to,"result.json"),new{ok=goal<=0||steady>=goal*.97&&slow==null,slow,pause,product,name=Name(product),goal,steady=Math.Round(steady,1),over=last,stop,minutes=w.T/3600.0,first=Math.Round(begun),reach=rate.FindIndex(r=>r>=goal*.95)+1,
            parts,sheets=files.Length,towers=towers.Count,machines=boxes.Sum(b=>b.Ids.Count),mw=Math.Round(power,1),lowPower=Math.Round(lowPower/Math.Max(1,towers.Count*(w.T/60.0))*100,2),ms=Math.Round(t.ElapsedMilliseconds/(double)w.T,3),seconds=Math.Round(t.ElapsedMilliseconds/1000.0,1),
            rate,fed=Flow(fedAt),taken=Flow(takenAt),
            // per tower: what it may charge, what it drew over the last minutes (both MW), and how many seconds it had no power to send a drone
            charge=towers.Select((s,i)=>new object[]{Math.Round(w.F.powerSystem.consumerPool[s.pcId].workEnergyPerTick*60/1e6,1),drawAt.Count==0?0:Math.Round(drawAt.Skip(drawAt.Count-Math.Max(1,back)).Average(x=>x[i]),2),dry[i]}),
            worst=kinds.Select((r,k)=>(r,on:Mean(k,0),lack:Mean(k,1),full:Mean(k,2))).OrderByDescending(p=>p.lack).Take(5).Select(p=>new object[]{LDB.recipes.Select(p.r).name,p.on,p.lack,p.full})});
        if(trips!=null)File.WriteAllLines(Path.Combine(to,"trips.tsv"),trips.OrderByDescending(p=>p.Value.n).Select(p=>$"{p.Key.from}\t{p.Key.to}\t{p.Key.item}\t{Name(p.Key.item)}\t{p.Value.n/(w.T/3600.0):0.0}\t{p.Value.load/(double)p.Value.n:0.0}\t{p.Value.empty/(w.T/3600.0):0.0}\t{p.Value.metres:0}"));
        if(ledger!=null)File.WriteAllLines(Path.Combine(to,"ledger.tsv"),ledger);
        Console.WriteLine("RESULT "+product+" goal "+goal+" steady "+steady.ToString("0.0",CultureInfo.InvariantCulture)+" after "+w.T/3600+" min ("+stop+"), "+(t.ElapsedMilliseconds/1000.0).ToString("0.0",CultureInfo.InvariantCulture)+" s");
    }
}
