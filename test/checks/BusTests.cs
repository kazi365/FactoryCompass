using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;
public static class BusTests {
    static int checks,pages;
    static void Assert(bool condition,string note) { if(!condition) throw new Exception("FAIL "+note);checks++; }
    static Stock Sample() {
        var stock=new Stock{Compact=true,CanDeliver=true,Unlocked=id=>true,Bag=id=>5000,Name=id=>id.ToString(),
            Model=id=>id==2303?65:id==2302?62:id==2001?35:id==2011?41:id==2101?51:id==2201?44:id==2107?371:65,Version="0.10.35.29659"};
        int[][] src={new[]{1,1101,1001},new[]{2,1102,1001},new[]{3,1104,1002},new[]{4,1108,1005},
            new[]{5,1201,1101},new[]{6,1202,1102,1104},new[]{50,1301,1101,1104}};
        foreach(var t in src)stock.Prep.Add(t[0],new Request(t[1],t[0],t[0]<5?1:0,t.Skip(2).ToArray(),t.Skip(2).Select(x=>1).ToArray()));
        return stock;
    }
    static Request Product(int product,int recipe,params int[] inputs){
        // Stock game recipe counts used for lane placement.
        int[] qty;
        switch(recipe){
            case 7:qty=new[]{6,1,3};break;
            case 8:qty=new[]{2,1};break;
            case 45:qty=new[]{4,8,4};break;
            case 48:qty=new[]{4,2,2,2};break;
            case 56:qty=new[]{4,2,4,2};break;
            case 64:qty=new[]{10,4,4,4};break;
            case 84:qty=new[]{2,1};break;
            case 85:qty=new[]{1,1};break;
            case 86:qty=new[]{4,4};break;
            default:qty=inputs.Select(x=>1).ToArray();break;
        }
        return new Request(product,recipe,0,inputs,qty);
    }
    static List<Request> Seven() {
        return new List<Request>{Product(2001,84,1101,1201),Product(2011,85,1101,1301),Product(2101,86,1101,1108),
            Product(2201,8,1101,1202),Product(2203,7,1101,1201,1202),Product(2303,45,1101,1201,1301),Product(2302,56,1101,1108,1301,1202)};
    }
    static void Verify(Draft d,List<Request> jobs,Stock s) {
        var actual=new List<int>();int bill=0;
        for(int p=0;p<d.Pages.Count;p++){
            var bp=d.Pages[p];var info=d.Strips[p];
            pages++;bill+=bp.buildings.Length;
            Assert(s.Limit<=0||bp.buildings.Length<=s.Limit,"limit");
            var copy=new BlueprintData();
            Assert(copy.FromBase64String(bp.ToBase64String())==BlueprintDataIOError.OK && copy.isValid,"serialize");
            var parts=copy.buildings;
            var machines=parts.Where(b=>b.recipeId>0).ToList();
            var arms=parts.Where(b=>Stock.Arms.Contains(b.itemId)).ToList();
            var belts=parts.Where(b=>Stock.Belts.Contains(b.itemId)).ToList();
            var outs=arms.Where(b=>b.inputObj.recipeId>0&&b.outputObj.itemId==2101).ToArray();
            Assert(outs.Length==info.Orders.Count && outs.Select(t=>t.inputObj.localOffset_y).Distinct().Count()==(info.Form==2||info.Form==5?2:1) && outs.Select(t=>t.outputObj.localOffset_y).Distinct().Count()==(info.Form==2||info.Form==5?2:1),"not aligned");
            if(info.Form==5){
                Assert(outs.Length==2&&outs.All(t=>t.outputObj.localOffset_x>t.inputObj.localOffset_x),"side pickup");
                Assert(info.Feeds.SequenceEqual(new[]{1001,1002})&&bp.dragBoxSize_x*bp.dragBoxSize_y<=144,"starter bounds");
            }
            actual.AddRange(outs.Select(t=>t.filterId));
            var need=jobs.Concat(s.Prep.Values).GroupBy(q=>q.Recipe).ToDictionary(g=>g.Key,g=>g.First());
            var channels=new Dictionary<int,int>();
            foreach(var belt in belts.Where(b=>b.parameters.Length>0 && !info.Delivery))
                Trace(belt,belt.parameters[0],channels);
            foreach(var arm in arms) {
                var a=arm.inputObj;var b=arm.outputObj;
                Assert(a!=null && b!=null && arm.parameters[0]>=1 && arm.parameters[0]<=3,"invalid arm");
                if(a.recipeId!=0)Assert(need[a.recipeId].Product==arm.filterId,"incorrect supplier");
                if(a.itemId==2101)Assert(a.parameters[10]==arm.filterId,"wrong demand");
                if(b.itemId==2101)Assert(b.parameters[10]==arm.filterId,"wrong output chest");
                if(Stock.Belts.Contains(b.itemId)) Trace(b,arm.filterId,channels);
                var v=bp.buildings[arm.index];Assert(v.inputObj.index==a.index&&v.outputObj.index==b.index&&v.inputFromSlot==arm.inputFromSlot&&v.outputToSlot==arm.outputToSlot,"slots changed");
            }
            foreach(var arm in arms.Where(a=>Stock.Belts.Contains(a.inputObj.itemId))) Assert(channels.ContainsKey(arm.inputObj.index) && channels[arm.inputObj.index]==arm.filterId,"unreachable material "+arm.filterId);
            foreach(var machine in machines) {
                var ins=arms.Where(a=>a.outputObj==machine).Select(a=>a.filterId).OrderBy(i=>i);
                Assert(ins.SequenceEqual(need[machine.recipeId].Input.OrderBy(i=>i)),"wrong ingredients "+machine.recipeId);
                Assert(arms.Any(a=>a.inputObj==machine),"dead producer");
            }
            int[] feeds=info.Delivery?parts.Where(b=>b.itemId==2107).Select(b=>b.filterId).ToArray():belts.Where(b=>b.parameters.Length>0).Select(b=>b.parameters[0]).ToArray();
            Assert(feeds.OrderBy(a=>a).SequenceEqual(info.Feeds.OrderBy(a=>a))&&feeds.Distinct().Count()==feeds.Length,"external supplies");
            Assert(belts.Count==channels.Count,"extra belt");
            var poles=parts.Where(b=>b.itemId==2201).ToArray();
            var powered=new HashSet<int>{poles[0].index};
            for(int j=0;j<poles.Length;j++)foreach(var pole in poles)if(poles.Any(k=>powered.Contains(k.index)&&Distance(k,pole)<17.0))powered.Add(pole.index);
            Assert(powered.Count==poles.Length,"power connection");
            foreach(var unit in parts.Where(b=>b.itemId==2107||b.recipeId>0)) Assert(poles.Any(k=>Distance(k,unit)<=6.58),"power coverage");
        }
        Assert(actual.OrderBy(i=>i).SequenceEqual(jobs.Select(q=>q.Product).OrderBy(i=>i)),"wrong set");
        int fleet=d.Pages.Sum(page=>page.buildings.Count(b=>b.itemId==2107&&b.parameters[1]==2))*s.Startup(false);
        Assert((fleet==0||d.Bill[5003]==fleet)&&d.Bill.Values.Sum()==bill+fleet,"inventory");
    }
    static double Distance(BlueprintBuilding a,BlueprintBuilding b) {
        return Math.Sqrt(Math.Pow(a.localOffset_x-b.localOffset_x,2)+Math.Pow(a.localOffset_y-b.localOffset_y,2));
    }
    static void Trace(BlueprintBuilding b,int material,Dictionary<int,int> channels) {
        int bound=0;
        while(b!=null) {
            Assert(++bound<200,"cycle");
            int other;
            if(channels.TryGetValue(b.index,out other)) {Assert(other==material,"mixed belt");return;}
            channels.Add(b.index,material);
            if(b.outputObj!=null)Assert(Distance(b,b.outputObj)==1 || Distance(b,b.outputObj)==1.5 && b.localOffset_y==b.outputObj.localOffset_y,"gap");
            b=b.outputObj;
        }
    }
    static void CheckSeven(Draft d, int feed){
        var bp=d.Pages.Single();
        bool ore=feed==1;
        Assert(bp.dragBoxSize_x==(ore?33:14) && bp.dragBoxSize_y==(ore?14:15) && bp.buildings.Length==(ore?198:98),"menu size");
        Assert(d.Strips[0].Feeds.SequenceEqual(ore?new[]{1002,1001,1005}:new[]{1201,1202,1301,1101,1108}),"menu feed order");
        Assert(d.Strips[0].Orders.Select(q=>q.Product).SequenceEqual(ore?new[]{2101,2302,2011,2303,2203,2201,2001}:new[]{2201,2302,2011,2101,2303,2203,2001}),"menu output order");
    }
    public static void Export(string folder) {
        var names=new Dictionary<int,string> {
          {2001,"传送带"},{2011,"分拣器"},{2101,"小型储物仓"},{2201,"电力感应塔"},{2203,"风力涡轮机"},{2303,"制造台 Mk.I"},{2302,"电弧熔炉"},
          {1101,"铁块"},{1108,"石材"},{1301,"电路板"},{1202,"磁线圈"},{1201,"齿轮"},{1002,"铜矿"},{1001,"铁矿"},{1005,"石矿"}
        };
        string[] labels={"原矿单排","零件单排","零件双排","原矿配送","双排配送","续接_前四件","续接_后三件"};
        int[] feeds={1,2,2,1,2,2,2},modes={1,1,1,2,2,1,1},styles={1,1,2,1,2,3,3};
        for(int j=0;j<labels.Length;j++){
            var s=Sample();s.Feed=feeds[j];s.Mode=modes[j];s.Shape=styles[j];
            s.Name=id=>names.ContainsKey(id)?names[id]:id.ToString();
            var jobs=Seven();if(j==5)jobs=jobs.Take(4).ToList();if(j==6)jobs=jobs.Skip(4).ToList();
            var d=Draft.Solve(jobs,s);Verify(d,jobs,s);
            var bp=d.Pages.Single();bp.shortDesc="超市_"+labels[j];
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder,bp.shortDesc+".txt"),bp.ToBase64String(),System.Text.Encoding.ASCII);
        }
    }
    public static string Run() {
        pages=checks=0;var seven=Seven();string report="";
        foreach(int n in new[]{7,4})foreach(int feed in new[]{1,2})foreach(int mode in new[]{1,2}) {
            var jobs=seven.Take(n).ToList();var s=Sample();s.Feed=feed;s.Mode=mode;
            var d=Draft.Solve(jobs,s);Verify(d,jobs,s);
            var bp=d.Pages[0];
            if(n==7 && mode==1)CheckSeven(d,feed);
            report+=n+" "+(feed==1?"ore":"part")+" "+(mode==1?"belt":"depot")+" "+bp.dragBoxSize_x+"x"+bp.dragBoxSize_y+" "+bp.buildings.Length+" items. "+
              string.Join(" ",bp.buildings.GroupBy(t=>t.itemId).Select(g=>g.Key+"x"+g.Count()).ToArray())+"\n";
        }
        foreach(int mask in Enumerable.Range(1,127))foreach(int feed in new[]{1,2})foreach(int mode in new[]{1,2}){
            var jobs=seven.Where((q,j)=>(mask&(1<<j))!=0).ToList();var s=Sample();s.Feed=feed;s.Mode=mode;
            try {Verify(Draft.Solve(jobs,s),jobs,s);}
            catch(Exception ex) {throw new Exception(mask+" "+feed+" "+mode+" "+ex.Message,ex);}
        }
        foreach(int shape in new[]{1,2,3})foreach(int mask in Enumerable.Range(1,127)){
            var s=Sample();s.Feed=2;s.Mode=1;s.Shape=shape;
            var jobs=seven.Where((q,j)=>(mask&(1<<j))!=0).ToList();
            var d=Draft.Solve(jobs,s);
            Verify(d,jobs,s);
            if(shape==3){
                var bp=d.Pages.Single();
                Assert(bp.dragBoxSize_x==4*jobs.Count+1 && bp.dragBoxSize_y==10,"module pitch");
                foreach(int y in new[]{2,3,7,8,9})
                    Assert(bp.buildings.Count(b=>Stock.Belts.Contains(b.itemId)&&b.localOffset_y==y)==bp.dragBoxSize_x,"unbroken link");
                Assert(bp.buildings.All(b=>Stock.Belts.Contains(b.itemId)||b.localOffset_x<bp.dragBoxSize_x-1),"clear joint");
            }
        }
        foreach(int mask in new[]{1,2,4,8,16,32,64,127}) foreach(int shape in new[]{0,1,2,3}){
            var s=Sample();s.Feed=2;s.Mode=1;s.Shape=shape;
            var items=seven.Where((q,j)=>(mask&(1<<j))!=0).ToArray();
            var jobs=Enumerable.Range(0,17).Select(j=>items[j%items.Length]).ToList();
            Verify(Draft.Solve(jobs,s),jobs,s);
        }
        foreach(int mode in new[]{1,2}){
            var stockA=Sample();stockA.Feed=2;stockA.Mode=mode;stockA.Shape=2;
            var facing=Draft.Solve(seven,stockA);var single=stockA.Fresh();single.Shape=1;
            var line=Draft.Solve(seven,single);
            Assert(facing.Strips[0].Form==2&&line.Strips[0].Form==1,"shape override");
            var m=facing.Pages[0];var n=line.Pages[0];
            Assert(m.dragBoxSize_x*m.dragBoxSize_y<n.dragBoxSize_x*n.dragBoxSize_y&&m.buildings.Length<n.buildings.Length,"compact win");
            var s=Sample();s.InGame=true;s.Feed=2;s.Mode=mode;
            s.Bag=id=>id==2003||id==2002?0:500;
            var better=Draft.Solve(seven,s);Assert(better.Strips[0].Form==2,"auto shape");
        }
        var stock=Sample();stock.InGame=true;stock.Limit=150;
        var result=Draft.Solve(seven,stock);
        Verify(result,seven,stock);
        Assert(result.Pages.Count==1&&!result.Strips[0].Ore,"150 item cap keeps one plan");
        stock.Limit=300;
        result=Draft.Solve(seven,stock);Verify(result,seven,stock);
        Assert(result.Pages.Count==1&&result.Strips[0].Ore&&result.Strips[0].Delivery&&result.Bill[2107]==3,"three depots");
        stock.Bag=id=>id==2107?0:500;
        result=Draft.Solve(seven,stock);Verify(result,seven,stock);
        Assert(result.Pages.Count==1&&result.Strips[0].Ore&&!result.Strips[0].Delivery,"insufficient depots");
        stock.CanDeliver=false;stock.Bag=id=>500;
        result=Draft.Solve(seven,stock);Verify(result,seven,stock);
        Assert(!result.Strips[0].Delivery,"locked delivery");
        stock.Prep.Remove(6);
        result=Draft.Solve(seven,stock);Verify(result,seven,stock);
        Assert(!result.Strips[0].Ore,"locked coils");
        var many=seven.Concat(new[]{Product(2204,64,1101,1201,1108,1202),Product(2301,48,1101,1201,1202,1301)}).ToList();
        foreach(int cap in new[]{60,150,300,900})foreach(int tier in new[]{0,1,2,3,4}) {
            var s=Sample();s.Limit=cap;s.Tier=tier;s.InGame=true;
            Verify(Draft.Solve(many,s),many,s);
            var other=many.Concat(Enumerable.Range(1,6).Select(i=>Product(2700+i,700+i,Enumerable.Range(1300+i,i).ToArray()))).ToList();
            Verify(Draft.Solve(other,s),other,s);
        }
        return report+pages+" strips, "+checks+" checks OK";
    }
}



