using System;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        static string SiteRoot {get{return Path.Combine(Paths.ConfigPath,"FactoryCompass");}}
        void SiteInfo(string message){Logger.LogInfo(message);}
        void SiteWarning(string message){Logger.LogWarning(message);}
        float nextSiteCheck;
        static int SiteFrame {get{return Time.frameCount;}}
        void LogSiteEvent(Exception ex){Logger.LogWarning("Shop build event: "+ex);}
        void WatchSavedShop(Entry e){
            var shelves=SavedShelves(e);
            if(shelves!=null)WatchPlacement(shelves);
        }
        int[] SavedShelves(Entry e){
            if(!HasSpec(e))return null;
            try{
                string path=ConfigOf(e);
                if(new FileInfo(path).Length>32768)return null;
                var spec=PlanSpec.Parse(File.ReadAllText(path));
                if(!spec.Factory&&spec.Refill&&spec.Orders.Count>0)return spec.Orders.Keys.ToArray();
            }catch(Exception ex){Logger.LogWarning("Could not identify shop order: "+ex.Message);}
            return null;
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
            if(siteSession!=null&&(GameMain.data==null||siteSession.Target!=GameMain.data))StopWatchingBuild();
            if(!World.Playing)return;
            EnsureSiteSession();
            if(watching!=null&&!InWatchedPaste())StopWatchingPaste();
            if(!ScanBudget.Step(ref validatingSites,deadline))return;
            if(retryValidation!=null||Time.unscaledTime>=nextSiteCheck){
                RecheckDeferred(deadline);nextSiteCheck=Time.unscaledTime+3;
            }
        }
    }
}
