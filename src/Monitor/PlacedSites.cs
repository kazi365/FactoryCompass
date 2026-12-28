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
        bool siteReadFailed;
        IEnumerator<int> validatingSites;
        readonly HashSet<ShopSite> deferredSites=new HashSet<ShopSite>();
        IEnumerator<int> retryValidation;

        static long SiteKey(int planet,int id){return ((long)planet<<32)|(uint)id;}
        bool InWatchedPaste(){
            if(watching==null||!Here(siteSession)||GameMain.localPlanet!=watching.planet)return false;
            var c=GameMain.mainPlayer.controller;
            return c!=null&&c.actionBuild!=null&&c.actionBuild.blueprintMode==EBlueprintMode.Paste&&
                c.actionBuild.blueprintPasteTool!=null&&c.actionBuild.blueprintPasteTool.blueprint==watchedBlueprint;
        }
        void ChangedSites(){siteRevision++;}
        void OpenSiteSession(string source){
            if(siteSession!=null)StopWatchingBuild();
            siteSession=new WeakReference(GameMain.data);nextShop=0;
            PlanetFactory.onFactoryBuildEntity+=SiteComplete;
            PlanetFactory.onFactoryDismantleObject+=SiteRemoved;
            PlanetFactory.onFactoryKillObject+=SiteKilled;
            try{
                if(source==null)return;
                var loaded=ShopArchive.Load(source);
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
                yield return 0;
                if(!shops.ContainsKey(s.Id))continue;
                var f=FactoryLocations.Planet(s.Planet);
                foreach(int id in s.Members.Keys.ToArray()){
                    SiteMember m;
                    if(!s.Members.TryGetValue(id,out m))continue;
                    if(!m.Ready(f)){deferredSites.Add(s);break;}
                    long key=SiteKey(s.Planet,Math.Abs(id));
                    var index=id<0?queuedSites:builtSites;
                    if(!m.Matches(f))DropSiteMember(index,key);
                    yield return 0;
                }
                if(s.Members.Count==0)shops.Remove(s.Id);else s.Recalculate();
            }
            siteRevision++;
        }
        void RecheckDeferred(long deadline){
            if(retryValidation==null&&deferredSites.Count>0){
                retryValidation=ValidateSites(deferredSites.ToList()).GetEnumerator();
                deferredSites.Clear();
            }
            ScanBudget.Step(ref retryValidation,deadline);
        }
        void WatchPlacement(int[] products){
            StopWatchingPaste();EnsureSiteSession();
            handPlan=null;
            var build=GameMain.mainPlayer.controller.actionBuild;
            if(build.blueprintMode!=EBlueprintMode.Paste||build.blueprintPasteTool==null||build.blueprintPasteTool.blueprint==null)return;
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
        void EventError(Exception ex){
            // Even logging can be unavailable while the game is shutting down.
            try{LogSiteEvent(ex);}catch(Exception){}
        }
        void ObserveSite(int id,int change){
            try{ObservePrebuild(id,change);}catch(Exception ex){EventError(ex);}
        }
        void ObservePrebuild(int id,int change){
            if(change!=1||!InWatchedPaste()||id<=0||watching.prebuildPool==null||
                id>=Math.Min(watching.prebuildCursor,watching.prebuildPool.Length))return;
            NoteHandPart(id);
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
            try{TrackBuilt(f,entity,prebuild);CompleteMember(f,entity,prebuild);}catch(Exception ex){EventError(ex);}
        }
        void CompleteMember(PlanetFactory f,int entity,int prebuild){
            if(f==null||f.planet==null||entity<=0||!Here(siteSession))return;
            long key=SiteKey(f.planet.id,entity),before=SiteKey(f.planet.id,prebuild);
            DropSiteMember(builtSites,key);
            SiteMember m;
            if(!queuedSites.TryGetValue(before,out m))return;
            if(f.entityPool==null||entity>=Math.Min(f.entityCursor,f.entityPool.Length)||f.entityPool[entity].id!=entity||f.entityPool[entity].protoId!=m.Proto||
                (f.entityPool[entity].pos-m.Position).sqrMagnitude>=.01f){DropSiteMember(queuedSites,before);return;}
            queuedSites.Remove(before);
            if(m.Site!=null){
                m.Site.Members.Remove(m.Entity);m.Site.Members.Add(entity,m);ChangedSites();
            }
            m.Entity=entity;builtSites[key]=m;
        }
        void SiteRemoved(PlanetFactory f,int id){
            try{TrackRemoved(f,id);RemoveMember(f,id);}catch(Exception ex){EventError(ex);}
        }
        void SiteKilled(PlanetFactory f,int next,int old){
            try{TrackRemoved(f,old);RequeueMember(f,next,old);}catch(Exception ex){EventError(ex);}
        }
        void RemoveMember(PlanetFactory f,int id){
            if(f==null||f.planet==null||!Here(siteSession)||id==int.MinValue)return;
            DropSiteMember(id<0?queuedSites:builtSites,SiteKey(f.planet.id,Math.Abs(id)));
        }
        // PlanetFactory.KillEntityFinally leaves a prebuild where something was
        // destroyed. Once drones rebuild it, it is the same shelf as before.
        void RequeueMember(PlanetFactory f,int next,int old){
            SiteMember m=null;
            if(next>0&&old!=0&&old!=int.MinValue&&f!=null&&f.planet!=null&&Here(siteSession))
                (old<0?queuedSites:builtSites).TryGetValue(SiteKey(f.planet.id,Math.Abs(old)),out m);
            RemoveMember(f,old);
            if(m==null||f.prebuildPool==null||next>=Math.Min(f.prebuildCursor,f.prebuildPool.Length))return;
            var p=f.prebuildPool[next];long key=SiteKey(f.planet.id,next);
            DropSiteMember(queuedSites,key);
            if(p.id!=next||p.protoId!=m.Proto||(p.pos-m.Position).sqrMagnitude>=.01f)return;
            m.Entity=-next;m.Recipe=p.recipeId;queuedSites[key]=m;
            if(m.Site==null)return;
            m.Site.Members[-next]=m;shops[m.Site.Id]=m.Site;ChangedSites();
        }
        void NoteSource(FactoryPlace hit){
            SiteMember m;
            // Also shops this plugin did not place.
            if(shopParts.TryGetValue(SiteKey(hit.Planet,hit.Entity),out m)&&ShopsKnown&&m.Proto==hit.Proto&&
                (m.Position-hit.Position).sqrMagnitude<.01f)hit.Shop=true;
            if(!builtSites.TryGetValue(SiteKey(hit.Planet,hit.Entity),out m)||m.Proto!=hit.Proto||
                m.Recipe>0&&m.Recipe!=hit.Recipe||(m.Position-hit.Position).sqrMagnitude>=.01f)return;
            hit.Placed=true;hit.Shop|=m.Site!=null;
        }
        void StopWatchingPaste(){
            if(watching!=null)watching.onPrebuildChange-=ObserveSite;
            watching=null;watchedBlueprint=null;watchedShelves=null;pasteSites.Clear();pasteCursor=0;
        }
        void StopWatchingBuild(){
            StopWatchingPaste();
            if(siteSession==null)return;
            PlanetFactory.onFactoryBuildEntity-=SiteComplete;
            PlanetFactory.onFactoryDismantleObject-=SiteRemoved;
            PlanetFactory.onFactoryKillObject-=SiteKilled;
            if(validatingSites!=null)validatingSites.Dispose();
            if(retryValidation!=null)retryValidation.Dispose();
            retryValidation=null;deferredSites.Clear();
            validatingSites=null;siteSession=null;siteReadFailed=false;
            builtSites.Clear();queuedSites.Clear();shops.Clear();siteRevision++;
        }
    }
}
