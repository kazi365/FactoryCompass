using System;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        string registryName;
        long registryCreated;
        int registrySeed;
        static int SiteFrame {get{return Time.frameCount;}}
        void SiteError(Exception ex){
            Logger.LogWarning("Shop location file: "+ex.Message);
            if(visible)Alert("站点文件不可用，暂只保留本次读档的记录。");
        }
        void EnsureSiteSession(){
            if(!World.Playing||GameMain.data==null||GameMain.data.gameDesc==null)return;
            string name=GameMain.gameName??"";
            var d=GameMain.data.gameDesc;
            if(siteSession!=null&&(registryCreated!=d.creationTime.Ticks||registrySeed!=d.galaxySeed))StopWatchingBuild();
            if(siteSession!=null&&Here(siteSession)&&registryName==name)return;
            registryName=name;registryCreated=d.creationTime.Ticks;registrySeed=d.galaxySeed;
            string id=PlanSpec.Hash(ShopArchive.Identity(registryCreated,registrySeed,name));
            OpenSiteSession(Path.Combine(Paths.ConfigPath,"FactoryCompass",id+".shops"));
        }
        void WatchSavedShop(Entry e){
            if(!HasSpec(e))return;
            try{
                string path=ConfigOf(e);
                if(new FileInfo(path).Length>32768)return;
                var spec=PlanSpec.Parse(File.ReadAllText(path));
                if(!spec.Factory&&spec.Refill&&spec.Orders.Count>0)WatchPlacement(spec.Orders.Keys.ToArray());
            }catch(Exception ex){Logger.LogWarning("Could not identify shop order: "+ex.Message);}
        }
        // A drag can create multiple complete copies during one frame.
        // The native preview array is ordered by copy, then building. Advance
        // a cursor through that array instead of searching it for each event.
        int PasteCopy(PrebuildData data,ref int cursor){
            var tool=GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool;
            int count=watchedBlueprint.buildings==null?0:watchedBlueprint.buildings.Length;
            if(count==0||tool.bpPool==null||tool.bpCursor<=count)return 0;
            int end=Math.Min(tool.bpCursor,tool.bpPool.Length);
            while(cursor<end){
                int index=cursor++;
                var bp=tool.bpPool[index];
                if(bp!=null&&bp.item!=null&&bp.item.ID==data.protoId&&(bp.lpos-data.pos).sqrMagnitude<.01f)
                    return index/count;
            }
            return Math.Max(0,end-1)/count;
        }
        void SiteTick(long deadline){
            if(siteSession!=null&&!Here(siteSession))StopWatchingBuild();
            if(!World.Playing)return;
            EnsureSiteSession();
            if(watching!=null&&!InWatchedPaste())StopWatchingPaste();
            if(!ScanBudget.Step(ref validatingSites,deadline))return;
            if(sitesChanged&&!siteReadFailed&&Time.unscaledTime>=nextSiteWrite){
                nextSiteWrite=Time.unscaledTime+1.2f;FlushSites();
            }
        }
    }
}
