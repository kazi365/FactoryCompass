using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace FactoryCompass {
    internal sealed class ShopEntry {
        internal ShopSite Site;
        internal ShopCard Card;
        internal string Name,Usual;
        internal long Key {get{return ((long)Site.Planet<<32)|(uint)Site.Id;}}
        // Shelves with a box. What was torn down is no longer in production.
        internal IEnumerable<ShelfStock> Stocked {get{return Card.Shelves.Where(s=>s.Boxes.Count>0);}}
        internal ShelfStock Shelf(int item){return Stocked.FirstOrDefault(s=>s.Item==item);}
        // The same shop in a later scan. A box that comes or goes can change
        // the id of a shop that is not registered.
        internal static int Find(IList<ShopEntry> shops,ShopEntry old){
            for(int i=0;i<shops.Count;i++)if(shops[i].Key==old.Key)return i;
            for(int i=0;i<shops.Count;i++)if(shops[i].Site.Planet==old.Site.Planet&&
                shops[i].Site.Members.Keys.Any(id=>id>0&&old.Site.Members.ContainsKey(id)))return i;
            return -1;
        }
    }

    // Names belong to a place, not to an id: ids change when a shop is
    // rebuilt. One small text file for each world, beside the register.
    internal sealed class ShopNames {
        internal const int Longest=16;
        sealed class Tag {
            internal int Planet;
            internal Vector3 At;
            internal string Name;
        }
        readonly string path;
        readonly List<Tag> tags=new List<Tag>();
        internal ShopNames(string file){
            path=file;
            if(!File.Exists(file))return;
            foreach(string line in File.ReadAllLines(file,Encoding.UTF8)){
                var t=line.Split(new[]{'|'},5);int planet;float x,y,z;
                if(t.Length==5&&int.TryParse(t[0],NumberStyles.Integer,CultureInfo.InvariantCulture,out planet)&&
                    Read(t[1],out x)&&Read(t[2],out y)&&Read(t[3],out z)&&Clean(t[4])!="")
                    tags.Add(new Tag{Planet=planet,At=new Vector3(x,y,z),Name=Clean(t[4])});
            }
        }
        static bool Read(string s,out float v){
            return float.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&!float.IsNaN(v)&&!float.IsInfinity(v);
        }
        internal static string Clean(string name){
            name=new string((name??"").Where(c=>!char.IsControl(c)).ToArray()).Trim();
            return name.Length>Longest?name.Substring(0,Longest).Trim():name;
        }
        static ShopEntry Owner(Tag tag,IEnumerable<ShopEntry> shops){
            ShopEntry best=null;float least=ShopViews.Near*ShopViews.Near;
            foreach(var e in shops)if(e.Site.Planet==tag.Planet)foreach(var p in e.Card.Facilities){
                float d=(p.Position-tag.At).sqrMagnitude;
                if(d<=least){least=d;best=e;}
            }
            return best;
        }
        internal void Apply(IList<ShopEntry> shops){
            foreach(var tag in tags){
                var e=Owner(tag,shops);
                if(e!=null)e.Name=tag.Name;
            }
        }
        internal void Rename(ShopEntry old,string name,IList<ShopEntry> shops){
            int row=ShopEntry.Find(shops,old);
            if(row<0)throw new InvalidOperationException("这座超市已经不在了");
            var shop=shops[row];
            var next=tags.Where(t=>Owner(t,shops)!=shop).ToList();
            name=Clean(name);
            if(name!=""){
                var at=shop.Card.Facilities.OrderBy(p=>(p.Position-shop.Card.Center.Position).sqrMagnitude).First();
                next.Add(new Tag{Planet=shop.Site.Planet,At=at.Position,Name=name});
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllLines(temp,next.Select(t=>string.Format(CultureInfo.InvariantCulture,"{0}|{1:R}|{2:R}|{3:R}|{4}",
                    t.Planet,t.At.x,t.At.y,t.At.z,t.Name)).ToArray(),new UTF8Encoding(false));
                ShopArchive.ReplaceSlot(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
            tags.Clear();tags.AddRange(next);
            shop.Name=old.Name=name!=""?name:shop.Usual;
        }
    }

    public sealed partial class Assistant {
        ShopEntry[] shopIndex=new ShopEntry[0];
        readonly Dictionary<long,SiteMember> shopParts=new Dictionary<long,SiteMember>();
        WeakReference indexSession;
        int indexVersion,indexedRevision=-1;
        ShopNames shopNames;
        string indexSummary="";

        bool ShopsKnown {get{return indexSession!=null&&Here(indexSession);}}
        void ForgetShops(){
            shopIndex=new ShopEntry[0];shopParts.Clear();indexSession=null;shopNames=null;indexSummary="";indexedRevision=-1;indexVersion++;
        }
        static string DefaultName(string world,int number,int count){
            return world+"超市"+(count<2?"":" "+number);
        }
        // Every planet with a factory, also those the player is not on.
        IEnumerable<int> ReadShops(){
            var data=GameMain.data;int revision=siteRevision;
            var entries=new List<ShopEntry>();
            int max=data==null||data.factories==null?0:Math.Min(data.factoryCount,data.factories.Length);
            for(int i=0;i<max;i++){
                yield return 0;
                var f=data.factories[i];
                if(f==null||f.planet==null)continue;
                var found=new List<FoundShelf>();
                foreach(var step in ShopFinder.Scan(f,found))yield return step;
                int planet=f.planet.id;
                var views=new List<ShopSite>();
                foreach(var step in ShopViews.Build(planet,shops.Values.Where(s=>s.Planet==planet).ToArray(),found,views))yield return step;
                var here=new List<ShopEntry>();
                foreach(var view in views){
                    var card=new ShopCard();
                    foreach(var step in card.Read(view,f))yield return step;
                    if(card.Center!=null)here.Add(new ShopEntry{Site=view,Card=card});
                }
                // Oldest first, so that a new shop does not renumber the others.
                here=here.OrderBy(e=>e.Card.Facilities.Min(p=>p.Entity)).ToList();
                for(int n=0;n<here.Count;n++)here[n].Name=here[n].Usual=DefaultName(here[n].Card.Center.WorldName,n+1,here.Count);
                entries.AddRange(here);
            }
            var summary=new StringBuilder();
            foreach(var e in entries){
                yield return 0;
                summary.Append(e.Key);
                foreach(var s in e.Stocked)summary.Append(s.Amount>0?'+':'-').Append(s.Item);
            }
            // From here on in one step, or a name typed meanwhile would be lost.
            if(shopNames==null){
                try{shopNames=new ShopNames(Path.Combine(SiteRoot,PlanSpec.Hash(ShopArchive.Identity(registryCreated,registrySeed,""))+".names"));}
                catch(Exception ex){SiteError(ex);}
            }
            if(shopNames!=null)shopNames.Apply(entries);
            foreach(var e in entries)summary.Append(e.Name);
            indexSummary=summary.ToString();
            shopIndex=entries.ToArray();shopParts.Clear();
            foreach(var e in shopIndex)foreach(var p in e.Site.Members.Values)if(p.Entity>0)shopParts[SiteKey(e.Site.Planet,p.Entity)]=p;
            indexSession=new WeakReference(data);indexedRevision=revision;indexVersion++;
        }
        // Shops that keep this item, those on the planet first, then the fullest.
        IEnumerable<ShopEntry> ShopsWith(int item,int local){
            return (ShopsKnown?shopIndex:new ShopEntry[0]).Where(e=>e.Shelf(item)!=null)
                .OrderBy(e=>e.Site.Planet!=local).ThenByDescending(e=>e.Shelf(item).Amount).ThenBy(e=>e.Key);
        }
        long ShopStock(int item,int planet){
            return ShopsWith(item,planet).Where(e=>e.Site.Planet==planet).Sum(e=>e.Shelf(item).Amount);
        }
        // Where to fetch goods from: a shelf that has enough, or else the
        // nearest one. Goods somebody asked for stay where they are.
        static FactoryPlace BestStock(IEnumerable<FactoryPlace> hits,int need,Vector3 player){
            return hits.Where(p=>p.Stock&&p.Kind!=PlaceKind.Demand).OrderBy(p=>!p.Shop).ThenBy(p=>p.Kind).ThenBy(p=>p.Amount<need)
                .ThenBy(p=>(p.Position-player).sqrMagnitude).ThenBy(p=>p.Entity).FirstOrDefault();
        }
    }
}
