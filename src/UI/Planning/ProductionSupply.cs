using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        IEnumerator<int> samplingSupply;
        PlantBalance workspaceBalance;
        Dictionary<int,LocalFeed> sampledFeeds;
        PlanetFactory sampledFactory;
        float sampledAt;
        bool pendingShop;
        Action<string> deferredShopFailure;
        void InvalidateWorkspaceSupply(){
            if(samplingSupply!=null)samplingSupply.Dispose();
            samplingSupply=null;workspaceBalance=null;sampledFeeds=null;sampledFactory=null;
        }
        void RefreshProduction(){
            InvalidateWorkspaceSupply();
            if(page==Page.Calc)PlanAfresh();
            else{
                if(shopKey!=null)shopShelf.Drop(shopKey);
                ComputePlan(true);
            }
        }
        static PlanetFactory SupplyFactory(){
            return World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.factory:null;
        }
        IEnumerable<int> SampleSupply(PlanetFactory factory){
            var balance=new PlantBalance();
            var feeds=new Dictionary<int,LocalFeed>();
            foreach(int progress in SamplePlanet(balance))yield return progress;
            if(factory!=null&&factory.factorySystem!=null)
                foreach(int progress in SampleFeeds(factory,balance,Stats(factory),feeds))yield return progress;
            sampledFeeds=feeds;workspaceBalance=balance;sampledAt=Time.unscaledTime;
        }
        bool SupplyReady(){
            var factory=SupplyFactory();
            if(sampledFactory!=factory||sampledFeeds!=null&&Time.unscaledTime-sampledAt>15)InvalidateWorkspaceSupply();
            if(sampledFeeds!=null)return true;
            sampledFactory=factory;
            if(samplingSupply==null)samplingSupply=SampleSupply(factory).GetEnumerator();
            return false;
        }
        void SupplyTick(long deadline){
            if(!visible||samplingSupply==null)return;
            if(sampledFactory!=SupplyFactory())InvalidateWorkspaceSupply();
            if(!ScanBudget.Step(ref samplingSupply,deadline))return;
            if(!pendingShop||!AtWorkspace||!MallGoals||!workspace.Accepts(shopTicket))return;
            var restore=deferredShopFailure;
            ComputePlan();
            if(restore==null)return;
            if(shopSearch!=null)shopSearch.Rejected=restore;
            else if(pendingShop)deferredShopFailure=restore;
            else if(shopResult==null)restore(planIssue);
        }
        void AcceptLineSupply(){
            ClearSupplyTrial();
            desk.Local=sampledFeeds;desk.Online=sampledFactory!=null&&sampledFactory.factorySystem!=null;
            desk.TimeLabel=DateTime.Now.ToString("HH:mm:ss");
        }
        HashSet<int> LineInputs(double rate){
            if(!AtWorkspace)return desk.Inside;
            var inside=workspace.IndependentInputs(false,desk.Inside,planner.External);
            if(workspace.Feed!=SupplyPreset.Raw)return inside;
            foreach(int item in planner.Calculate(lineUi.Product,rate).Steps.Keys)
                if(item!=lineUi.Product&&!planner.External.Contains(item))inside.Add(item);
            return inside;
        }
        void BoxPreset(Stock stock,double rate){
            var ports=planner.Calculate(lineUi.Product,rate).Supply.Keys.ToDictionary(id=>id,id=>(int)InletKind.Box);
            foreach(var p in lineUi.Ports)ports[p.Key]=p.Value;
            stock.Inlets=new InletPolicy(ports,lineUi.DeliveryMetres);
            stock.ExternalSender=lineUi.SenderDispatch;
        }
    }
}
