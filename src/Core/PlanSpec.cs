using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FactoryCompass {
    // Two latitudes in whole degrees, kept in the number that otherwise holds
    // the index of a zone. They count north and south of the equator alike.
    internal static class SiteRange {
        const int Base=10000;
        internal static int Code(int low,int high){return Base+low*100+high;}
        internal static int Low(int code){return (code-Base)/100;}
        internal static int High(int code){return (code-Base)%100;}
        // What the player reads as the chosen place. A typed range keeps its own
        // numbers: the plan is drawn for the rows of one band in it, yet it may
        // stand anywhere between them. A small planet may have no room there.
        internal static string Title(int code,bool room,string zone){
            return room&&Is(code)?Low(code)+"–"+High(code)+"°":zone;
        }
        internal static bool Is(int code){return code>Base&&code<=Base+8990&&High(code)<=90&&Low(code)<High(code);}
    }
    // Immutable text snapshots carry intent independently of the generated buildings.
    // Only numbers and a layout key, never file paths, are accepted on import.
    internal sealed class PlanSpec {
        public bool Factory,Matrix,OnlyPile;
        public int BeltTier,ArmTier,Outlet,Routing,Grid;
        public int Spray,Grade=3,Variant,Height;
        public int Dock,DockSide,DockStack,LoopRecipe,RowSpan,SiteWidth,SiteHeight;
        // Index of the latitude zone the plan was made for. Zero is the equator.
        // A range typed by the player is stored as a SiteRange code.
        public int Zone;
        // Goods made on the sheet stay out of the towers.
        public bool Closed;
        public bool Cluster,Reverse,Narrow,SelfSpray,DockWarper,Fractionate;
        public Dictionary<int,int> Ports=new Dictionary<int,int>();
        public int DeliveryMetres=30;
        public bool SenderDispatch;
        public Dictionary<int,int> Trade=new Dictionary<int,int>();
        public Dictionary<int,int> Machines=new Dictionary<int,int>(),Recipes=new Dictionary<int,int>();
        public Dictionary<int,int> ShopRecipes=new Dictionary<int,int>();
        public int Tier,Mode,Shape,Feed,Goal;
        public bool External,UsePlanet,Refill;
        public string Choice="";
        public Dictionary<int,int> Orders=new Dictionary<int,int>(),Limits=new Dictionary<int,int>();
        public Dictionary<int,double> Rates=new Dictionary<int,double>();
        public HashSet<int> SprayRecipes;
        public bool KeepOrder,KeepLanes,MixedBelts,AirBridge;
        static string Show(Dictionary<int,double> items){
            return string.Join(",",items.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value.ToString("R",CultureInfo.InvariantCulture)).ToArray());
        }
        static Dictionary<int,double> RatePairs(string raw){
            var values=new Dictionary<int,double>();
            if(raw!="")foreach(var token in raw.Split(',')){
                var pair=token.Split('=');double n;
                if(pair.Length!=2||!double.TryParse(pair[1],NumberStyles.Float,CultureInfo.InvariantCulture,out n)||
                    !(n>=1e-6&&n<=10000))throw new InvalidDataException("每分钟目标超出范围");
                values.Add(Number(pair[0],1,65535),n);
            }
            return values;
        }
        public HashSet<int> Buy=new HashSet<int>(),Confirmed=new HashSet<int>();
        static string Show(Dictionary<int,int> items){
            return string.Join(",",items.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value).ToArray());
        }
        static string Show(IEnumerable<int> items){
            return string.Join(",",items.OrderBy(p=>p).Select(p=>p.ToString()).ToArray());
        }
        // A plan for a higher latitude wraps the usual text. Older versions
        // refuse it instead of drawing a plan that does not fit there.
        const string Placed="FC14|";
        // The same for a range of latitudes that the player typed.
        const string Ranged="FC15|";
        // Older versions would draw this one with intermediates in the towers.
        const string Sealed="FC16|";
        // Older versions know one kind of tower for single goods only.
        const string Towers="FC17|";
        // Older shops allow a lower grade on belt outputs when pile sorters are chosen.
        const string Piles="FC18|";
        public string Encode(){
            if(OnlyPile){
                CheckPiles();
                return Piles+Enclosed();
            }
            return Factory&&Ports.Values.Any(v=>v>3)?Towers+Enclosed():Enclosed();
        }
        void CheckPiles(){
            if(Factory||ArmTier!=4)throw new InvalidDataException("仅集装分拣器需要按库存规划并选集装等级");
        }
        string Enclosed(){return Closed&&Factory?Sealed+Sited():Sited();}
        string Sited(){
            if(SiteRange.Is(Zone))return Ranged+SiteRange.Low(Zone)+"-"+SiteRange.High(Zone)+"|"+Body();
            return Zone>0?Placed+Zone+"|"+Body():Body();
        }
        string Body(){
            bool v13=!Factory&&Ports.Count>0;
            if(v13)CheckShopPorts();
            bool v11=Factory&&Ports.Count>0||Matrix;
            if(Matrix&&(!Factory||Refill||Choice!="JB7"||Orders.Count!=1))throw new InvalidDataException("矩阵配置需要单页产线");
            if(v11&&(!Factory||ShopRecipes.Count>0))throw new InvalidDataException("产线接入与超市配方不能混用");
            bool v10=v13||v11||ShopRecipes.Count>0;
            bool v9=v10||AirBridge||SprayRecipes!=null||KeepOrder||KeepLanes||MixedBelts||Rates.Values.Any(v=>v!=Math.Truncate(v));
            bool v8=v9||DockStack>1||DockWarper||Fractionate||LoopRecipe>0;
            bool advanced=v8||Narrow||SelfSpray;
            bool layout=advanced||Dock>0||RowSpan>0||Cluster||Reverse||SiteWidth>0||SiteHeight>0;
            bool network=layout||Routing!=0||Grid!=0;
            bool ports=network||Outlet!=0;
            bool live=ports||BeltTier>0||ArmTier>0;
            bool extra=live||Factory||Variant!=0||Height!=0||Spray!=0||Recipes.Count>0||Machines.Count>0;
            string raw=string.Join("|",new[]{v13?"FC13":Matrix?"FC12":v11?"FC11":v10?"FC10":v9?"FC9":v8?"FC8":advanced?"FC7":layout?"FC6":network?"FC5":ports?"FC4":live?"FC3":extra?"FC2":"FC1",Tier.ToString(),Mode.ToString(),Shape.ToString(),Feed.ToString(),Goal.ToString(),
                External?"1":"0",UsePlanet?"1":"0",Refill?"1":"0",Choice,Show(Orders),Show(Limits),Show(Rates),Show(Buy),Show(Confirmed)});
            string encoded=!extra?raw:raw+"|"+(Factory?1:0)+"|"+Spray+"|"+Grade+"|"+Variant+"|"+Height+"|"+Show(Machines)+"|"+Show(Recipes)+(live?"|"+BeltTier+"|"+ArmTier:"")+(ports?"|"+Outlet:"")+(network?"|"+Routing+"|"+Grid:"")+(layout?"|"+Dock+"|"+RowSpan+"|"+SiteWidth+"|"+SiteHeight+"|"+(Cluster?1:0)+"|"+(Reverse?1:0)+"|"+Show(Trade.Where(k=>k.Value>0).ToDictionary(k=>k.Key,k=>k.Value))+"|"+DockSide:"")+(advanced?"|"+(Narrow?1:0)+"|"+(SelfSpray?1:0):"")+(v8?"|"+DockStack+"|"+(DockWarper?1:0)+"|"+(Fractionate?1:0)+"|"+LoopRecipe:"")+(v9?"|"+(SprayRecipes==null?"*":Show(SprayRecipes))+"|"+(KeepOrder?1:0)+"|"+(KeepLanes?1:0)+"|"+(MixedBelts?1:0)+"|"+(AirBridge?1:0):"");
            if(v13)return encoded+"|"+Show(ShopRecipes)+"|"+Show(Ports);
            if(v11)return encoded+"|"+Show(Ports)+"|"+DeliveryMetres+"|"+(SenderDispatch?1:0)+(Matrix?"|5":"");
            return v10?encoded+"|"+Show(ShopRecipes):encoded;
        }
        void CheckShopPorts(){
            if(Factory||Choice.Length!=3||!"PJS".Contains(Choice[0])||!"BD".Contains(Choice[1])||
                !"89".Contains(Choice[2])||Ports.Count==0||
                Ports.Any(p=>p.Key<1||p.Key>65535||Orders.ContainsKey(p.Key)||p.Value<1||p.Value>3))
                throw new InvalidDataException("超市逐项接入配置有误");
        }
        static int Number(string raw,int low,int high){
            int n;
            if(!int.TryParse(raw,out n)||n<low||n>high)throw new InvalidDataException("规划参数超出范围");
            return n;
        }
        static Dictionary<int,int> Pairs(string raw,int cap) {
            var result=new Dictionary<int,int>();
            if(raw!="")foreach(var token in raw.Split(',')){
                var pair=token.Split('=');
                if(pair.Length!=2)throw new InvalidDataException("规划明细不完整");
                result.Add(Number(pair[0],1,65535),Number(pair[1],1,cap));
            }
            return result;
        }
        static HashSet<int> Set(string raw){
            return new HashSet<int>(raw.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries).Select(t=>Number(t,1,65535)));
        }
        public static PlanSpec Parse(string raw){
            if(raw!=null&&raw.StartsWith(Piles,StringComparison.Ordinal)){
                var shop=Parse(raw.Substring(Piles.Length),3);
                shop.CheckPiles();shop.OnlyPile=true;return shop;
            }
            if(raw==null||!raw.StartsWith(Towers,StringComparison.Ordinal))return Parse(raw,3);
            var plan=Parse(raw.Substring(Towers.Length),5);
            if(!plan.Factory||!plan.Ports.Values.Any(v=>v>3))throw new InvalidDataException("无法识别这版规划配置");
            return plan;
        }
        static PlanSpec Parse(string raw,int kinds){
            if(string.IsNullOrEmpty(raw)||raw.Length>32768)throw new InvalidDataException("配置文件长度有误");
            if(raw.StartsWith(Sealed,StringComparison.Ordinal)){
                string rest=raw.Substring(Sealed.Length);
                if(rest.StartsWith(Sealed,StringComparison.Ordinal))throw new InvalidDataException("无法识别这版规划配置");
                var plan=Parse(rest,kinds);
                if(!plan.Factory)throw new InvalidDataException("无法识别这版规划配置");
                plan.Closed=true;return plan;
            }
            if(raw.StartsWith(Placed,StringComparison.Ordinal)){
                int end=raw.IndexOf('|',Placed.Length);
                if(end<0||string.CompareOrdinal(raw,end+1,Sealed,0,Sealed.Length)==0||string.CompareOrdinal(raw,end+1,Placed,0,Placed.Length)==0||string.CompareOrdinal(raw,end+1,Ranged,0,Ranged.Length)==0)throw new InvalidDataException("无法识别这版规划配置");
                int zone=Number(raw.Substring(Placed.Length,end-Placed.Length),1,9);
                var plan=Parse(raw.Substring(end+1),kinds);
                plan.Zone=zone;return plan;
            }
            if(raw.StartsWith(Ranged,StringComparison.Ordinal)){
                int end=raw.IndexOf('|',Ranged.Length);
                var ends=end<0?new string[0]:raw.Substring(Ranged.Length,end-Ranged.Length).Split('-');
                if(ends.Length!=2||raw.Substring(end+1).StartsWith(Sealed,StringComparison.Ordinal)||raw.Substring(end+1).StartsWith(Placed,StringComparison.Ordinal)||
                    raw.Substring(end+1).StartsWith(Ranged,StringComparison.Ordinal))throw new InvalidDataException("无法识别这版规划配置");
                int low=Number(ends[0],0,89),high=Number(ends[1],1,90);
                if(low>=high)throw new InvalidDataException("纬度范围有误");
                var plan=Parse(raw.Substring(end+1),kinds);
                plan.Zone=SiteRange.Code(low,high);return plan;
            }
            var t=raw.Split('|');
            bool v13=t.Length==48&&t[0]=="FC13";
            bool v12=t.Length==50&&t[0]=="FC12"&&t[49]=="5";
            bool v11=v12||t.Length==49&&t[0]=="FC11";
            bool v10=v13||v11||t.Length==47&&t[0]=="FC10";
            bool v9=v10||t.Length==46&&t[0]=="FC9";
            bool v8=v9||(t.Length==40||t.Length==41)&&t[0]=="FC8";
            bool advanced=v8||t.Length==37&&t[0]=="FC7";
            bool layout=advanced||t.Length==35&&t[0]=="FC6";
            bool network=layout||t.Length==27&&t[0]=="FC5";
            bool ports=network||t.Length==25&&t[0]=="FC4";
            bool live=ports||t.Length==24&&t[0]=="FC3";
            bool extended=live||t.Length==22&&t[0]=="FC2";
            if(!extended&&(t.Length!=15||t[0]!="FC1")||t[9].Length>LayoutLimits.Pages+2||t[9].Any(c=>"PJSDB0123456789".IndexOf(c)<0))
                throw new InvalidDataException("无法识别这版规划配置");
            var p=new PlanSpec{Tier=Number(t[1],0,4),Mode=Number(t[2],0,2),Shape=Number(t[3],0,3),Feed=Number(t[4],0,2),Goal=Number(t[5],0,2),
                External=Number(t[6],0,1)==1,UsePlanet=Number(t[7],0,1)==1,Refill=Number(t[8],0,1)==1,Choice=t[9],
                Orders=Pairs(t[10],160),Limits=Pairs(t[11],10000000),Rates=RatePairs(t[12]),Buy=Set(t[13]),Confirmed=Set(t[14])};
            if(extended){
                p.Factory=Number(t[15],0,1)==1;p.Spray=Number(t[16],0,2);p.Grade=Number(t[17],1,3);
                p.Variant=Number(t[18],0,39);p.Height=Number(t[19],0,64);
                p.Machines=Pairs(t[20],65535);p.Recipes=Pairs(t[21],65535);
                if(ports)p.Outlet=Number(t[24],network?0:1,3);
                if(network){p.Routing=Number(t[25],0,3);p.Grid=Number(t[26],0,3);}
                if(layout){
                    p.Dock=Number(t[27],0,2);p.RowSpan=Number(t[28],0,400);p.SiteWidth=Number(t[29],0,400);p.SiteHeight=Number(t[30],0,400);
                    p.Cluster=Number(t[31],0,1)!=0;p.Reverse=Number(t[32],0,1)!=0;p.Trade=Pairs(t[33],2);p.DockSide=Number(t[34],0,2);
                }
                if(advanced){p.Narrow=Number(t[35],0,1)!=0;p.SelfSpray=Number(t[36],0,1)!=0;}
                if(v8){p.DockStack=Number(t[37],0,4);p.DockWarper=Number(t[38],0,1)!=0;p.Fractionate=Number(t[39],0,1)!=0;if(t.Length>=41)p.LoopRecipe=Number(t[40],0,65535);}
                if(v9){
                    if(t[41]!="*")p.SprayRecipes=Set(t[41]);
                    p.KeepOrder=Number(t[42],0,1)!=0;p.KeepLanes=Number(t[43],0,1)!=0;p.MixedBelts=Number(t[44],0,1)!=0;p.AirBridge=Number(t[45],0,1)!=0;
                }
                if(v11){
                    if(v12){
                        if(p.Refill||p.Choice!="JB7"||p.Orders.Count!=1)throw new InvalidDataException("矩阵配置需要单页产线");
                        p.Matrix=true;
                    }
                    if(!p.Factory||!v12&&t[46].Length==0)throw new InvalidDataException("产线进料配置有误");
                    p.Ports=Pairs(t[46],kinds);
                    p.DeliveryMetres=Number(t[47],1,650);
                    p.SenderDispatch=Number(t[48],0,1)==1;
                }else if(v10){
                    if(p.Factory||p.Choice.Length!=3||!"89".Contains(p.Choice[2])||!v13&&t[46].Length==0)
                        throw new InvalidDataException("超市配方配置有误");
                    p.ShopRecipes=Pairs(t[46],65535);
                    if(v13){p.Ports=Pairs(t[47],3);p.CheckShopPorts();}
                }
                if(live){p.BeltTier=Number(t[22],0,3);p.ArmTier=Number(t[23],0,4);}
            }
            if(p.Orders.Count==0||p.Orders.Values.Sum()>160||!p.Factory&&p.Orders.Any(k=>k.Key<GameIds.FirstBuilding||k.Key>=GameIds.EndFactoryBuildings)||
                p.Limits.Keys.Concat(p.Rates.Keys).Any(k=>!p.Orders.ContainsKey(k)))throw new InvalidDataException("配置中的成品清单无效");
            return p;
        }
        public static string Hash(string text){
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").Substring(0,16);
        }
        public static void Save(string path,string text){
            if(File.Exists(path)){
                if(new FileInfo(path).Length>1048576||File.ReadAllText(path)!=text)throw new IOException("已有其他配置，保留原文件");
                return;
            }
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllText(temp,text);File.Move(temp,path);}
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
