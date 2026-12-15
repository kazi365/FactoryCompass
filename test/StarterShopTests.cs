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
 public static string StarterShopChecks(string fixture,string folder){
  Stock basic;var p=Vanilla(fixture,out basic);
  for(int mask=0;mask<32;mask++){
   var ids=new[]{2001,2011}.Concat(new[]{2101,2201,2203,2303,2302}.Where((v,i)=>(mask&(1<<i))!=0)).ToArray();
   int limit=mask==31?300:150;
   var s=EarlyShop(p,basic,ids,limit);
   var plan=BuildEarly(p,s,ids,mask==8?6:1);
   CheckBus(plan);
   var bp=plan.Layout.Layouts.Pages.Single();
   var service=plan.Service;
   int iron=bp.buildings.Count(b=>b.recipeId==1);
   string note="mask="+mask+" "+ShopStats(plan);
   CheckStarterFeed(bp,s,note);
   A(plan.Layout.Parts<=limit&&plan.External.Count==0&&plan.Layout.Balanced,note);
   A(iron>=3&&iron<=5&&(!ids.Contains(2303)||iron==5),note);
   A(bp.buildings.Count(b=>b.recipeId==5)==(mask==8?3:1)&&ShopPlanner.ServedStarter(plan),note);
   A(!bp.buildings.Any(b=>b.itemId==2002||b.itemId==2003||b.itemId>=2012&&b.itemId<=2014),note);
   A(service!=null&&service.Fulfilment>=.999999&&service.First.Count==ids.Length&&
       service.First.Values.Max()<=90&&service.Seconds<=820,note);
   var row=plan.Layout.Layouts.Strips.Single();
   var demand=new ShopDemand(plan.Chain,s.Limits);
   A(row.Feeds.All(ShopPlanner.Raw)&&row.Feeds.Select(i=>demand.Incoming[i]).SequenceEqual(row.InletQuantities),note);
   if(new[]{0,3,8,26,27,31}.Contains(mask))Console.WriteLine(note);
   if(!String.IsNullOrEmpty(folder)){
    Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder,"starter-"+mask+".txt"),bp.ToBase64String());
   }
  }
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
  A(preview.External.Count==0&&preview.Layout.Layouts.Pages.Count==1&&
    preview.Layout.Constraints.Any(x=>x.Contains("当前蓝图上限")),"retain explicit ore preview");
  return "Starter shop OK (32 subsets, component boundary, external iron, missing recipe, explicit ore budget)";
 }
}
