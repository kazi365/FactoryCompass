using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using FactoryCompass;
public static partial class ChainTests{
 static Stock EarlyShop(Planner p,Stock basic,int[] ids,int limit){
  var s=basic.Fresh();s.InGame=true;s.Limit=limit;s.IntegratedMall=true;s.Mode=1;s.Tier=1;s.Grid=1;s.ArmTier=1;s.BeltTier=1;
  s.Unlocked=id=>basic.Unlocked(id)&&!new[]{2002,2003,2012,2013,2014,2304,2305,2318,2315,2319,2212}.Contains(id);
  s.Limits=ids.ToDictionary(id=>id,s.Stack);s.Prep=new Dictionary<int,Request>();
  foreach(int i in new[]{1101,1102,1104,1108,1201,1202,1301}) {
   Formula f=p.Get(i);s.Prep[f.Id]=new Request(i,f.Id,f.Type,f.In,f.Qty);
  }
  return s;
 }
 static ShopPlan BuildEarly(Planner p,Stock s,int[] ids,double rate=1){
  return new ShopPlanner(p,s,i=>i,Basket(ids),rate,new HashSet<int>(),new HashSet<int>(),new Dictionary<int,LocalFeed>()).Choose();
 }
#if STARTER_COLD
 static void CheckLastStagePages(Planner p,Stock basic){
  var belt=p.Get(GameIds.BeltI);
  var jobs=Enumerable.Range(0,160).Select(i=>new Request(GameIds.BeltI,belt.Id,0,belt.In,belt.Qty)).ToList();
  foreach(int mode in new[]{1,2}){
   var s=basic.Fresh();s.Mode=mode;s.InGame=false;s.Compact=false;s.CanDeliver=true;
   s.Limit=3600;
   var whole=Draft.Solve(jobs,s);
   var bp=whole.Pages.Single();
   A(ChainSheets.FitsPage(bp,s)&&bp.dragBoxSize_y>52,"a tall last stage stays on one page");
   var keep=s.Fresh();keep.KeepLanes=true;
   var prior=Draft.Solve(jobs,keep);
   A(prior.Pages.Count>1&&bp.dragBoxSize_x*bp.dragBoxSize_y<=prior.Pages.Sum(page=>page.dragBoxSize_x*page.dragBoxSize_y)&&
     prior.Bill.OrderBy(e=>e.Key).SequenceEqual(whole.Bill.OrderBy(e=>e.Key)),
     "fewer pages with no increase in area or construction bill");
   var site=s.Fresh();site.SiteWidth=54;site.SiteHeight=52;
   var bounded=Draft.Solve(jobs,site);
   A(bounded.Pages.Count>1&&bounded.Pages.All(page=>ChainSheets.FitsPage(page,site)),
     "keep explicit job-site bounds when considering taller strips");
   s.Limit=900;
   var smaller=Draft.Solve(jobs,s);
   A(smaller.Pages.Count==(bp.buildings.Length+s.Limit-1)/s.Limit&&
     smaller.Bill.OrderBy(e=>e.Key).SequenceEqual(whole.Bill.OrderBy(e=>e.Key)),
     "use the minimum pages without changing the last-stage kit");
   foreach(var draft in new[]{whole,smaller}){
    int found=0;
    foreach(var page in draft.Pages){
     var copy=RoundTrip(page);
     Layout.Validate(copy);Layout.ValidatePowerClearance(copy);GridCheck(copy);
     A(copy.buildings.Length<=(draft==whole?3600:900)&&copy.dragBoxSize_y<=156,"last-stage page cap");
     found+=copy.buildings.Count(b=>b.recipeId==belt.Id);
    }
    A(found==jobs.Count,"all requested workshops retained");
   }
  }
 }
 static void CheckShopOverrides(Planner p,Stock basic){
  var local=new Dictionary<int,LocalFeed>{{1402,new LocalFeed{Stock=100,Made=1000,Measured=true}}};
  var pins=new Dictionary<int,int>();
  int partLimit=300;
  int splitParts=0;
  bool starterGrades=false;
  Func<int[],int,int[],int[],ShopPlan> build=(ids,mode,buy,make)=>{
   var s=EarlyShop(p,basic,ids,partLimit);
   s.RecipeIds=new Dictionary<int,int>(pins);
   s.ShopBoundary=Math.Min(2,mode);
   if(mode==3){s.Mode=2;s.CanDeliver=true;}
   if(mode>=4)s.Dock=mode-3;
   if(ids.Contains(2305)||ids.Contains(2205)){s.Unlocked=basic.Unlocked;s.BeltTier=s.ArmTier=3;s.Tier=starterGrades?1:0;}
   var o=new ShopPlanner(p,s,i=>i,Basket(ids),1,new HashSet<int>(buy),new HashSet<int>(make),local).Choose();
   CheckBus(o,true);
   A(o.Layout.Parts<=s.Limit&&o.Service!=null&&o.Service.Fulfilment>=.999999&&
     o.Service.First.Count==ids.Length,"all edited shelves must refill");
   return o;
  };
  var four=new[]{2001,2011,2101,2201};
  var gear=build(four,1,new[]{1201},new int[0]);
  A(new HashSet<int>(gear.Layout.Layouts.Strips[0].Feeds).SetEquals(new[]{1001,1002,1005,1201})&&
    !gear.Layout.Units.ContainsKey(1201)&&gear.Layout.Layouts.Pages[0].desc.Contains("原矿 + 零件"),"external gear on ore bus");
  var back=build(four,1,new int[0],new[]{1201});
  A(back.External.Count==0&&back.Layout.Units.ContainsKey(1201),"return gear to ore production");
  var mk3=new[]{2305};
  foreach(bool make in new[]{false,true}){
   var mixed=build(mk3,1,make?new int[0]:new[]{1124},make?new[]{1124}:new int[0]);
   A(mixed.Layout.Layouts.Strips[0].Feeds.Any(ShopPlanner.Raw)&&mixed.Layout.Units.ContainsKey(1402)&&
     mixed.Layout.Units.ContainsKey(1124)==make&&mixed.External.Contains(1124)!=make&&
     mixed.Service.First[2305]<=120,"ore-first Mk.III with only nanotubes pinned");
  }
  foreach(int mode in Enumerable.Range(0,6)){
   var iron=build(four,mode,new[]{1201},new[]{1101});
   A(iron.External.Contains(1201)&&iron.Layout.Units.ContainsKey(1101)&&
     iron.Layout.Layouts.Strips[0].Feeds.Contains(1001),"manual smelting survives every mode");
   var tubes=build(mk3,mode,new[]{2304,1305,1115,1113,1123,1106},new[]{1124});
   A(tubes.Layout.Units.ContainsKey(1402)&&tubes.Layout.Units.ContainsKey(1124)&&
     !tubes.External.Contains(1124)&&tubes.Chain.Nodes[1124].Kind==3,"manual chemical production under local broadband");
   var outside=build(mk3,mode,new[]{2304,1305,1115,1113,1124},new int[0]);
   A(outside.Layout.Units.ContainsKey(1402)&&!outside.Layout.Units.ContainsKey(1124)&&
     outside.External.SetEquals(new[]{2304,1305,1115,1113,1124}),"external tubes replace plant and its inputs");
   // A local broadband supply must not cut away the selected nanotube process.
   pins[1124]=35;
   var high=build(mk3,mode,new int[0],new int[0]);
   var bill=new ShopDemand(high.Chain,high.Layout.Shelf).Incoming;
   var page=high.Layout.Layouts.Pages.Single();
   A(high.Layout.Units.ContainsKey(1402)&&high.Chain.Nodes[1124].Recipe.Id==35&&
     page.buildings.Any(b=>b.recipeId==35)&&page.buildings.All(b=>b.recipeId!=33)&&
     bill[1015]==2400&&!bill.ContainsKey(1124),"rare nanotubes on the actual Mk.III bus");
   pins[1113]=62;
   var both=build(mk3,mode,new int[0],new int[0]);
   A(both.Chain.Nodes[1124].Recipe.Id==35&&both.Chain.Nodes[1113].Recipe.Id==62&&
     new ShopDemand(both.Chain,both.Layout.Shelf).Incoming[1013]==400,"independent sibling recipes");
   pins.Remove(1113);
   var suspended=build(mk3,mode,new[]{1124},new int[0]);
   A(!suspended.Layout.Units.ContainsKey(1124)&&suspended.External.Contains(1124),"import suspends the recipe");
   pins[1124]=33;
   var normal=build(mk3,mode,new int[0],new int[0]);
   A(normal.Chain.Nodes[1124].Recipe.Id==33&&
     !new ShopDemand(normal.Chain,normal.Layout.Shelf).Incoming.ContainsKey(1015),"switch back to standard nanotubes");
   pins.Clear();
  }
  // A local supply of high-purity silicon must not hide the selected ore source.
  local[1105]=new LocalFeed{Stock=100,Made=1000,Measured=true};
  foreach(int mode in Enumerable.Range(0,6)){
   var solar=new[]{2205};
   var mined=build(solar,mode,new int[0],new[]{1105});
   var ore=new ShopDemand(mined.Chain,mined.Layout.Shelf).Incoming;
   A(ore[1003]==1000&&!ore.ContainsKey(1005)&&!mined.Layout.Units.ContainsKey(1003),"solar panels gather silicon by default");
   pins[1003]=34;
   var smelt=build(solar,mode,new int[0],new int[0]);
   var stone=new ShopDemand(smelt.Chain,smelt.Layout.Shelf).Incoming;
   A(stone[1005]==10000&&!stone.ContainsKey(1003)&&!stone.ContainsKey(1105)&&
     smelt.Layout.Layouts.Pages.Single().buildings.Any(b=>b.recipeId==34),"solar panels smelt stone on the bus");
   pins.Clear();
  }
  var pair=new[]{2205,2305};
  var imports=new[]{2304,1305,1115,1104,1301};
  pins[1003]=34;pins[1113]=37;pins[1124]=35;
  partLimit=900;
  foreach(int mode in Enumerable.Range(0,6)){
   var split=build(pair,mode,imports,new[]{1105});
   var incoming=new ShopDemand(split.Chain,split.Layout.Shelf).Incoming;
   A(split.Service.First.Values.Max()<=180&&incoming[1005]==26000&&incoming[1015]==2400&&
     !incoming.ContainsKey(1003)&&split.Layout.Shelf[2205]==50&&split.Layout.Shelf[2305]==50,
     "solar panels and Mk.III must both get silicon before either bin fills");
   // This bus mixes smelters, assemblers and chemical plants. Retain the
   // two silicon branches and compare actual cold starts for both bins.
   var original=ChainSheets.Mall(split.Chain,split.Stock);
   var service=original.Forecast(split.Chain,split.Stock);
   var oldPage=original.Layouts.Pages.Single();var newPage=split.Layout.Layouts.Pages.Single();
   A(newPage.dragBoxSize_x<=oldPage.dragBoxSize_x*.8&&newPage.dragBoxSize_y<=oldPage.dragBoxSize_y&&
     split.Layout.Parts<=original.Parts&&split.Layout.TotalMW<=original.TotalMW+1e-8&&
     split.Layout.Couriers<=original.Couriers&&split.Layout.Docks==original.Docks&&
     split.Service.Seconds<=service.Seconds&&pair.All(i=>split.Service.First[i]<=service.First[i]&&
       split.Service.FirstTwoMinutes[i]+1e-6>=service.FirstTwoMinutes[i]),"compact mixed shop mode "+mode);
   // The uncompressed bus exceeds this limit. The exact same compact bus
   // still fits, with its original recipes, input quantities and shelf times.
   partLimit=split.Layout.Parts;
   if(mode==0)splitParts=partLimit;
   var exact=build(pair,mode,imports,new[]{1105});
   A(exact.Layout.Layouts.Pages.Count==1&&exact.Layout.Area<=split.Layout.Area&&
     exact.Layout.Layouts.Strips.Single().InletQuantities.SequenceEqual(split.Layout.Layouts.Strips.Single().InletQuantities)&&
     ShopPlanner.ServesAtLeast(split.Service,exact.Service,split.Layout.Shelf),
     "compact before rejecting a tight single-page shop in mode "+mode);
   partLimit=900;
  }
  partLimit=splitParts-1;
  var below=build(pair,0,imports,new[]{1105});
  A(below.Stock.ShopPattern!=Stock.SplitBranches&&below.Chain.Nodes[1003].Recipe.Id==34&&below.Layout.Parts<=partLimit,
    "when the split misses by one part keep the smaller shared route");
  partLimit=550;
  var automatic=build(pair,0,imports,new[]{1105});
  A(automatic.Stock.ShopPattern==Stock.SplitBranches&&automatic.Layout.Parts<=partLimit&&
    automatic.Service.First.Values.Max()<=180,"automatic high tiers can now afford both branches");
  // The original 550-part stress case used starter workshops and fast transport.
  starterGrades=true;partLimit=550;
  var tight=build(pair,0,imports,new[]{1105});
  A(tight.Stock.ShopPattern==Stock.SplitBranches&&tight.Chain.Nodes[1003].Recipe.Id==34&&
    tight.Layout.Parts<=partLimit&&tight.Service.First.Values.Max()<=180,
    "refit the split before falling back to the slower shared starter bus");
  starterGrades=false;pins.Clear();partLimit=300;
  local.Remove(1105);
  pins[1124]=35;
  var shared=build(new[]{2305,2211},2,new[]{1107,1205,1303,2304,1305,1113,1115},new int[0]);
  A(shared.Chain.Steps.Count(n=>n.Recipe.In.Contains(1124))==2&&
    new ShopDemand(shared.Chain,shared.Layout.Shelf).Incoming[1015]==3600,"shelves share one nanotube recipe");
  var tower=shared.Stock.Fresh();tower.Dock=1;tower.RecipeIds=new Dictionary<int,int>{{1124,33}};
  Func<double,ShopPlan> size=rate=>new ShopPlanner(p,tower,i=>i,Basket(new[]{2305,2211}),rate,
    shared.External,new HashSet<int>(),local).Choose();
  ShopPlan fitted;
  try{fitted=size(1);}
  catch(ShopPlanner.PageLimit){fitted=size(.5);}
  CheckBus(fitted,true);
  A(fitted.Layout.Parts<=tower.Limit&&fitted.Chain.Nodes[1124].Recipe.Id==33&&
    fitted.Layout.Shelf[2305]==50&&fitted.Layout.Shelf[2211]==50&&fitted.Service.Fulfilment>=.999999,
    "smaller three-tower plan preserves both bin targets and the recipe");
  var known=p.Known;
  bool denied=false;
  try{
   p.Known=id=>id!=35&&(known==null||known(id));
   build(mk3,2,new int[0],new int[0]);
  }catch(InvalidOperationException ex){denied=ex.Message.Contains("科技未解锁");}
  finally{p.Known=known;}
  A(denied,"a locked shop recipe cannot fall back to an import or an alternate");
  A(!ShopPlanner.OnBus(p.Recipes[1123].Single(f=>f.Id==32),3,false),"a coproduct needs a dedicated line");
  var preview=EarlyShop(p,basic,mk3,0);
  preview.InGame=false;preview.Unlocked=basic.Unlocked;preview.Tier=preview.Grid=preview.ArmTier=preview.BeltTier=0;
  preview.ArmTier=1; // Preserve the original short-arm stress case even with high-tier automatic equipment.
  preview.RecipeIds=new Dictionary<int,int>{{1124,35},{1113,62}};
  var rare=BuildEarly(p,preview,mk3);
  CheckBus(rare,true);
  var intake=rare.Layout.Layouts.Pages.Single().buildings.Where(b=>Stock.IsArm(b.itemId)&&
    b.filterId==1015&&b.outputObj.recipeId==35).Sum(b=>ArmTransport.Rate(preview,b));
  A(intake>=48&&rare.Layout.TransportBound>=.999999&&rare.Service.Fulfilment>=.999999,
    "the two rare recipes need a short Mk.I sorter for spiniform crystals");
  var locked=EarlyShop(p,basic,four,300);locked.Unlocked=id=>id!=1101&&basic.Unlocked(id);
  bool rejected=false;
  try{new ShopPlanner(p,locked,i=>i,Basket(four),1,new HashSet<int>(),new HashSet<int>{1101},local).Choose();}
  catch(InvalidOperationException ex){rejected=ex.Message.Contains("科技未解锁");}
  A(rejected,"locked manual process must not turn into a silent import");
 }
 static void CheckRouteOverrides(Planner p,Stock basic){
  foreach(RoutePreference preference in Enum.GetValues(typeof(RoutePreference)))
  foreach(bool onPlanet in new[]{false,true})foreach(bool make in new[]{false,true}){
   p.Preference=preference;
   var local=new Dictionary<int,LocalFeed>();
   if(onPlanet)local[1402]=new LocalFeed{Stock=100,Made=1000,Measured=true};
   var buy=new HashSet<int>{2304,1305,1113,1115,1123,1106};var keep=new HashSet<int>();
   if(make)keep.Add(1124);else buy.Add(1124);
   var root=new AutoPlan{Stock=basic.Fresh(),Recipes=p,Product=2305,PerMinute=15,Outside=buy,Family=i=>i};
   AutoPlan.Result result=null;AutoPlan selected=null;
   new RecipeSearch(root,local,keep).Run(()=>false,(m,r)=>{selected=m;result=r;});
   A(result!=null&&result.Pick!=null,"Mk.III calculator plan");
   var plan=RecipeSearch.Route(selected,result);
   var edge=p.Route(plan,2305).Single(e=>e.Item==1124);
   A(edge.Parent==1402&&edge.Toggle&&edge.External!=make&&plan.Steps.ContainsKey(1124)==make,
      "preserve individual toggle under every recipe preference");
   Eq(240,edge.PerMinute);
  }
 }
#endif
 static string ShopStats(ShopPlan o){
  var v=o.Service??o.Layout.Forecast(o.Chain,o.Stock);
  return String.Format("parts={0,3} iron={1} first={2,4} full={3,4} fill={4:P1} feeds={5} x{6}",o.Layout.Parts,o.Layout.Layouts.Pages.Single().buildings.Count(b=>b.recipeId==1),
    v.First.Values.DefaultIfEmpty(-1).Max(),v.Seconds,v.Fulfilment,String.Join(",",o.Layout.Layouts.Strips.Single().Feeds),v.First.Count);
 }
 // Native direct links between an arc furnace and a Mk.I assembler
 // require four grid units, including for a sorter on a side socket.
 static void CheckStarterFeed(BlueprintData bp,Stock stock,string note){
  var arms=bp.buildings.Where(b=>b.itemId==2011).ToList();
  var smelters=bp.buildings.Where(b=>b.itemId==2302);
  foreach(var unit in smelters){
   foreach(var assembler in bp.buildings.Where(b=>b.itemId==2303))
    A(Math.Max(Math.Abs(unit.localOffset_x-assembler.localOffset_x),
       Math.Abs(unit.localOffset_y-assembler.localOffset_y))>=4,"furnace clearance "+note);
   if(unit.recipeId!=1)continue;
   A(arms.Where(a=>a.outputObj==unit).Sum(a=>ArmTransport.Rate(stock,a))>=60,"iron intake "+note);
   A(arms.Where(a=>a.inputObj==unit).Sum(a=>ArmTransport.Rate(stock,a))>=60,"iron output "+note);
  }
  A(smelters.Sum(b=>b.recipeId==1?60:b.recipeId==2?40:0)<=ArmTransport.Belt(2001),"yellow ore belt "+note);
 }
 static string WriteShop(ShopPlan plan,int[] ids,string folder,string key){
  var bp=plan.Layout.Layouts.Pages.Single();
  var service=plan.Service??plan.Layout.Forecast(plan.Chain,plan.Stock);
  if(!String.IsNullOrEmpty(folder)){
   Directory.CreateDirectory(folder);
   File.WriteAllText(Path.Combine(folder,key+".txt"),bp.ToBase64String());
  }
  var belt=bp.buildings.Where(b=>Stock.Belts.Contains(b.itemId)).ToArray();
  return String.Join(",",new[]{key,String.Join("·",ids.Select(id=>plan.Stock.Name(id)).ToArray()),
   String.Join(" ",ids.Select(id=>id.ToString()).ToArray()),plan.Stock.Limit.ToString(),"1",bp.buildings.Length.ToString(),
   bp.dragBoxSize_x.ToString(),bp.dragBoxSize_y.ToString(),belt.Length.ToString(),belt.Count(b=>b.localOffset_z>0).ToString(),
   service.First.Values.DefaultIfEmpty(-1).Max().ToString(),service.Seconds.ToString(),(ids.Length-service.First.Count).ToString(),
   service.Fulfilment.ToString("R",System.Globalization.CultureInfo.InvariantCulture),
   String.Join(" ",ids.Select(id=>id+"="+(service.First.ContainsKey(id)?service.First[id]:-1)).ToArray()),
   String.Join(" ",plan.Layout.Layouts.Strips.Single().Feeds.Select(id=>id.ToString()).ToArray()),
   String.Join(" ",bp.buildings.Where(b=>b.recipeId>0).GroupBy(b=>b.recipeId).OrderBy(g=>g.Key).Select(g=>g.Key+"="+g.Count()).ToArray()),
   plan.External.Count==0?"原矿":"零件"});
 }
 static void CheckRefill(ShopPlan plan,int[] ids,int limit,string note){
  var page=plan.Layout.Layouts.Pages.Single();
  A(page.buildings.Length<=limit&&page.buildings.Where(b=>Stock.Belts.Contains(b.itemId))
   .All(b=>b.itemId==GameIds.BeltI&&b.localOffset_z==0),"ground bus "+note);
  var result=plan.Service;
  A(result!=null&&result.Fulfilment>=.999999&&result.First.Count==ids.Length&&
    result.Seconds<=1800,"refill complete "+note);
  foreach(int id in ids){
   A(plan.Layout.Shelf[id]==plan.Stock.Limits[id]&&result.Made[id]+1e-6>=plan.Layout.Shelf[id]&&
     result.First.ContainsKey(id)&&result.First[id]>0&&result.First[id]<=result.Seconds,"shelf "+id+" "+note);
  }
 }
 const string ShopHeader="case,name,ids,limit,pages,parts,width,height,belts,raised,first,full,starved,fill,firstByProduct,feeds,recipes,boundary";
 static readonly int[] PowerShop={2901,2301,2302,2204};
#if STARTER_COLD
 static void CheckLongRow(ShopPlan plan,int[] ids,string key){
  var v=plan.Service;
  string note=key+" "+ShopStats(plan);
  A(v.First.Values.Max()<=600,"last first item "+note);
  if(plan.Stock.Limit==150&&ids.SequenceEqual(new[]{2001,2201,2303,2302,2301,2901}))
   A(plan.External.Count==0&&v.Seconds<=1156,"shared kiln inlet "+note);
  if(ids.SequenceEqual(new[]{2011,2101,2201,2203,2303,2302,2301,2901})){
   A(plan.External.Count==0&&plan.Layout.Balanced&&v.First.Values.Max()<=90&&v.Seconds<=1243,note);
   A(ids.All(id=>v.FirstTwoMinutes[id]+1e-6>=2),"first two minutes "+note);
   A(plan.Layout.ShopDraw(plan.Chain,1001)<=340&&plan.Layout.ShopDraw(plan.Chain,1002)<=60&&
     plan.Layout.ShopDraw(plan.Chain,1005)<=120,"ore draw "+note);
   var replay=plan.Layout.Forecast(plan.Chain,plan.Stock);
   A(replay.Seconds==v.Seconds&&ids.All(id=>v.First[id]==replay.First[id]),"complete refill replay "+note);
   var normal=plan.Layout.LimitedRefill(plan.Chain,plan.Stock,1001,300);
   A(normal.First.Count==ids.Length&&normal.First.Values.Max()<=90&&normal.Seconds<=1243&&
     normal.Fulfilment>=.999999,"300 iron/min "+note);
   var half=plan.Layout.LimitedRefill(plan.Chain,plan.Stock,1001,180);
   A(half.First.Count==ids.Length&&half.Fulfilment>=.999999,"half-belt iron "+note);
   Console.WriteLine("Eight shelves "+note+" first="+String.Join(" ",ids.Select(id=>id+"="+v.First[id]))+
    " min at 120s="+v.FirstTwoMinutes.Values.Min().ToString("F2")+
    " 300 iron/min last="+normal.First.Values.Max()+" full="+normal.Seconds+
    " half-belt last="+half.First.Values.Max()+" full="+half.Seconds);
  }
  if(ids.SequenceEqual(new[]{2001,2101,2203,2303,2302,2301})||
     ids.SequenceEqual(new[]{2001,2101,2203,2303,2301,2901})){
   A(plan.External.Count==0&&v.First.Values.Max()<=120&&v.Seconds<=1420,"shared gear "+note);
  }
 }
 static void CheckPowerShop(Planner p,Stock basic){
  foreach(int limit in new[]{150,300}){
   var s=EarlyShop(p,basic,PowerShop,limit);
   s.ShopBoundary=1;
   var plan=BuildEarly(p,s,PowerShop);
   var sheet=plan.Layout;
   var page=sheet.Layouts.Pages.Single();
   var service=plan.Service;
   string note="four-shelf cold start "+ShopStats(plan);
   CheckBus(plan);
   CheckRefill(plan,PowerShop,limit,note);
   CheckStarterFeed(page,s,note);
   A(plan.External.Count==0&&ShopPlanner.Prompt(plan)&&sheet.Units[1101].Count>=4&&
     sheet.Units[1102].Count>=2&&sheet.Units[1201].Count>=2,note);
   var head=page.buildings.Where(b=>b.itemId==2001&&b.parameters.Length>=2&&b.parameters[0]>0)
       .ToDictionary(b=>b.parameters[0]);
   A(head.Count==3&&head[1001].parameters[1]==2700&&head[1002].parameters[1]==550&&
       head[1005].parameters[1]==700,"batch inputs "+note);
   A(sheet.ShopDraw(plan.Chain,1001)==320&&sheet.ShopDraw(plan.Chain,1002)==60&&
       sheet.ShopDraw(plan.Chain,1005)==120,"full load "+note);
   A(service.First.Values.Max()-service.First.Values.Min()<=30&&
     service.FirstTwoMinutes.Values.Min()>=4&&service.Seconds<=1100,note);
   var normal=sheet.LimitedRefill(plan.Chain,plan.Stock,1001,300);
   var low=sheet.LimitedRefill(plan.Chain,plan.Stock,1001,180);
   A(normal.First.Count==4&&normal.First.Values.Max()<=60&&normal.FirstTwoMinutes.Values.Min()>=4&&
     low.First.Count==4&&low.First.Values.Max()<=300&&low.Seconds<=1500&&low.Fulfilment>=.999999,
     "limited ore "+note);
   Console.WriteLine(note+" half-belt last="+low.First.Values.Max()+" full="+low.Seconds);
  }
 }
#endif
 public static string FourShelfChecks(string fixture,string folder,bool baseline,bool largerCap){
  Stock basic;var p=Vanilla(fixture,out basic);
  var pool=new[]{2001,2011,2101,2201,2203,2303,2302,2301,2901,2204};
  var rows=new List<string>{ShopHeader};
  int limit=largerCap?300:150;
  for(int mask=0;mask<(1<<pool.Length);mask++){
   var ids=pool.Where((id,i)=>(mask&(1<<i))!=0).ToArray();
   if(ids.Length!=4)continue;
   var s=EarlyShop(p,basic,ids,limit);
   var plan=BuildEarly(p,s,ids);
   bool sample=PowerShop.All(ids.Contains);
   rows.Add(WriteShop(plan,ids,folder,sample?"four-power":"four-"+mask));
   if(sample)Console.WriteLine(rows.Last());
   if(baseline)continue;
   CheckBus(plan);
   string note=String.Join("+",ids.Select(s.Name).ToArray())+" "+ShopStats(plan);
   A(plan.External.Count==0&&plan.Service!=null&&plan.Service.First.Values.Max()<=90,note);
   CheckStarterFeed(plan.Layout.Layouts.Pages.Single(),s,note);
   CheckRefill(plan,ids,limit,note);
  }
  if(!String.IsNullOrEmpty(folder))File.WriteAllLines(Path.Combine(folder,"shop.csv"),rows,System.Text.Encoding.UTF8);
  A(rows.Count==211,"four-shelf coverage");
#if STARTER_COLD
  if(!baseline)CheckPowerShop(p,basic);
#endif
  return baseline?"Four-shelf baseline exported":"All 210 four-shelf orders passed";
 }
 public static string StarterShopChecks(string fixture,string folder,bool baseline,bool exhaustive,bool largerCap){
  var rows=new List<string>{ShopHeader};
  Stock basic;var p=Vanilla(fixture,out basic);
  if(!exhaustive)for(int mask=0;mask<32;mask++){
   var ids=new[]{2001,2011}.Concat(new[]{2101,2201,2203,2303,2302}.Where((v,i)=>(mask&(1<<i))!=0)).ToArray();
   int limit=mask==31?300:150;
   var s=EarlyShop(p,basic,ids,limit);
   var plan=BuildEarly(p,s,ids,mask==8?6:1);
   rows.Add(WriteShop(plan,ids,folder,"starter-"+mask));
   if(baseline)continue;
   CheckBus(plan);
   var bp=plan.Layout.Layouts.Pages.Single();
   var service=plan.Service;
   int iron=bp.buildings.Count(b=>b.recipeId==1);
   string note="mask="+mask+" "+ShopStats(plan);
   CheckStarterFeed(bp,s,note);
   A(plan.Layout.Parts<=limit&&plan.External.Count==0&&plan.Layout.Balanced,note);
   A(iron>=3&&iron<=5&&(!ids.Contains(2303)||iron==5),note);
   // The number of workshops follows aggregate shelf demand. Only
   // parallelise the shared gear stage when more than one consumer uses it.
   int wheels=bp.buildings.Count(b=>b.recipeId==5);
   A(wheels>=1&&wheels<=plan.Chain.Steps.Count(n=>n.Recipe.In.Contains(1201))+1&&
       (mask!=8||wheels==3)&&ShopPlanner.ServedStarter(plan),note);
   CheckRefill(plan,ids,limit,note);
   A(!bp.buildings.Any(b=>b.itemId==2002||b.itemId==2003||b.itemId>=2012&&b.itemId<=2014),note);
   A(service!=null&&service.Fulfilment>=.999999&&service.First.Count==ids.Length&&
       service.First.Values.Max()<=90&&service.Seconds<=820,note);
   var row=plan.Layout.Layouts.Strips.Single();
   var demand=new ShopDemand(plan.Chain,s.Limits);
   A(row.Feeds.All(ShopPlanner.Raw)&&row.Feeds.Select(i=>demand.Incoming[i]).SequenceEqual(row.InletQuantities),note);
   if(new[]{0,3,8,26,27,31}.Contains(mask))Console.WriteLine(note);
  }
  // Include orders missing one or both starter logistics buildings,
  // and orders with a miner, a lab or both. Stratify across 5-8 shelves.
  int group=32;
  var items=new[]{2001,2011,2101,2201,2203,2303,2302,2301,2901};
  foreach(int size in new[]{5,6,7,8}){
   var selections=Enumerable.Range(1,511).Select(mask=>items.Where((id,i)=>(mask&(1<<i))!=0).ToArray())
    .Where(a=>a.Length==size&&(exhaustive||(!a.Contains(2001)||!a.Contains(2011))&&(a.Contains(2301)||a.Contains(2901)))).ToList();
   int count=exhaustive?selections.Count:Math.Min(selections.Count,size==8?2:10);
   for(int index=0;index<count;index++){
    var ids=selections[index*(selections.Count-1)/(count-1)];
    var s=EarlyShop(p,basic,ids,largerCap||size>6?300:150);
    var plan=BuildEarly(p,s,ids);
    string key=exhaustive?"combo-"+(group-32):"starter-"+group;
    rows.Add(WriteShop(plan,ids,folder,key));
    if(!baseline){
     CheckBus(plan);
     CheckRefill(plan,ids,s.Limit,"variant "+group+" "+ShopStats(plan));
#if STARTER_COLD
     CheckLongRow(plan,ids,key);
#endif
     var page=plan.Layout.Layouts.Pages.Single();
     if(plan.External.Count==0)CheckStarterFeed(page,s,"variant "+group);
     else A(!largerCap&&size==6&&plan.Layout.Constraints.Any(c=>c.Contains("外接"))&&
       page.desc.Contains("外接"),"explicit component fallback "+group);
    }
    group++;
   }
  }
  if(!String.IsNullOrEmpty(folder))File.WriteAllLines(Path.Combine(folder,"shop.csv"),rows,System.Text.Encoding.UTF8);
  A(rows.Count==(exhaustive?256:65),"all shop combinations audited");
  if(baseline)return "Shop layouts exported for comparison";
  if(exhaustive)return "All 255 five-to-eight-shelf variants passed";
  var four=new[]{2001,2011,2101,2201};
  var components=EarlyShop(p,basic,four,150);components.ShopBoundary=2;
  var supplied=BuildEarly(p,components,four);
  A(supplied.External.Count>0&&!supplied.Layout.Balanced,"respect component boundary");
  var force=EarlyShop(p,basic,four,300);
  var sourced=new ShopPlanner(p,force,i=>i,Basket(four),1,new HashSet<int>{1101},
    new HashSet<int>(),new Dictionary<int,LocalFeed>()).Choose();
  A(sourced.External.Contains(1101)&&!sourced.Layout.Balanced,"respect external iron");
  force.Prep.Remove(4);force.ShopBoundary=1;
  A(!BuildEarly(p,force,four).Layout.Balanced,"missing stone recipe disables template");
  var seven=new[]{2001,2011,2101,2201,2203,2303,2302};
  var budget=EarlyShop(p,basic,seven,150);budget.ShopBoundary=1;
  var preview=BuildEarly(p,budget,seven);
  // Seven shelves on ores alone are too big for this limit and slow to start.
  // With a few parts bought they fit, and an ore still comes in.
  Console.WriteLine("Ore first, limit 150: "+preview.Layout.Parts+" parts, buys "+preview.External.Count+", first pieces after "+preview.Service.First.Values.Max()+" s");
  A(preview.Layout.Parts<=150&&preview.Layout.Layouts.Pages.Count==1&&preview.Service.First.Count==seven.Length&&
    preview.Service.First.Values.Max()<=300&&preview.Hastened.Length>0&&
    preview.Chain.Active.Any(n=>n.Import>1e-7&&ShopPlanner.Raw(n.Id)),"ore first within the limit");
#if STARTER_COLD
  CheckLastStagePages(p,basic);
  CheckShopOverrides(p,basic);
  CheckRouteOverrides(p,basic);
#endif
  return "Starter shop OK (32 subsets + 32 custom orders, first arrival and full refill by shelf, component boundary, external iron, missing recipe, explicit ore budget)";
 }
}
