using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    internal enum SupplyPreset { Auto, Raw, Bus, Box, Planet, Interstellar, Belt }

    // Key stays stable while a row changes kind. A pair has two distinct keys.
    internal sealed class ProductionTarget {
        internal readonly int Key,Item;
        internal bool Inventory,Seconds;
        internal string Rate="90";
        internal int Shelf;
        // Session-only overrides restored from a legacy single-line blueprint.
        internal Dictionary<int,int> MachinePins=new Dictionary<int,int>();
        // How the line gets its materials, kept with the saved list.
        internal Dictionary<int,int> Ports=new Dictionary<int,int>();
        internal int Metres=NearMetres;
        internal bool Sender;
        // New lines keep their intermediates out of the towers. Lists from
        // before 0.4.7 say nothing about it and mean the opposite.
        internal bool Closed=true;
        internal const int NearMetres=30;
        internal bool Supplied {get{return !Inventory&&(Ports.Count>0||Metres!=NearMetres||Sender||Closed);}}
        internal void ClearPorts(){Ports=new Dictionary<int,int>();Metres=NearMetres;Sender=false;}
        internal ProductionTarget(int key,int item,int stack){
            Key=key;Item=item;Shelf=stack;
        }
        internal void SetShelf(int amount,int stack){
            if(amount<1||stack<1)throw new ArgumentOutOfRangeException();
            Shelf=checked((int)(((long)amount+stack-1)/stack*stack));
        }
    }

    internal sealed class WorkspaceTicket {
        internal readonly ProductionTarget Target;
        internal readonly int Settings,Generation,Context;
        internal WorkspaceTicket(ProductionWorkspace state){
            Target=state.Selected;Settings=state.SettingsVersion;
            Generation=state.Generation;Context=state.ContextVersion;
        }
    }

    internal sealed class ProductionWorkspace {
        // A chosen latitude needs one more number, and supply chosen for a
        // single line a few more. Without them the file stays readable for
        // older versions.
        const int Format=2,PlacedFormat=3,RangedFormat=4,SuppliedFormat=5,GridFormat=6,MaxRows=4096,MaxPorts=256;
        internal readonly HashSet<int> MissingRecipes=new HashSet<int>();
        internal readonly List<ProductionTarget> Targets=new List<ProductionTarget>();
        internal readonly Dictionary<int,int> Machines=new Dictionary<int,int>();
        internal ProductionTarget Selected {get;private set;}
        internal IEnumerable<ProductionTarget> Shelves {get{return Targets.Where(t=>t.Inventory);}}
        internal SupplyPreset Feed;
        internal int Arm,Belt,ShopGrid,Spray,Grade=3;
        internal bool Wide,Coat,OnlyPile;
        // Where the plans are to stand, a SiteRange code. Lists from before
        // 0.5.0 may hold a latitude zone counted from the equator, or
        // Anywhere, which leaves the place to the search for free ground.
        internal static readonly int Around=SiteRange.Code(0,29);
        internal int Site=Around;
        internal const int Anywhere=100;
        internal int SettingsVersion,Generation,ContextVersion;
        int sequence;
        internal void ChangeSettings(){SettingsVersion++;}
        internal void ChangeContext(){ContextVersion++;}
        internal WorkspaceTicket Begin(){Generation++;return new WorkspaceTicket(this);}
        internal bool Accepts(WorkspaceTicket t){
            return t!=null&&t.Target==Selected&&t.Generation==Generation&&
                t.Context==ContextVersion&&t.Settings==SettingsVersion;
        }
        internal void Select(ProductionTarget row){
            if(row!=null&&!Targets.Contains(row))throw new ArgumentException();
            if(Selected!=row){Selected=row;Generation++;}
        }
        internal ProductionTarget Find(int item,bool inventory){
            return Targets.FirstOrDefault(t=>t.Item==item&&t.Inventory==inventory);
        }
        internal ProductionTarget FocusOrAdd(int item,int stack){
            var row=Find(item,Selected!=null&&Selected.Inventory)??Targets.FirstOrDefault(t=>t.Item==item);
            if(row==null)return Add(item,stack);
            Select(row);return row;
        }
        internal ProductionTarget Add(int item,int stack,bool inventory=false){
            var row=Find(item,inventory);
            if(row==null){
                Require(item>0&&stack>0&&Targets.Count<MaxRows);
                row=new ProductionTarget(++sequence,item,stack){Inventory=inventory};
                Targets.Add(row);Generation++;
            }
            Select(row);return row;
        }
        internal bool SetKind(ProductionTarget row,bool inventory,bool supported){
            if(inventory&&!supported)return false;
            var other=Find(row.Item,inventory);
            if(other!=null&&other!=row){Select(other);return true;}
            Select(row);
            if(row.Inventory!=inventory){row.Inventory=inventory;Generation++;}
            return true;
        }
        // Only constrain the calculation being requested. Do not insert orders
        // or allocate the other blueprint's output to this one.
        internal HashSet<int> IndependentInputs(bool inventory,IEnumerable<int> inside,ISet<int> outside){
            var result=new HashSet<int>(inside);
            foreach(var row in Targets)
                if(row.Inventory!=inventory)result.Add(row.Item);
            result.ExceptWith(outside);
            if(inventory)result.ExceptWith(Shelves.Select(s=>s.Item));
            else if(Selected!=null)result.Remove(Selected.Item);
            return result;
        }
        internal void Remove(ProductionTarget row){
            int i=Targets.IndexOf(row);
            if(i<0)return;
            Targets.RemoveAt(i);Generation++;
            if(Selected==row)Select(Targets.Count==0?null:Targets[Math.Min(i,Targets.Count-1)]);
        }
        internal void ReplaceShelves(int[] items,Func<int,int> stack){
            var keep=new HashSet<int>(items);
            foreach(var row in Shelves.Where(t=>!keep.Contains(t.Item)).ToArray())Remove(row);
            foreach(int item in items)if(Find(item,true)==null)Add(item,stack(item),true);
            if(Selected==null||!Selected.Inventory)Select(Shelves.FirstOrDefault()??Selected);
        }
        internal static string Unsupported(SupplyPreset feed,bool inventory){
            if(inventory&&feed==SupplyPreset.Belt)return "按库存不支持强制纯带，请更换供料预设";
            if(!inventory&&feed==SupplyPreset.Bus)return "按产量不支持零件总线，请更换供料预设";
            return "";
        }

        internal static ProductionWorkspace Import(PlanSpec config,Func<int,int> stack,double defaultRate){
            if(config.Orders.Count==0||config.Factory&&(config.Refill||config.Orders.Count!=1))return null;
            var state=new ProductionWorkspace{Belt=config.BeltTier,Arm=config.ArmTier,ShopGrid=config.Factory?0:config.Grid,OnlyPile=config.OnlyPile,
                Spray=config.Spray,Grade=Math.Max(1,config.Grade),Coat=config.SelfSpray,
                Wide=!config.Factory&&config.Narrow,Site=SiteRange.Is(config.Zone)?config.Zone:config.Zone>0?config.Zone+1:Around};
            if(config.Dock>0)state.Feed=(SupplyPreset)(config.Dock+3);
            else if(!config.Factory)state.Feed=config.Mode==2?SupplyPreset.Box:(SupplyPreset)config.Feed;
            foreach(int id in config.Orders.Keys.OrderBy(x=>x)){
                var row=state.Add(id,stack(id),!config.Factory);
                double rate;int amount;
                if(!config.Rates.TryGetValue(id,out rate))rate=defaultRate;
                if(config.Factory){row.Rate=rate.ToString("0.###############",CultureInfo.InvariantCulture);row.Closed=config.Closed;}
                if(config.Limits.TryGetValue(id,out amount))row.SetShelf(amount,stack(id));
            }
            state.Select(state.Targets[0]);return state;
        }

        static void Require(bool valid){
            if(!valid)throw new InvalidDataException("工作区文件损坏或版本不兼容");
        }
        internal void Save(string path){
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            bool equipment=ShopGrid!=0||OnlyPile;
            bool supplied=equipment||Targets.Any(t=>t.Supplied);
            // The usual range is left out, so that older versions still read it.
            int site=Site==Around?0:Site;
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var w=new BinaryWriter(File.Create(temp))){
                    w.Write(0x574346);w.Write(equipment?GridFormat:supplied?SuppliedFormat:site>9?RangedFormat:site>0?PlacedFormat:Format);
                    w.Write((int)Feed);w.Write(Wide);w.Write(Belt);w.Write(Arm);
                    w.Write(Spray);w.Write(Grade);w.Write(Coat);
                    if(site>0||supplied)w.Write(site);
                    if(equipment){w.Write(ShopGrid);w.Write(OnlyPile);}
                    w.Write(Machines.Count);
                    foreach(var p in Machines.OrderBy(x=>x.Key)){w.Write(p.Key);w.Write(p.Value);}
                    // The page of the other kind has no row to select. Versions up
                    // to 0.4.9 only read a list that names one.
                    w.Write(Targets.Count);w.Write(Targets.Count==0?-1:Math.Max(0,Targets.IndexOf(Selected)));
                    foreach(var t in Targets){
                        w.Write(t.Item);w.Write(t.Inventory);w.Write(t.Shelf);
                        w.Write(t.Seconds);w.Write(t.Rate);
                        if(!supplied)continue;
                        w.Write(t.Closed);w.Write(t.Metres);w.Write(t.Sender);w.Write(t.Ports.Count);
                        foreach(var p in t.Ports.OrderBy(x=>x.Key)){w.Write(p.Key);w.Write(p.Value);}
                    }
                }
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal static ProductionWorkspace Load(string path,Func<int,int> stack){
            using(var r=new BinaryReader(File.OpenRead(path))){
                Require(r.BaseStream.Length<=1048576&&r.ReadInt32()==0x574346);
                int version=r.ReadInt32();
                Require(version==1||version==Format||version==PlacedFormat||version==RangedFormat||version==SuppliedFormat||version==GridFormat);
                var state=new ProductionWorkspace{Feed=(SupplyPreset)r.ReadInt32(),Wide=r.ReadBoolean(),
                    Belt=r.ReadInt32(),Arm=r.ReadInt32(),Spray=r.ReadInt32(),Grade=r.ReadInt32(),Coat=r.ReadBoolean()};
                Require(Enum.IsDefined(typeof(SupplyPreset),state.Feed)&&state.Belt>=0&&state.Belt<=3&&
                    state.Arm>=0&&state.Arm<=4&&state.Spray>=0&&state.Spray<=2&&state.Grade>=1&&state.Grade<=3);
                if(version==PlacedFormat)Require((state.Site=r.ReadInt32())>0&&state.Site<=9);
                if(version==RangedFormat)Require((state.Site=r.ReadInt32())==Anywhere||SiteRange.Is(state.Site));
                if(version>=SuppliedFormat)Require((state.Site=r.ReadInt32())>=0&&state.Site<=9||state.Site==Anywhere||SiteRange.Is(state.Site));
                if(state.Site==0)state.Site=Around;
                if(version==GridFormat){
                    Require((state.ShopGrid=r.ReadInt32())>=0&&state.ShopGrid<=3);
                    state.OnlyPile=r.ReadBoolean();Require(!state.OnlyPile||state.Arm==4);
                }
                int count=r.ReadInt32();Require(count>=0&&count<=4);
                for(int i=0;i<count;i++){
                    int kind=r.ReadInt32(),machine=r.ReadInt32();
                    Require(kind>=0&&kind<4&&machine>0&&!state.Machines.ContainsKey(kind));
                    state.Machines.Add(kind,machine);
                }
                count=r.ReadInt32();int index=r.ReadInt32();
                Require(count>=0&&count<=MaxRows&&(count==0?index==-1:index>=0&&index<count));
                var items=new HashSet<long>();
                ProductionTarget selected=null;
                for(int i=0;i<count;i++){
                    int id=r.ReadInt32();bool inventory=r.ReadBoolean();int amount=r.ReadInt32();
                    bool seconds=r.ReadBoolean();string rate=r.ReadString();
                    Require(id>0&&items.Add(2L*id+(version!=1&&inventory?1L:0L))&&amount>0&&rate.Length<=60);
                    bool closed=false,sender=false;int metres=ProductionTarget.NearMetres;
                    var ports=new Dictionary<int,int>();
                    if(version>=SuppliedFormat){
                        closed=r.ReadBoolean();metres=r.ReadInt32();sender=r.ReadBoolean();
                        int several=r.ReadInt32();
                        Require(metres>0&&metres<=650&&several>=0&&several<=MaxPorts);
                        for(int k=0;k<several;k++){
                            int material=r.ReadInt32(),kind=r.ReadInt32();
                            Require(material>0&&kind>0&&kind<=InletPolicy.MostKinds&&!ports.ContainsKey(material));
                            ports.Add(material,kind);
                        }
                    }
                    int step=stack(id);
                    if(step<=0){state.MissingRecipes.Add(id);continue;}
                    var t=state.Add(id,step,inventory);
                    t.SetShelf(amount,step);t.Seconds=seconds;t.Rate=rate;
                    t.Closed=closed||inventory&&version<SuppliedFormat;t.Metres=metres;t.Sender=sender;t.Ports=ports;
                    if(i==index)selected=t;
                }
                Require(r.BaseStream.Position==r.BaseStream.Length);
                state.Select(selected??state.Targets.FirstOrDefault());
                return state;
            }
        }
    }
}
