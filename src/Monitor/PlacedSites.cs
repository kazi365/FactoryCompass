using System;
using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        sealed class Placement {
            internal int Proto,Recipe;
            internal Vector3 Position;
            internal bool Shop;
        }
        // An order, a paste preview and a completed building are different
        // things. Only promote records via the game's actual build callback.
        readonly Dictionary<long,Placement> builtSites=new Dictionary<long,Placement>();
        readonly Dictionary<long,Placement> queuedSites=new Dictionary<long,Placement>();
        WeakReference siteSession;
        PlanetFactory watching;
        BlueprintData watchedBlueprint;
        bool pendingShop,watchedShop;

        static long SiteKey(int planet,int id){return ((long)planet<<32)|(uint)id;}
        bool InWatchedPaste(){
            if(watching==null||!Here(siteSession)||GameMain.localPlanet!=watching.planet)return false;
            var c=GameMain.mainPlayer.controller;
            return c!=null&&c.actionBuild!=null&&c.actionBuild.blueprintMode==EBlueprintMode.Paste&&
                c.actionBuild.blueprintPasteTool!=null&&c.actionBuild.blueprintPasteTool.blueprint==watchedBlueprint;
        }
        void WatchPlacement(bool shop){
            StopWatchingPaste();
            var build=GameMain.mainPlayer.controller.actionBuild;
            if(build.blueprintMode!=EBlueprintMode.Paste||build.blueprintPasteTool.blueprint==null)return;
            if(!Here(siteSession))StopWatchingBuild();
            if(siteSession==null){
                siteSession=SessionRef();
                PlanetFactory.onFactoryBuildEntity+=SiteComplete;
                PlanetFactory.onFactoryDismantleObject+=SiteRemoved;
                PlanetFactory.onFactoryKillObject+=SiteKilled;
            }
            watching=GameMain.localPlanet.factory;watchedShop=shop;
            // OpenBlueprintPasteMode clones the source.
            watchedBlueprint=build.blueprintPasteTool.blueprint;
            watching.onPrebuildChange+=ObserveSite;
        }
        void ObserveSite(int id,int change){
            if(change!=1||!InWatchedPaste()||id<=0||id>=watching.prebuildCursor)return;
            var p=watching.prebuildPool[id];
            long key=SiteKey(watching.planet.id,id);
            queuedSites.Remove(key);
            if(p.id!=id||p.protoId<=0)return;
            var proto=LDB.items.Select(p.protoId);
            if(proto==null||proto.prefabDesc==null)return;
            var d=proto.prefabDesc;
            if(p.recipeId<=0&&!d.isStorage&&!d.isTank&&!d.isStation&&!d.isFractionator)return;
            queuedSites[key]=new Placement{Proto=p.protoId,Recipe=p.recipeId,Shop=watchedShop,Position=p.pos};
        }
        void SiteComplete(PlanetFactory f,int entity,int prebuild){
            if(f==null||f.planet==null||entity<=0||!Here(siteSession))return;
            long key=SiteKey(f.planet.id,entity),before=SiteKey(f.planet.id,prebuild);
            builtSites.Remove(key);
            Placement p;
            if(!queuedSites.TryGetValue(before,out p))return;
            queuedSites.Remove(before);
            if(entity>=f.entityCursor)return;
            var e=f.entityPool[entity];
            if(e.id==entity&&e.protoId==p.Proto&&(e.pos-p.Position).sqrMagnitude<.01f)builtSites[key]=p;
        }
        void SiteRemoved(PlanetFactory f,int id){
            if(f==null||f.planet==null||!Here(siteSession))return;
            if(id<0)queuedSites.Remove(SiteKey(f.planet.id,-id));
            else builtSites.Remove(SiteKey(f.planet.id,id));
        }
        void SiteKilled(PlanetFactory f,int next,int old){SiteRemoved(f,old);}
        void NoteSource(FactoryPlace hit){
            Placement p;
            if(!builtSites.TryGetValue(SiteKey(hit.Planet,hit.Entity),out p)||p.Proto!=hit.Proto||
                p.Recipe>0&&p.Recipe!=hit.Recipe||(p.Position-hit.Position).sqrMagnitude>=.01f)return;
            hit.Placed=true;hit.Shop=p.Shop;
        }
        void StopWatchingPaste(){
            if(watching!=null)watching.onPrebuildChange-=ObserveSite;
            watching=null;watchedBlueprint=null;
        }
        void StopWatchingBuild(){
            StopWatchingPaste();
            if(siteSession==null)return;
            PlanetFactory.onFactoryBuildEntity-=SiteComplete;
            PlanetFactory.onFactoryDismantleObject-=SiteRemoved;
            PlanetFactory.onFactoryKillObject-=SiteKilled;
            siteSession=null;builtSites.Clear();queuedSites.Clear();
        }
    }
}
