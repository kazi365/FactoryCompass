using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        readonly Dictionary<long,SiteMember> builtSites=new Dictionary<long,SiteMember>();
        readonly Dictionary<long,SiteMember> queuedSites=new Dictionary<long,SiteMember>();
        readonly Dictionary<int,ShopSite> shops=new Dictionary<int,ShopSite>();
        readonly Dictionary<int,ShopSite> pasteSites=new Dictionary<int,ShopSite>();
        WeakReference siteSession;
        PlanetFactory watching;
        BlueprintData watchedBlueprint;
        int[] pendingShelves,watchedShelves;
        int nextShop,placementFrame=-1,pasteCursor,siteRevision;
        bool sitesChanged,siteReadFailed;
        string sitePath;
        IEnumerator<int> validatingSites;
        float nextSiteWrite;

        static long SiteKey(int planet,int id){return ((long)planet<<32)|(uint)id;}
        bool InWatchedPaste(){
            if(watching==null||!Here(siteSession)||GameMain.localPlanet!=watching.planet)return false;
            var c=GameMain.mainPlayer.controller;
            return c!=null&&c.actionBuild!=null&&c.actionBuild.blueprintMode==EBlueprintMode.Paste&&
                c.actionBuild.blueprintPasteTool!=null&&c.actionBuild.blueprintPasteTool.blueprint==watchedBlueprint;
        }
        void ChangedSites(){sitesChanged=true;siteRevision++;}
        void FlushSites(){
            if(!sitesChanged||siteReadFailed||string.IsNullOrEmpty(sitePath))return;
            try{ShopArchive.Save(sitePath,shops.Values);sitesChanged=false;}
            catch(Exception ex){SiteError(ex);siteReadFailed=true;}
        }
        void OpenSiteSession(string path){
            if(siteSession!=null&&!Here(siteSession))StopWatchingBuild();
            if(siteSession!=null){
                // Save As keeps the same live factory. Fork the registry and leave
                // the previous save's file in place.
                if(path!=sitePath){sitePath=path;siteReadFailed=false;ChangedSites();}
                return;
            }
            siteSession=SessionRef();sitePath=path;nextShop=0;nextSiteWrite=0;
            PlanetFactory.onFactoryBuildEntity+=SiteComplete;
            PlanetFactory.onFactoryDismantleObject+=SiteRemoved;
            PlanetFactory.onFactoryKillObject+=SiteKilled;
            try{
                var loaded=ShopArchive.Load(path);
                // Install the event index before validation starts. Drones can
                // finish queued construction while a large save is being read.
                foreach(var s in loaded){
                    shops.Add(s.Id,s);nextShop=Math.Max(nextShop,s.Id);
                    foreach(var m in s.Members.Values){
                        var index=m.Entity<0?queuedSites:builtSites;
                        index.Add(SiteKey(s.Planet,Math.Abs(m.Entity)),m);
                    }
                }
                if(loaded.Count>0)validatingSites=ValidateSites(loaded).GetEnumerator();
            }catch(Exception ex){siteReadFailed=true;SiteError(ex);}
        }
        IEnumerable<int> ValidateSites(List<ShopSite> loaded){
            foreach(var s in loaded){
                var f=FactoryLocations.Planet(s.Planet);
                foreach(int id in s.Members.Keys.ToArray()){
                    SiteMember m;
                    if(!s.Members.TryGetValue(id,out m))continue;
                    long key=SiteKey(s.Planet,Math.Abs(id));
                    var index=id<0?queuedSites:builtSites;
                    if(!m.Matches(f))DropSiteMember(index,key);
                    yield return 0;
                }
                if(s.Members.Count==0)shops.Remove(s.Id);else s.Recalculate();
            }
            siteRevision++;
        }
        void WatchPlacement(int[] products){
            StopWatchingPaste();EnsureSiteSession();
            var build=GameMain.mainPlayer.controller.actionBuild;
            if(build.blueprintMode!=EBlueprintMode.Paste||build.blueprintPasteTool.blueprint==null)return;
            watching=GameMain.localPlanet.factory;
            watchedShelves=products==null?null:products.Where(i=>i>0).Distinct().OrderBy(i=>i).ToArray();
            watchedBlueprint=build.blueprintPasteTool.blueprint;
            watching.onPrebuildChange+=ObserveSite;
        }
        ShopSite PasteSite(PrebuildData data){
            if(watchedShelves==null||watchedShelves.Length==0)return null;
            int frame=SiteFrame;
            if(frame!=placementFrame){pasteSites.Clear();pasteCursor=0;placementFrame=frame;}
            int copy=PasteCopy(data,ref pasteCursor);
            ShopSite s;
            if(!pasteSites.TryGetValue(copy,out s)){
                s=new ShopSite{Id=++nextShop,Planet=watching.planet.id,Products=watchedShelves};
                pasteSites.Add(copy,s);
            }
            shops[s.Id]=s;
            return s;
        }
        void ObserveSite(int id,int change){
            if(change!=1||!InWatchedPaste()||id<=0||id>=watching.prebuildCursor)return;
            var p=watching.prebuildPool[id];
            long key=SiteKey(watching.planet.id,id);
            DropSiteMember(queuedSites,key);
            if(p.id!=id||p.protoId<=0)return;
            var proto=LDB.items.Select(p.protoId);
            if(proto==null||proto.prefabDesc==null)return;
            var d=proto.prefabDesc;
            if(p.recipeId<=0&&!d.isStorage&&!d.isTank&&!d.isStation&&!d.isFractionator)return;
            var member=new SiteMember{Entity=-id,Proto=p.protoId,Recipe=p.recipeId,Position=p.pos,Site=PasteSite(p)};
            queuedSites[key]=member;
            if(member.Site==null)return;
            if(d.isStorage)member.Shelf=member.Site.ShelfFor(p.parameters,p.paramCount);
            member.Site.Members[-id]=member;ChangedSites();
        }
        void DropSiteMember(Dictionary<long,SiteMember> index,long key){
            SiteMember m;
            if(!index.TryGetValue(key,out m))return;
            index.Remove(key);
            if(m.Site==null)return;
            m.Site.Members.Remove(m.Entity);
            if(m.Site.Members.Count==0)shops.Remove(m.Site.Id);
            ChangedSites();
        }
        void SiteComplete(PlanetFactory f,int entity,int prebuild){
            if(f==null||f.planet==null||entity<=0||!Here(siteSession))return;
            long key=SiteKey(f.planet.id,entity),before=SiteKey(f.planet.id,prebuild);
            DropSiteMember(builtSites,key);
            SiteMember m;
            if(!queuedSites.TryGetValue(before,out m))return;
            if(entity>=f.entityCursor||f.entityPool[entity].id!=entity||f.entityPool[entity].protoId!=m.Proto||
                (f.entityPool[entity].pos-m.Position).sqrMagnitude>=.01f){DropSiteMember(queuedSites,before);return;}
            queuedSites.Remove(before);
            if(m.Site!=null){
                m.Site.Members.Remove(m.Entity);m.Site.Members.Add(entity,m);ChangedSites();
            }
            m.Entity=entity;builtSites[key]=m;
        }
        void SiteRemoved(PlanetFactory f,int id){
            if(f==null||f.planet==null||!Here(siteSession))return;
            DropSiteMember(id<0?queuedSites:builtSites,SiteKey(f.planet.id,Math.Abs(id)));
        }
        void SiteKilled(PlanetFactory f,int next,int old){SiteRemoved(f,old);}
        void NoteSource(FactoryPlace hit){
            SiteMember m;
            if(!builtSites.TryGetValue(SiteKey(hit.Planet,hit.Entity),out m)||m.Proto!=hit.Proto||
                m.Recipe>0&&m.Recipe!=hit.Recipe||(m.Position-hit.Position).sqrMagnitude>=.01f)return;
            hit.Placed=true;hit.Shop=m.Site!=null;
        }
        void StopWatchingPaste(){
            if(watching!=null)watching.onPrebuildChange-=ObserveSite;
            watching=null;watchedBlueprint=null;watchedShelves=null;pasteSites.Clear();pasteCursor=0;
        }
        void StopWatchingBuild(){
            StopWatchingPaste();
            if(siteSession==null)return;
            FlushSites();
            PlanetFactory.onFactoryBuildEntity-=SiteComplete;
            PlanetFactory.onFactoryDismantleObject-=SiteRemoved;
            PlanetFactory.onFactoryKillObject-=SiteKilled;
            if(validatingSites!=null)validatingSites.Dispose();
            validatingSites=null;siteSession=null;sitePath=null;siteReadFailed=sitesChanged=false;
            builtSites.Clear();queuedSites.Clear();shops.Clear();siteRevision++;
        }
    }
}
