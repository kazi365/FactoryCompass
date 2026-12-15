using System;
using System.Linq;
using System.Collections.Generic;
namespace FactoryCompass {
    public sealed class LoadInfo {
        public int Material,Line;
        public double Rate,Limit;
        public bool Busy{get{return Limit>0&&Rate>=Limit*.965;}}
        public LoadInfo(int id,double rate,double cap,int line){Material=id;Rate=rate;Limit=cap;Line=line;}
    }
    public sealed partial class ChainSheets {
        public readonly Dictionary<int,int> Changes=new Dictionary<int,int>();
        internal void Inspect(SupplyChain chain,Stock stock){
            Units.Clear();Capacity.Clear();Power=0;
            ReadUnits(chain);
            Layouts.Bill=Layouts.Pages.SelectMany(p=>p.buildings).GroupBy(b=>(int)b.itemId).ToDictionary(g=>g.Key,g=>g.Count());
            Layouts.Short=Missing=stock.InGame?Layouts.Bill.Sum(p=>Math.Max(0,p.Value-stock.Bag(p.Key))):0;
            TransportBound=1;Audit(chain,stock);
            Trial=Forecast(chain,stock,null,true);
        }
        internal void Replace(Dictionary<int,int> changes,SupplyChain chain,Stock stock){
            var bp=Layouts.Pages[0];var old=new Dictionary<int,int>();
            var original=new Dictionary<int,int>(Changes);
            try{
                foreach(var pair in changes){
                    var b=bp.buildings[pair.Key];int id=pair.Value;
                    int[] allowed=Stock.Belts.Contains(b.itemId)?Stock.Belts:Stock.Arms.Contains(b.itemId)?Stock.Arms:Stock.Pools.FirstOrDefault(a=>a.Contains(b.itemId));
                    if(allowed==null||!allowed.Contains(id)||stock.Model(id)<=0||!stock.Unlocked(id))throw new InvalidOperationException("不可替换或该设备尚未解锁");
                    if(b.recipeId>0&&bp.buildings.Any(x=>x!=b&&x.recipeId>0&&x.localOffset_x==b.localOffset_x&&x.localOffset_y==b.localOffset_y))
                        throw new InvalidOperationException("多层研究站请在左侧整组换级");
                    old[b.index]=b.itemId;b.itemId=(short)id;b.modelIndex=(short)stock.Model(id);Changes[b.index]=id;
                }
                Layout.Validate(bp);Layout.ValidatePowerClearance(bp);Inspect(chain,stock);
                if(Single&&(!AutoPlan.Safe(Trial)||TransportBound<.999999))
                    throw new InvalidOperationException("替换会导致掉产或堵塞，已恢复原设备");
            }catch{
                foreach(var pair in old){var b=bp.buildings[pair.Key];b.itemId=(short)pair.Value;b.modelIndex=(short)stock.Model(pair.Value);}
                Changes.Clear();foreach(var v in original)Changes[v.Key]=v.Value;
                Inspect(chain,stock);throw;
            }
        }
    }
}
