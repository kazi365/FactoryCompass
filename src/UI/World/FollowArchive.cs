using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FactoryCompass {
    // A card belongs to one exact save. Never consult the shop register's
    // fallback slot: two saves of a world can have different construction.
    public sealed partial class Assistant {
        static string FollowRoot {get{return Path.Combine(SiteRoot,"Construction");}}
        string followStage,pendingFollow;
        float retryFollow;
        long followLoaded;
        partial void ReadFollowTick(){
            pendingFollow=null;
            followLoaded=GameMain.gameTick;
            followStage=null;
        }
        partial void RotateFollow(bool success){
            var stage=followStage;followStage=null;
            if(!success)return;
            try{ShopArchive.Rotate(FollowRoot,registryCreated,registrySeed,stage);}
            catch(Exception ex){SiteError(ex);}
        }
        partial void SaveFollow(string name){
            bool auto=name==GameSave.AutoSaveTmp;
            if(auto)followStage=null;
            if(pendingFollow!=null&&loadedGame!=null&&loadedGame.Target==GameMain.data&&follow==null)return;
            try{
                var w=follow;
                bool active=w!=null&&w.Session!=null&&w.Session.Target==GameMain.data&&w.Watch.Parts.Count>0&&w.End<0;
                string path=ShopArchive.Slot(FollowRoot,registryCreated,registrySeed,name,PlanSpec.Hash);
                if(!active&&!File.Exists(path))return;
                Directory.CreateDirectory(FollowRoot);
                string temp=path+".writing";
                try{
                    using(var writer=new BinaryWriter(File.Create(temp))){
                        writer.Write(1);writer.Write(GameMain.gameTick);writer.Write(active);
                        if(active){
                            writer.Write(w.Watch.Factory.planet.id);
                            writer.Write(w.Name??"");writer.Write(w.Icon);writer.Write(w.Folded);
                            w.Watch.ExportCard(writer);
                        }
                    }
                    ShopArchive.ReplaceSlot(temp,path);
                    if(auto)followStage=path;
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }catch(Exception ex){SiteError(ex);}
        }
        partial void RestoreFollow(string name){
            if(follow!=null)EndFollow();
            pendingFollow=name;retryFollow=0;
            ResumeFollow();
        }
        void ResumeFollow(){
            if(pendingFollow==null||!World.Playing||Time.unscaledTime<retryFollow)return;
            string name=pendingFollow;pendingFollow=null;
            if(loadedGame==null||loadedGame.Target!=GameMain.data||follow!=null)return;
            retryFollow=Time.unscaledTime+1;
            try{
                string path=ShopArchive.Slot(FollowRoot,registryCreated,registrySeed,name,PlanSpec.Hash);
                if(!File.Exists(path))return;
                using(var reader=new BinaryReader(File.OpenRead(path))){
                    if(reader.BaseStream.Length>64*1024*1024||reader.ReadInt32()!=1||reader.ReadInt64()!=followLoaded||!reader.ReadBoolean())return;
                    var f=FactoryLocations.Planet(reader.ReadInt32());
                    if(f==null||f.planet==null){pendingFollow=name;return;}
                    var h=GameMain.history;
                    var w=new Following{Session=SessionRef(),Key=new object(),Name=reader.ReadString(),Icon=reader.ReadInt32(),Folded=reader.ReadBoolean(),
                        Watch=new SiteWatch(f,World.ReadFacilities(),h.logisticCourierSpeedModified,h.logisticCourierCarries)};
                    bool wait;
                    if(!w.Watch.ImportCard(reader,out wait)){if(wait)pendingFollow=name;return;}
                    if(reader.BaseStream.Position!=reader.BaseStream.Length)return;
                    InitFollow();follow=w;nextFollow=0;ReadFollow(true);
                }
            }catch(Exception ex){SiteError(ex);if(follow!=null)EndFollow();}
        }
    }

    internal sealed partial class SiteWatch {
        // Only the tracked parts and inlet descriptions are persisted. Power,
        // inventories, drone progress and cargo are read from this save.
        internal void ExportCard(BinaryWriter w){
            w.Write(State.Pages);w.Write(State.Placed);w.Write(State.Gap);
            w.Write(State.NeedsPower);w.Write(State.NeedsCarriers);
            w.Write(Parts.Count);
            foreach(int id in Parts){
                int proto,recipe=0;Vector3 p;
                if(id<0){
                    var part=Factory.prebuildPool[-id];proto=part.protoId;recipe=part.recipeId;p=part.pos;
                }else{
                    var part=Factory.entityPool[id];proto=part.protoId;p=part.pos;
                }
                w.Write(id);w.Write(proto);w.Write(recipe);w.Write(p.x);w.Write(p.y);w.Write(p.z);
            }
            w.Write(Towers.Count);
            foreach(var t in Towers){
                w.Write(t.At.Id);w.Write(t.Drones);w.Write(t.Ships);w.Write(t.Warpers);
                for(int k=0;k<5;k++){w.Write(t.Near[k]);w.Write(t.Far[k]);}
            }
            w.Write(Depots.Count);
            foreach(var d in Depots){w.Write(d.At.Id);w.Write(d.Item);w.Write(d.Bots);w.Write(d.Wants);}
            w.Write(Gates.Count);
            foreach(var g in Gates){w.Write(g.At.Id);w.Write(g.Item);w.Write(g.Slot);w.Write(g.Rate);w.Write(g.Batch);w.Write(g.Fed);}
            w.Write(Meter!=null);
            if(Meter==null)return;
            w.Write(repeats);w.Write(Meter.Recipes.Count);
            foreach(var item in Meter.Recipes){w.Write(item.Key);w.Write(item.Value);}
            w.Write(targets.Count);
            foreach(var item in targets){w.Write(item.Key);w.Write(item.Value);}
            w.Write(State.Met);w.Write(State.Product);w.Write(State.Rate);w.Write(State.Target);
            w.Write(State.Measured);w.Write(State.Stalled);w.Write(State.Waiting);
        }
        static int CardCount(BinaryReader reader,int max){
            int n=reader.ReadInt32();
            if(n<0||n>max)throw new InvalidDataException("Invalid construction count");
            return n;
        }
        Spot CardSpot(BinaryReader reader){
            int id=reader.ReadInt32();
            if(!Parts.Contains(id))throw new InvalidDataException("Unknown construction member");
            return SpotOf(id,id<0?Factory.prebuildPool[-id].pos:Factory.entityPool[id].pos);
        }
        internal bool ImportCard(BinaryReader r,out bool wait){
            wait=false;
            State.Pages=CardCount(r,1048576);State.Placed=CardCount(r,1048576);State.Gap=r.ReadDouble();
            State.NeedsPower=r.ReadBoolean();State.NeedsCarriers=r.ReadBoolean();
            int count=CardCount(r,1048576);
            if(count==0)return false;
            for(int i=0;i<count;i++){
                var m=new SiteMember{Entity=r.ReadInt32(),Proto=r.ReadInt32(),Recipe=r.ReadInt32(),
                    Position=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle())};
                if(!m.Ready(Factory)){wait=true;return false;}
                if(!m.Matches(Factory)||!Parts.Add(m.Entity))return false;
                if(m.Entity>0)fresh.Enqueue(m.Entity);
            }
            State.Parts=Parts.Count;
            for(int i=CardCount(r,count);i>0;i--){
                var tower=new Tower{At=CardSpot(r),Drones=CardCount(r,10000),Ships=CardCount(r,10000),Warpers=CardCount(r,100000)};
                for(int k=0;k<5;k++){tower.Near[k]=r.ReadInt32();tower.Far[k]=r.ReadInt32();}
                Towers.Add(tower);
            }
            for(int i=CardCount(r,count);i>0;i--)
                Depots.Add(new Depot{At=CardSpot(r),Item=r.ReadInt32(),Bots=CardCount(r,10000),Wants=r.ReadBoolean()});
            for(int i=CardCount(r,count*5);i>0;i--){
                var g=new Gate{At=CardSpot(r),Item=r.ReadInt32(),Slot=r.ReadInt32(),Rate=r.ReadDouble(),Batch=r.ReadBoolean(),Fed=r.ReadBoolean()};
                if(g.Slot< -2||g.Slot>4||g.Item<=0||LDB.items.Select(g.Item)==null)return false;
                if(g.Slot>=0&&!Towers.Exists(t=>t.At==g.At))return false;
                Gates.Add(g);
            }
            if(!r.ReadBoolean())return true;
            repeats=CardCount(r,1048576);
            var recipes=new Dictionary<int,int>();
            for(int i=CardCount(r,65536);i>0;i--)recipes.Add(r.ReadInt32(),CardCount(r,1048576));
            targets=new Dictionary<int,double>();
            for(int i=CardCount(r,65536);i>0;i--)targets.Add(r.ReadInt32(),r.ReadDouble());
            if(repeats==0||recipes.Count==0||targets.Count==0)return false;
            Meter=new Acceptance(Factory,Parts,recipes);Meter.Repeat(repeats,repeats);State.Measures=true;
            State.Met=r.ReadBoolean();State.Product=r.ReadInt32();State.Rate=r.ReadDouble();State.Target=r.ReadDouble();
            State.Measured=r.ReadBoolean();State.Stalled=r.ReadBoolean();State.Waiting=r.ReadInt32();
            RestoreReading();
            return true;
        }
    }
}
