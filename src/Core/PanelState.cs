using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        // Own one state per assistant instance. In particular a scheduled
        // calculation keeps the same lock and generation while the view changes.
        readonly LineState lineUi = new LineState();
        sealed class LineState {
            internal Dictionary<int,int> Ports=new Dictionary<int,int>();
            internal Dictionary<int,double> InletRates=new Dictionary<int,double>();
            internal int DeliveryMetres=30;
            internal bool SenderDispatch;
            internal Action UndoPorts;
            internal bool RecipeTreeMode,HighFirst,WideRoute,BeltOnly;
            internal readonly Dictionary<int,Formula> LastSources=new Dictionary<int,Formula>();
            internal int RouteTab,RouteScale=1,FocusItem;
            internal readonly HashSet<int> Folded=new HashSet<int>();
            internal int Product = GameIds.YellowMatrix;
            internal bool Seconds;
            internal int ProductFilter,StructureItem;
            internal bool PickStructure;
            internal readonly Stack<int> StructureTrail=new Stack<int>();
            internal Stock ActiveStock;
            internal bool FactoryMode;
            internal int LineBelt, LineArm, LineOutlet, LineRouting, LineGrid;
            internal double ExpandedTarget;
            internal int LineSpray, LineGrade = 3, LabCap, PlanVariant, CalcGrade = 3;
            internal Dictionary<int, int> LockedUnits = new Dictionary<int, int>(), LockedRecipes = new Dictionary<int, int>();
            internal PlanSpec LineSpec = new PlanSpec();
            internal BlueprintData Enlarged, Editing;
            internal int ZoomIndex, PickedIndex = -1, MaterialTrace;
            internal bool HeatMap, GridMap, WholeTrack;
            internal readonly Stack<Dictionary<int, int>> UndoLine = new Stack<Dictionary<int, int>>(), RedoLine = new Stack<Dictionary<int, int>>();
            internal ScrollRect EditorPan;
            internal Vector2 SavedPan = new Vector2(.5f, .5f);
            internal int CalcBelt, CalcArm, CalcOutlet, CalcRouting, CalcGrid;
            internal string CalcLocation = "";
            internal WeakReference CalcSession;
            internal int CurrentDesign;
            internal float RunAfter, NextPowerCheck;
            internal int LastPowerTech = -1;
            internal AutoPlan PreviewModel, PendingModel;
            internal AutoPlan.Result Displayed;
            internal readonly object PendingLock = new object();
            internal AutoPlan.Result PendingResult;
            internal int PendingDesign;
            // Set by the worker once the plan on screen can be compared.
            internal volatile bool AlternativesReady;
            internal string Invalid = "";
            internal bool Awaiting;
            internal bool ClosedLine = true;
            internal bool LikeHistory, ReverseLine, CoatFeed, Fractionate;
            internal PlanTab Tab;
            internal LogisticsDetail Detail;
            internal int StationMode, DockSide, DockStack, LoopRecipe, FormMode, SiteW, SiteH;
            internal readonly Dictionary<int, int> Trades = new Dictionary<int, int>();
        }

        // Basket and temporarily parked selections survive calculator previews.
        readonly MallState mallUi = new MallState();
        sealed class MallState {
            internal readonly Dictionary<int, int> Basket = new Dictionary<int, int>();
            internal int MallTier, MallMode, MallGroup, DraftPage;
            internal bool MallDirty = true, Transient;
            // A line from the calculator or library must never erase a hand-picked mall.
            internal Dictionary<int, int> Parked;
            internal bool ParkedExternal, ParkedRefill, ParkedBorrow;
            internal int ParkedGoal;
            internal Dictionary<int, int> ParkedShelf;
            internal Dictionary<int,double> ParkedRates;
            internal HashSet<int> ParkedBuy, ParkedConfirmed;
            internal string ParkedPlace;
            internal WeakReference ParkedSession;
            internal int ParkedMode, ParkedTier, ParkedFeed, MallFeed, ParkedShape, MallShape;
            internal int LineMachine, LineRecipe, LineProduct;
            internal string MallError = "";
            internal Draft Draft;
            internal bool ExternalSender, Refill = true;
            internal List<ChainSheets> Choices = new List<ChainSheets>();
            internal Dictionary<int, int> ShelfTargets = new Dictionary<int, int>();
            internal Dictionary<int,double> RateTargets = new Dictionary<int,double>();
            internal HashSet<int> Confirmed = new HashSet<int>();
            internal int EditingGoal;
        }

        readonly RecoveryState recoveryUi = new RecoveryState();
        sealed class RecoveryState {
            internal int Collectors = 2, KeepSlots = 1, SalvageBelt, SalvageArm;
            internal bool OwnPorts;
            internal readonly List<int> SalvageGoods = Enumerable.Range(GameIds.DarkFogMatrix, GameIds.FogDropCount).ToList();
        }

        // Sampling history belongs to diagnostics, never to planning snapshots.
        readonly DiagnosticsState diagnosticsUi = new DiagnosticsState();
        sealed class DiagnosticsState {
            internal MonitorTab Tab;
            internal FactoryScan Scan;
            internal float ScanTime;
            internal int DiagnosticTab;
            internal PlantBalance DiagnosticBalance;
            internal List<Report> WorldRows = new List<Report>();
            internal int WorldTab;
            internal float NextSample;
            internal readonly Dictionary<int, long> Baseline = new Dictionary<int, long>();
            internal string Basis = "";
            internal readonly List<Report> WatchList = new List<Report>();
        }

    }
}
