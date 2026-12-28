using System;
using System.IO;

namespace FactoryCompass {
    public sealed partial class Assistant {
        static Assistant siteOwner;
        partial void ReadFollowTick();
        partial void SaveFollow(string name);
        partial void RotateFollow(bool success);
        partial void RestoreFollow(string name);
        WeakReference loadedGame;
        string loadedSlot,stagedAuto;
        long registryCreated;
        int registrySeed;

        void SiteError(Exception ex){
            try{SiteWarning("Shop sites: "+ex.GetType().Name+" - "+ex.Message);}
            catch(Exception){} // Logging can already be unavailable during shutdown.
        }
        void TraceSlot(string message){
            try{SiteInfo("Shop sites: "+message);}
            catch(Exception ex){SiteError(ex);}
        }
        static string SlotName(string name){
            return GameSave.AllowRecursive?CommonUtils.ValidPathedFileName(name):CommonUtils.ValidFileName(name);
        }
        // Postfixes observe only successful calls. Never replace the return value,
        // even if the plugin folder or the BepInEx logger is unavailable.
        static void AfterGameLoad(string __0,bool __result){
            var owner=siteOwner;
            try{
                if(!__result||ReferenceEquals(owner,null))return;
                owner.StopWatchingBuild();
                owner.stagedAuto=null;
                owner.ReadFollowTick();
                owner.loadedGame=new WeakReference(GameMain.data);
                owner.loadedSlot=SlotName(__0);
                owner.TraceSlot("loaded saveName="+owner.loadedSlot);
            }catch(Exception ex){if(!ReferenceEquals(owner,null))owner.SiteError(ex);}
        }
        static void AfterGameSave(string __0,bool __result){
            var owner=siteOwner;
            try{
                if(!__result||ReferenceEquals(owner,null))return;
                owner.SaveSiteSnapshot(SlotName(__0));
            }catch(Exception ex){if(!ReferenceEquals(owner,null))owner.SiteError(ex);}
        }
        static void AfterAutoSave(bool __result){
            var owner=siteOwner;
            try{
                if(ReferenceEquals(owner,null))return;
                string stage=owner.stagedAuto;owner.stagedAuto=null;
                // The game has already shifted all four slots, even if our
                // sidecar write failed. Do not leave yesterday's 0 in place.
                owner.RotateFollow(__result);
                if(!__result)return;
                ShopArchive.Rotate(SiteRoot,owner.registryCreated,owner.registrySeed,stage);
                if(stage!=null)owner.TraceSlot("autosave committed saveName="+GameSave.AutoSave0);
                else owner.SiteWarning("Shop sites: autosave rotated without snapshot saveName="+GameSave.AutoSave0);
            }catch(Exception ex){if(!ReferenceEquals(owner,null))owner.SiteError(ex);}
        }

        // LoadCurrentGame runs before the scene is ready. Bind its argument to
        // this GameData, then install the index before the first build or save.
        void EnsureSiteSession(){
            var data=GameMain.data;
            if(data==null||data.gameDesc==null)return;
            var d=data.gameDesc;
            if(siteSession!=null&&siteSession.Target==data&&registryCreated==d.creationTime.Ticks&&registrySeed==d.galaxySeed)return;
            registryCreated=d.creationTime.Ticks;registrySeed=d.galaxySeed;
            string name=loadedGame!=null&&loadedGame.Target==data?loadedSlot:null;
            if(name==null){OpenSiteSession(null);return;} // New game. No previous slot to inherit.
            try{
                string path=ShopArchive.Slot(SiteRoot,registryCreated,registrySeed,name,PlanSpec.Hash);
                string source=ShopArchive.Source(SiteRoot,registryCreated,registrySeed,name,PlanSpec.Hash);
                OpenSiteSession(source);
                RestoreFollow(name);
                if(!siteReadFailed)TraceSlot("restored saveName="+name+" source="+
                    (!File.Exists(source)?"empty":source==path?"exact":"fallback")+" sites="+shops.Count);
            }catch(Exception ex){
                OpenSiteSession(null);siteReadFailed=true;SiteError(ex);
            }
        }
        void SaveSiteSnapshot(string name){
            bool auto=name==GameSave.AutoSaveTmp;
            if(auto)stagedAuto=null;
            EnsureSiteSession();
            if(GameMain.data==null||siteSession==null||siteSession.Target!=GameMain.data||siteReadFailed){
                SiteWarning("Shop sites: skipped snapshot saveName="+name+" (no readable session)");
                return;
            }
            // An empty snapshot is meaningful. It prevents fallback from undoing
            // the last deliberate removal. Never merge an older slot into it.
            string path=ShopArchive.Slot(SiteRoot,registryCreated,registrySeed,name,PlanSpec.Hash);
            SaveFollow(name);
            ShopArchive.Save(path,shops.Values);
            if(auto)stagedAuto=path;
            TraceSlot("saved saveName="+name+" sites="+shops.Count);
        }
    }
}
