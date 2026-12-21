using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    // A pending member uses the game's negative prebuild ID. Only confirmed
    // entities participate in the footprint, stock and navigation.
    internal sealed class SiteMember {
        internal int Entity,Proto,Recipe,Shelf;
        internal Vector3 Position;
        internal ShopSite Site;
        internal bool Ready(PlanetFactory f){
            return f!=null&&f.planet!=null&&(Site==null||Site.Planet==f.planet.id)&&
                (Entity<0?f.prebuildPool!=null&&f.prebuildCursor>0:f.entityPool!=null&&f.entityCursor>0);
        }
        internal bool Matches(PlanetFactory f){
            if(f==null||f.planet==null||Site!=null&&f.planet.id!=Site.Planet)return false;
            if(Entity<0){
                int id=-Entity;
                if(f.prebuildPool==null||id<=0||id>=Math.Min(f.prebuildCursor,f.prebuildPool.Length))return false;
                var p=f.prebuildPool[id];
                return p.id==id&&p.protoId==Proto&&p.recipeId==Recipe&&(p.pos-Position).sqrMagnitude<.01f;
            }
            if(Entity==0||f.entityPool==null||Entity>=Math.Min(f.entityCursor,f.entityPool.Length))return false;
            var e=f.entityPool[Entity];
            return e.id==Entity&&e.protoId==Proto&&(e.pos-Position).sqrMagnitude<.01f;
        }
    }
    internal sealed class ShopSite {
        internal int Id,Planet;
        internal int[] Products;
        internal readonly Dictionary<int,SiteMember> Members=new Dictionary<int,SiteMember>();
        internal int Count;
        internal Vector3 Center;
        internal float Radius;
        internal void Recalculate(){
            Vector3 sum=Vector3.zero;float distance=0;Count=0;Radius=0;
            foreach(var m in Members.Values)if(m.Entity>0){
                sum+=m.Position;distance+=m.Position.magnitude;Count++;
            }
            Center=Count==0?Vector3.zero:sum.normalized*(distance/Count);
            foreach(var m in Members.Values)if(m.Entity>0)Radius=Math.Max(Radius,(m.Position-Center).magnitude);
        }
        internal bool HasProduct(int item){return Array.IndexOf(Products,item)>=0;}
        internal int ShelfFor(int[] parameters,int count){
            if(parameters==null||Math.Min(count,parameters.Length)<=10)return 0;
            return HasProduct(parameters[10])?parameters[10]:0;
        }
    }

    internal static class ShopArchive {
        internal static string Identity(long created,int seed,string name){
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,"{0}|{1}|{2}",created,seed,name??"");
        }
        static readonly string[] AutoSlots={GameSave.AutoSave0,GameSave.AutoSave1,GameSave.AutoSave2,GameSave.AutoSave3};
        static string OldSlot(string root,long created,int seed,string name,Func<string,string> hash){
            return Path.Combine(root,hash(Identity(created,seed,""))+"."+hash(Identity(created,seed,name))+".shops");
        }
        static string AutoSuffix(int index){return ".auto"+index+".shops";}
        static string FileKey(string name){
            // Windows keeps the directory entry's original spelling when
            // FileMode.Create overwrites a save using a different case.
            return Path.DirectorySeparatorChar=='\\'?(name??"").ToUpperInvariant():name;
        }
        internal static string Slot(string root,long created,int seed,string name,Func<string,string> hash){
            string world=hash(Identity(created,seed,""));
            if(name==GameSave.AutoSaveTmp)return Path.Combine(root,world+".auto.pending");
            int index=Array.IndexOf(AutoSlots,name);
            if(index>=0)return Path.Combine(root,world+AutoSuffix(index));
            return Path.Combine(root,world+".slot."+hash(Identity(created,seed,FileKey(name)))+".shops");
        }
        internal static void ReplaceSlot(string source,string target){
            if(File.Exists(target))File.Replace(source,target,null);
            else File.Move(source,target);
        }
        // Old archive names hash the complete (world,slot) tuple. While
        // playing another world we cannot identify those files. Keep the
        // last four committed rotations so their slot can be resolved later
        // without opening any game saves. '-' means a failed sidecar write.
        static string History(string root){
            string path=Path.Combine(root,"autosave.history");
            if(!File.Exists(path))return "";
            if(new FileInfo(path).Length>AutoSlots.Length)return "----";
            string value=File.ReadAllText(path);
            return value.All(c=>c=='+'||c=='-')?value:"----";
        }
        static void WriteHistory(string root,string history){
            string path=Path.Combine(root,"autosave.history");
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(temp,history,System.Text.Encoding.ASCII);
                ReplaceSlot(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        // GameSave.AutoSave moves its temporary save to slot zero and shifts
        // slots 0..2, even if a previous slot belongs to a different world.
        // Only rotate our own numbered sidecars after the game commits.
        internal static void Rotate(string root,long created,int seed,string staged){
            if(!Directory.Exists(root)&&staged==null)return;
            string history=History(root);
            bool available=File.Exists(staged);
            for(int i=AutoSlots.Length-1;i>=0;i--){
                string suffix=AutoSuffix(i);
                foreach(string path in Directory.GetFiles(root,"*"+suffix)){
                    string file=Path.GetFileName(path);
                    if(file.Length!=16+suffix.Length||!file.Take(16).All(Uri.IsHexDigit)||
                        !file.EndsWith(suffix,StringComparison.Ordinal))continue;
                    if(i==AutoSlots.Length-1)File.Delete(path);
                    else ReplaceSlot(path,Path.Combine(root,file.Substring(0,16)+AutoSuffix(i+1)));
                }
            }
            if(available)ReplaceSlot(staged,Slot(root,created,seed,AutoSlots[0],PlanSpec.Hash));
            string next=(available?"+":"-")+history.Substring(0,Math.Min(history.Length,AutoSlots.Length-1));
            if(next!=history)WriteHistory(root,next);
            if(staged!=null&&!available)throw new IOException("Missing staged shop snapshot");
        }
        internal static string Source(string root,long created,int seed,string name,Func<string,string> hash,
            string saves){
            string exact=Slot(root,created,seed,name,hash);
            if(File.Exists(exact)||!Directory.Exists(root))return exact;
            int index=Array.IndexOf(AutoSlots,name);
            string history=History(root);
            // Known gap, not an untracked legacy save. Starting with no
            // records still lets the next successful save record new shops.
            if(index>=0&&index<history.Length&&history[index]=='-')return exact;
            string oldName=index<0?name:index<history.Length?null:AutoSlots[index-history.Length];
            if(oldName!=null){
                string oldSlot=OldSlot(root,created,seed,oldName,hash);
                if(File.Exists(oldSlot))return oldSlot;
                string legacy=Path.Combine(root,hash(Identity(created,seed,oldName))+".shops");
                if(File.Exists(legacy))return legacy;
            }
            string prefix=hash(Identity(created,seed,""));
            var candidates=new List<string>(Directory.GetFiles(root,prefix+".*.shops"));
            // Retired legacy slots cannot supply a fallback after slot 3.
            for(int i=AutoSlots.Length-history.Length;i<AutoSlots.Length;i++)
                candidates.Remove(OldSlot(root,created,seed,AutoSlots[i],hash));
            // 57e534f stored only a hash of the full identity. Reconstruct
            // candidates from local slot names, always using this world's key.
            if(Directory.GetFiles(root,"*.shops").Any(p=>Path.GetFileNameWithoutExtension(p).IndexOf('.')<0)){
                var slots=new List<string>{""};
                if(Directory.Exists(saves))slots.AddRange(Directory.GetFiles(saves,"*.dsv").Select(Path.GetFileNameWithoutExtension));
                foreach(string slot in slots){
                    if(File.Exists(Slot(root,created,seed,slot,hash)))continue;
                    int position=Array.IndexOf(AutoSlots,slot);
                    if(position>=0&&position<history.Length)continue;
                    string prior=position<0?slot:AutoSlots[position-history.Length];
                    string old=Path.Combine(root,hash(Identity(created,seed,prior))+".shops");
                    if(File.Exists(old))candidates.Add(old);
                }
            }
            return candidates.OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(p=>p,StringComparer.Ordinal).FirstOrDefault()??exact;
        }
        const int Format=0x46435301;
        const int MaxSites=16384,MaxProducts=1024,MaxMembers=1000000;
        static void Require(bool ok){if(!ok)throw new InvalidDataException("超市站点记录不完整或格式不兼容");}
        internal static List<ShopSite> Load(string path){
            var sites=new List<ShopSite>();
            if(!File.Exists(path))return sites;
            var ids=new HashSet<int>();var entities=new HashSet<long>();
            using(var file=File.OpenRead(path))
            using(var reader=new BinaryReader(file)){
                Require(file.Length<=64L*1024*1024&&reader.ReadInt32()==Format);
                int count=reader.ReadInt32(),total=0;
                Require(count>=0&&count<=MaxSites);
                for(int i=0;i<count;i++){
                    var site=new ShopSite{Id=reader.ReadInt32(),Planet=reader.ReadInt32()};
                    Require(site.Id>0&&site.Id<int.MaxValue&&ids.Add(site.Id)&&site.Planet>0);
                    int n=reader.ReadInt32();Require(n>0&&n<=MaxProducts);
                    site.Products=new int[n];
                    for(int k=0;k<n;k++){site.Products[k]=reader.ReadInt32();Require(site.Products[k]>0);}
                    Require(site.Products.Distinct().Count()==n);
                    // Derived geometry is refreshed from surviving entities on load.
                    ReadPosition(reader);reader.ReadSingle();
                    int size=reader.ReadInt32();Require(size>0&&size<=MaxMembers-total);total+=size;
                    for(int k=0;k<size;k++){
                        var m=new SiteMember{Site=site,Entity=reader.ReadInt32(),Proto=reader.ReadInt32(),
                            Recipe=reader.ReadInt32(),Shelf=reader.ReadInt32(),Position=ReadPosition(reader)};
                        Require(m.Entity!=0&&m.Entity!=int.MinValue&&m.Proto>0&&
                            entities.Add(((long)site.Planet<<32)|(uint)m.Entity)&&
                            (m.Shelf==0||site.HasProduct(m.Shelf))&&m.Position.sqrMagnitude>=1&&m.Position.sqrMagnitude<float.MaxValue);
                        site.Members.Add(m.Entity,m);
                    }
                    site.Recalculate();sites.Add(site);
                }
                Require(file.Position==file.Length);
            }
            return sites;
        }
        static Vector3 ReadPosition(BinaryReader r){return new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());}
        static void WritePosition(BinaryWriter w,Vector3 v){w.Write(v.x);w.Write(v.y);w.Write(v.z);}
        internal static void Save(string path,IEnumerable<ShopSite> current){
            var list=current.Where(s=>s.Members.Count>0&&s.Products.Length>0).ToList();
            Require(list.Count<=MaxSites&&list.Sum(s=>(long)s.Members.Count)<=MaxMembers);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var stream=File.Create(temp))
                using(var w=new BinaryWriter(stream)){
                    w.Write(Format);w.Write(list.Count);
                    foreach(var s in list){
                        Require(s.Products.Length<=MaxProducts);
                        w.Write(s.Id);w.Write(s.Planet);w.Write(s.Products.Length);
                        foreach(int p in s.Products)w.Write(p);
                        s.Recalculate();WritePosition(w,s.Center);w.Write(s.Radius);
                        w.Write(s.Members.Count);
                        foreach(var m in s.Members.Values){
                            w.Write(m.Entity);w.Write(m.Proto);w.Write(m.Recipe);w.Write(m.Shelf);WritePosition(w,m.Position);
                        }
                    }
                }
                ReplaceSlot(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }

    // Every pool walker and the clustering pass yield bounded units of work.
    // All share one real-time quota per Update, including sparse pools.
    internal static class ScanBudget {
        internal static long Deadline(){
            return System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency/500;
        }
        internal static bool Step(ref IEnumerator<int> job,long limit){
            if(job==null)return true;
            while(System.Diagnostics.Stopwatch.GetTimestamp()<limit){
                if(job.MoveNext())continue;
                job.Dispose();job=null;return true;
            }
            return false;
        }
    }
}
