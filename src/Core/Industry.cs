using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FactoryCompass {
    internal static class World {
        public static bool Playing {
            get { return !DSPGame.IsMenuDemo && GameMain.instance!=null && !GameMain.instance.isMenuDemo &&
                GameMain.isRunning && GameMain.history!=null && GameMain.mainPlayer!=null; }
        }
        public static bool Item(int id) { return !Playing || GameMain.history.ItemUnlocked(id); }
        public static bool Known(int id) { return !Playing || GameMain.history.RecipeUnlocked(id); }
        public static int Have(int id) {
            if(!Playing) return 0;
            var p=GameMain.mainPlayer;
            return p.packageUtility!=null ? p.packageUtility.GetPackageItemCountIncludeHandItem(id) : p.package.GetItemCount(id);
        }
        public static int Limit { get { return Playing ? GameMain.history.blueprintLimit : 0; } }
        public static bool Fits(int n) { return Limit<0 || Limit>=n; }
        public static int Stage() {
            if(!Playing) return 1;
            var h=GameMain.history;
            if(h.RecipeUnlocked(75) || h.ultraPhotonUnlocked) return 7;
            if(h.RecipeUnlocked(102) || h.dysonSphereSystemUnlocked && h.RecipeUnlocked(55)) return 6;
            if(h.interstellarStationUnlocked || h.RecipeUnlocked(55)) return 5;
            if(h.intraplanetaryStationUnlocked || h.RecipeUnlocked(27)) return 4;
            if(h.RecipeUnlocked(18)) return 3;
            if(h.RecipeUnlocked(9) && (h.RecipeUnlocked(16) || h.ItemUnlocked(GameIds.OilExtractor))) return 2;
            return 1;
        }
        public static string Name(int id) {
            var p=LDB.items.Select(id);
            return p==null ? "#"+id : p.name;
        }
        public static string RecipeName(int id) {
            var p=LDB.recipes.Select(id);
            return p==null ? "#"+id : p.name;
        }
        public static string Alias(int id) {
            switch(id) {
                case GameIds.BlueMatrix:return "蓝糖 蓝块 蓝矩阵 蓝方块 lantang lt";
                case GameIds.RedMatrix:return "红糖 红块 红矩阵 红方块 hongtang ht";
                case GameIds.YellowMatrix:return "黄糖 黄块 黄矩阵 黄方块 huangtang ht";
                case GameIds.PurpleMatrix:return "紫糖 紫块 紫矩阵 紫方块 zitang zt";
                case GameIds.GreenMatrix:return "绿糖 绿块 绿矩阵 绿方块 lvtang lü tang";
                case GameIds.WhiteMatrix:return "白糖 白块 白矩阵 白方块 baitang bt";
                case GameIds.Turbine:return "绿马达 绿电机 绿色马达";
                case GameIds.Motor:return "黄马达 黄电机 马达";
                case GameIds.MagneticRing:return "蓝马达 蓝电机 超磁环";
                case GameIds.PLS:return "小塔 行星塔";
                case GameIds.ILS:return "大塔 星际塔";
                case GameIds.SmallRocket:return "小火箭";
                case GameIds.Deuterium:return "氘";
                case GameIds.StrangeMatter:return "奇异物质";
                case GameIds.SpaceWarper:return "翘曲";
                case GameIds.Processor:return "芯片 cpu";
                case GameIds.QuantumChip:return "量子芯片 绿芯片";
                case GameIds.BeltI:return "黄带";
                case GameIds.BeltII:return "绿带";
                case GameIds.BeltIII:return "蓝带";
                default:return "";
            }
        }
        public static bool Match(string text,string query) {
            if(String.IsNullOrWhiteSpace(query)) return true;
            foreach(var token in query.Trim().Split(new char[]{' ','　'},StringSplitOptions.RemoveEmptyEntries))
                if(text.IndexOf(token,StringComparison.OrdinalIgnoreCase)<0) return false;
            return true;
        }
        internal static FacilityProfile ReadFacilities(){
            var power=new Dictionary<int,double>();
            int local=50,stellar=100,ships=10;
            foreach(int id in Stock.Arms.Concat(new[]{GameIds.SprayCoater,GameIds.Piler,GameIds.Dispenser,GameIds.PLS,GameIds.ILS})){
                var item=LDB.items.Select(id);
                if(item==null||item.prefabDesc==null)continue;
                var d=item.prefabDesc;
                power[id]=Math.Max(d.idleEnergyPerTick,d.workEnergyPerTick)*60.0/1000000;
                if(id==GameIds.PLS)local=d.stationMaxDroneCount;
                if(id==GameIds.ILS){stellar=d.stationMaxDroneCount;ships=d.stationMaxShipCount;}
            }
            if(!Playing)return new FacilityProfile(warpDrive:true,ratings:power,
                localBays:local,stellarBays:stellar,shipBays:ships);
            var h=GameMain.history;
            return new FacilityProfile(h.logisticDroneSpeedModified,h.logisticDroneCarries,
                h.logisticShipSailSpeedModified,h.logisticShipWarpSpeedModified,h.logisticShipCarries,
                h.logisticShipWarpDrive,power,local,stellar,ships);
        }
        public static Planner CreatePlanner() {
            Planner c=new Planner { Known=Known, CanBuild=delegate(int i){return Playing ? Item(i) : false;}, Tier=4 };
            c.Bonus=Cargo.incTableMilli[4]; c.Acc=Cargo.accTableMilli[4]; c.Power=Cargo.powerTableRatio[4];
            foreach(var i in LDB.items.dataArray) {
                if(i==null || i.prefabDesc==null) continue;
                var d=i.prefabDesc;
                if(!d.isAssembler && !d.isLab) continue;
                int type=(int)(d.isLab ? ERecipeType.Research : d.assemblerRecipeType);
                double speed=(d.isLab ? d.labAssembleSpeed : d.assemblerSpeed)/10000.0;
                if(speed<=0) continue;
                if(!c.Machines.ContainsKey(type)) c.Machines[type]=new List<Machine>();
                c.Machines[type].Add(new Machine(i.ID,speed,d.workEnergyPerTick*60.0/1000000.0));
            }
            foreach(var pair in c.Machines) pair.Value.Sort((a,b)=>a.Speed.CompareTo(b.Speed));
            foreach(var r in LDB.recipes.dataArray.OrderBy(v=>v==null?0:v.ID)) {
                if(r==null || r.Items==null || r.Results==null || r.Results.Length==0 || r.ItemCounts==null || r.ResultCounts==null ||
                    !c.Machines.ContainsKey((int)r.Type)) continue;
                switch(r.Type) {
                    case ERecipeType.Smelt: case ERecipeType.Chemical: case ERecipeType.Refine: case ERecipeType.Particle:
                    case ERecipeType.Assemble: case ERecipeType.Research: break;
                    default: continue;
                }
                c.Add(new Formula{Id=r.ID,Type=(int)r.Type,Ticks=r.TimeSpend,In=r.Items,Qty=r.ItemCounts,Out=r.Results,Yield=r.ResultCounts,Productive=r.productive});
            }
            // Raw harvests, gas giant outputs, fractionation and ray reception are supply boundaries by default.
            for(int i=GameIds.Water;i<=GameIds.LastRawResource;i++) c.External.Add(i);
            c.External.UnionWith(new[]{GameIds.Hydrogen,GameIds.Deuterium,GameIds.Photon});
            return c;
        }
    }
}
