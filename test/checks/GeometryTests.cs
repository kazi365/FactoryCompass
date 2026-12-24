using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

namespace FactoryCompass
{
    internal sealed partial class Layout
    {
        // A hit may reuse only the ordered cell sequence, never the caller's list.
        internal static void CheckBoardReuse()
        {
            using (var run = new PatchBoard.Session())
            {
                Func<int, List<int>> route = mode => {
                    var board = new PatchBoard(9, 7, mode == 3);
                    int a = board.At(1, 3), b = board.At(7, 3);
                    board.Reserve(a); board.Reserve(b);
                    if (mode == 1) board.Roof(board.At(4, 3));
                    if (mode == 2) board.Reserve(board.At(4, 3));
                    if (mode == 4)
                        for (int y = 0; y < 7; y++) board.Reserve(board.At(4, y), true);
                    var gap = board.Join(a, b);
                    board.Connect();
                    return gap.Cells;
                };
                var first = route(0);
                var original = first.ToArray();
                first.Clear();
                if (original.Length != 5 || !original.SequenceEqual(route(0)) || run.Hits != 1)
                    throw new Exception("board replay changed the route");
                using (BeginRouting()) route(0);
                route(0);
                route(1);
                if (original.SequenceEqual(route(2)) || run.Hits != 2)
                    throw new Exception("session or occupancy mismatch");
                route(3);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    try { route(4); throw new Exception("blocked board accepted"); }
                    catch (InvalidOperationException e) { if (e.Message != "工序带口不通") throw; }
                }
                if (run.Hits != 3) throw new Exception("board rejection replay");
            }
            Console.WriteLine("PASS board replay, nested session, both masks, disconnected terminals");
        }
    }
}

public static partial class ChainTests
{
    static void RejectGeometry(BlueprintData original, Action<BlueprintData> damage, string reason)
    {
        var bad = RoundTrip(original);
        damage(bad);
        bool rejected = false;
        try { Layout.Validate(bad); }
        catch (InvalidDataException) { rejected = true; }
        A(rejected, reason);
    }

    static void SpareBelt(BlueprintData page, float x, float y, float z)
    {
        var extra = new BlueprintBuilding {
            index = page.buildings.Length, itemId = GameIds.BeltIII,
            localOffset_x = x, localOffset_y = y, localOffset_z = z
        };
        page.buildings = page.buildings.Concat(new[] {extra}).ToArray();
    }

    public static void RecheckGeometry(string folder)
    {
        int count = 0;
        foreach (string file in Directory.GetFiles(folder, "*.txt").OrderBy(path => path))
        {
            var page = new BlueprintData();
            try
            {
                A(page.FromBase64String(File.ReadAllText(file)) == BlueprintDataIOError.OK, "blueprint import");
                Layout.ValidatePowerClearance(RoundTrip(page));
                ++count;
            }
            catch (Exception error)
            {
                throw new InvalidDataException(Path.GetFileName(file) + " " + error.Message, error);
            }
        }
        A(count != 0, "empty blueprint directory");
        Console.WriteLine("{0} geometry and round trips OK in {1}", count, Path.GetFileName(folder));
    }

    static void ProjectedPortChecks()
    {
        foreach(bool outlet in new[]{false,true})
        for(int dir=0;dir<4;dir++){
            int dx=new[]{0,1,0,-1}[dir],dy=new[]{1,0,-1,0}[dir];
            var tip=new BlueprintBuilding{index=0,itemId=GameIds.BeltI,localOffset_x=4,localOffset_y=4,
                parameters=new[]{GameIds.IronOre,60},yaw=90*((dir+(outlet?0:2))%4)};
            var inside=new BlueprintBuilding{index=1,itemId=GameIds.BeltI,localOffset_x=4-dx,localOffset_y=4-dy};
            if(outlet)inside.outputObj=tip;else tip.outputObj=inside;
            var page=new BlueprintData{dragBoxSize_x=9,dragBoxSize_y=9,buildings=new[]{tip,inside}};
            A(Layout.AccessibleEnds(page),"clear interior approach");
            var gap=Layout.Approaches(page);
            A(gap.Ports==1 && gap.Interior==1 && gap.Cells==4,"interior lead distance");
            tip.localOffset_x+=4*dx;tip.localOffset_y+=4*dy;
            var edge=Layout.Approaches(page);
            A(edge.Fits(gap) && !gap.Fits(edge) && edge.Cells==0,"preserve edge access");
            tip.localOffset_x=tip.localOffset_y=4;
            SpareBelt(page,4+dx*2-dy,4+dy*2+dx,1);
            SpareBelt(page,4+dx*2+dy*.5f,4+dy*2-dx*.5f,1);
            page.buildings[2].outputObj=page.buildings[3];
            A(!Layout.AccessibleEnds(page),"stretched overpass on approach");
            page.buildings=new[]{tip,inside,new BlueprintBuilding{index=2,itemId=GameIds.TeslaTower,
                localOffset_x=4+3*dx,localOffset_y=4+3*dy}};
            A(!Layout.AccessibleEnds(page),"pole on approach");
        }
    }

    static void OpenEndChecks()
    {
        foreach (bool outlet in new[] {false, true})
        foreach (int obstacle in new[] {0, 1, 2})
        {
            bool crossed = obstacle != 0;
            var line = new[] {0f, 0f, .5f, 1f, 1f, .5f, 0f, 0f}.Select((z,i) => new BlueprintBuilding {
                itemId = GameIds.BeltI, index = i, localOffset_x = i, localOffset_z = z, localOffset_z2 = z
            }).ToList();
            for (int i = 1; i < line.Count; ++i) line[i - 1].outputObj = line[i];
            line[outlet ? line.Count - 1 : 0].parameters = new[] {1103, 180};
            if (obstacle == 2)
                line.Add(new BlueprintBuilding {index = 8, itemId = GameIds.Splitter, modelIndex = Layout.FlatSplit, localOffset_x = 3, localOffset_y = 1});
            if (obstacle == 1)
            {
                // The crossing falls between two nodes of a stretched belt.
                var end = new BlueprintBuilding {index = 9, itemId = GameIds.BeltI, localOffset_x = 3, localOffset_y = .5f};
                line.Add(new BlueprintBuilding {index = 8, itemId = GameIds.BeltI, localOffset_x = 3, localOffset_y = -1, outputObj = end});
                line.Add(end);
            }
            var page = new BlueprintData {buildings = line.ToArray()};
            A(Layout.GroundOpenEnds(page) == (crossed ? 0 : 4), "lower only an empty approach");
            A(crossed ? line[3].localOffset_z == 1 && line[4].localOffset_z2 == 1 :
                line.All(b => b.localOffset_z == 0 && b.localOffset_z2 == 0), "preserve crossing clearance");
            A(Layout.GroundOpenEnds(page) == 0, "grounding is idempotent");
        }
    }

    // The compact pass may move a machine and its belt together, but cannot
    // change its sockets, filter, arm travel distance or material demand.
    static IEnumerable<string> ArmSignatures(BlueprintData bp)
    {
        return bp.buildings.Where(a => Stock.Arms.Contains(a.itemId)).Select(a =>
            a.itemId + "/" + a.filterId + "/" + ArmTransport.Span(a) + "/" +
            a.inputObj.itemId + "/" + a.inputObj.recipeId + "/" + a.inputFromSlot + "/" +
            a.outputObj.itemId + "/" + a.outputObj.recipeId + "/" + a.outputToSlot + "/" +
            Math.Round(a.localOffset_x2 - a.localOffset_x, 3) + "/" + Math.Round(a.localOffset_y2 - a.localOffset_y, 3));
    }

    static void CompactGridChecks(Planner planner, Stock basic)
    {
        var early = basic.Fresh();
        early.Tier = early.BeltTier = early.ArmTier = early.Grid = 1;
        early.InGame = true;
        early.Bag = id => id == GameIds.BeltI ? 2 : 1000;
        var reverse = early.Fresh();
        reverse.Reverse = true;
        var fast = early.Fresh();
        fast.BeltTier = fast.ArmTier = 3;
        var local = fast.Fresh();
        local.Dock = 1;
        var remote = fast.Fresh();
        remote.Dock = 2;
        remote.Reverse = true;

        int improved = 0, refined = 0;
        Action<Stock,int,int,bool> compare = (stock,product,rate,integrated) => {
            var name = "compact " + product + " dock " + stock.Dock;
            var plan = Build(planner, stock, Basket(product), rate, null,
                integrated ? new int[0] : planner.Get(product).In);
            var before = ChainSheets.One(plan, stock);
            var after = ChainSheets.One(plan, stock, true);
            var original = before.Layouts.Pages.Single();
            var page = RoundTrip(after.Layouts.Pages.Single());
            Layout.ValidatePowerClearance(page);
            GridCheck(page);
            A(TransportGraph(page, after).SetEquals(TransportGraph(original, before)), name + " supplies");
            A(ArmSignatures(original).SequenceEqual(ArmSignatures(page)), name + " connections");
            A(after.NetInlets.OrderBy(p => p.Key).SequenceEqual(before.NetInlets.OrderBy(p => p.Key)), name + " rates");
            A(after.Docks == before.Docks && after.Reversed == stock.Reverse, name + " placement");
            foreach (var port in after.Discharge.Concat(after.SideOutlets))
                A(page.buildings[port.Key].parameters[0] == port.Value, name + " outlet index");
            var bill = page.buildings.GroupBy(b => (int)b.itemId).ToDictionary(g => g.Key, g => g.Count());
            A(bill.All(p => after.BillCount(p.Key) == p.Value) && after.Layouts.Bill.Values.Sum() == page.buildings.Length,
                name + " physical bill");
            A(after.Missing == bill.Sum(p => Math.Max(0, p.Value - stock.Bag(p.Key))), name + " inventory");
            // The power grid is regenerated and can grow on a short row. Compare the transport graph directly.
            A(Stock.Belts.All(id => after.BillCount(id) <= before.BillCount(id)), name + " extra belt");
            before.Trial = before.ForecastLine(plan, stock);
            int forecasts = 0;
            var model=new AutoPlan{Product=product,PerMinute=rate,Stock=stock,Chain=plan,Recipes=planner};
            string frozen=original.ToBase64String();
            bool cancelled=false;
            try{before.PolishPage(plan,stock,()=>true,false,ref forecasts,model);}
            catch(OperationCanceledException){cancelled=true;}
            A(cancelled && forecasts==0,name+" cancelled before new probes");
            var best=before.PolishPage(plan,stock,()=>false,false,ref forecasts,model);
            A(frozen==original.ToBase64String(),name+" immutable incumbent");
            if(best!=before){
                A(before.DominantLayout(best)&&AutoPlan.Verified(best)&&best.PackedSupply,name+" refined cost and flow");
                var rebuilt=RoundTrip(best.Layouts.Pages.Single());
                GridCheck(rebuilt);
                TransportGraph(rebuilt,best);
                A(best.Docks>0||Layout.AccessibleEnds(rebuilt),name+" port projection");
                A(best.Docks>0||Layout.Approaches(rebuilt).Fits(Layout.Approaches(original)),name+" no extra lead work");
                var repeat=before.PolishPage(plan,stock,()=>false,false,ref forecasts,model);
                A(repeat.Layouts.Pages[0].ToBase64String().Split('"')[1]==rebuilt.ToBase64String().Split('"')[1],
                    name+" reproducible refinement");
                refined++;
            }
            var chosen = before.CompactVerified(plan, stock, () => false, false, ref forecasts);
            A(AutoPlan.Verified(chosen) && chosen.Area <= before.Area && chosen.Parts <= before.Parts &&
                chosen.Missing <= before.Missing && chosen.TotalMW <= before.TotalMW + 1e-6, name + " safe selection");
            if (after.Area > before.Area || after.Parts > before.Parts)
                A(chosen == before, name + " fallback to verified original");
            if (chosen.Area < before.Area && chosen.Parts < before.Parts) improved++;
            after.Layouts.Pages[0] = page;
            after.Trial = after.ForecastSupply(plan, stock, after.NetInlets);
            A(AutoPlan.Verified(after) && after.Trial.Rate[product] >= rate - 1e-7, name + " finite feed");
            var again = ChainSheets.One(plan, stock, true).Layouts.Pages.Single();
            again.time = page.time;
            A(again.ToBase64String() == page.ToBase64String(), name + " deterministic");
            Console.WriteLine("{0} area {1}->{2} parts {3}->{4}", name, before.Area, chosen.Area, before.Parts, chosen.Parts);
        };
        compare(early, GameIds.IronIngot, 240, false);
        compare(reverse, GameIds.CircuitBoard, 180, false);
        compare(fast, GameIds.Gear, 180, true);
        compare(fast, GameIds.Graphene, 120, false);
        compare(fast, GameIds.RefinedOil, 90, false);
        compare(fast, GameIds.BlueMatrix, 120, false);
        compare(local, GameIds.CopperIngot, 240, false);
        compare(remote, GameIds.CircuitBoard, 180, false);
        A(improved >= 6, "space and part savings across production families");
        A(refined>0,"exercise guarded route refinement");
        Console.WriteLine("PASS guarded refinement, improved {0} fixtures",refined);

        // A two-sided row with three input belts uses six ports per
        // opposing pair. Distinct pickup nodes alone do not imply clearance.
        var pair = fast.Fresh();
        pair.Cluster = true;
        pair.ArmTier = 4;
        var motors = Build(planner, pair, Basket(GameIds.Motor), 90, null, planner.Get(GameIds.Motor).In);
        var facing = ChainSheets.One(motors, pair, true);
        var motorPage = RoundTrip(facing.Layouts.Pages.Single());
        A(facing.Paired > 0, "exercise three-input facing rows");
        Layout.Validate(motorPage);
        GridCheck(motorPage);
        A(AutoPlan.Safe(facing.ForecastSupply(motors,pair,facing.NetInlets)), "facing pickup flow");
        RejectGeometry(motorPage, bad => {
            var arms = bad.buildings.Where(b => Stock.Arms.Contains(b.itemId) &&
                Stock.Belts.Contains(b.inputObj.itemId)).ToArray();
            var up = arms.First(b => b.localOffset_y2 > b.localOffset_y);
            var down = arms.First(b => b.localOffset_y2 < b.localOffset_y);
            down.localOffset_x = down.localOffset_x2 = up.localOffset_x;
            down.localOffset_y = up.localOffset_y + 1;
            down.localOffset_y2 = up.localOffset_y - 1;
        }, "overlapping pickups on distinct belt nodes");

        var site = early.Fresh();
        var iron = Build(planner, site, Basket(GameIds.IronIngot), 240);
        var tight = ChainSheets.One(iron,site,true).Layouts.Pages.Single();
        site.SiteWidth = tight.dragBoxSize_x;
        site.SiteHeight = tight.dragBoxSize_y;
        var constrained = ChainSheets.One(iron,site);
        A(ChainSheets.FitsPage(constrained.Layouts.Pages.Single(),site), "compact before site rejection");
    }

    static void MixedTrunks(Planner planner, Stock basic, string folder)
    {
        // Switching on v5 for existing lanes must not turn a 360+240
        // exit into two 300/min exits, nor merge two saturated lanes.
        foreach (int variant in new[] {2, 5})
        foreach (int rate in new[] {600, 720})
        {
            var s = basic.Fresh();
            s.Tier = s.BeltTier = 1; s.ArmTier = 3; s.Variant = variant;
            var plan = Build(planner, s, Basket(1101), rate);
            var line = ChainSheets.One(plan, s);
            var inputs = line.Layouts.Pages.Single().buildings.Where(b => Stock.Belts.Contains(b.itemId) &&
                b.parameters.Length >= 2 && b.parameters[0] == 1001).Select(b => b.parameters[1]).OrderBy(x => x);
            bool split = variant == 2 && rate == 600;
            A(inputs.SequenceEqual(split ? new[] {300, 300} : new[] {rate - 360, 360}) &&
                line.FeedPilers == (split ? 2 : 0) && AutoPlan.Safe(line.Forecast(plan, s)), "packed exit diversity");
        }
        // A two-lane west merge shares a side with decks 2/3. The other
        // case has a four-lane east tree with an elevated run outside it.
        foreach (int product in new[] {2302, 2030})
        {
            bool four = product == 2030;
            int sign = four ? 1 : -1, rate = four ? 240 : 300;
            var s = basic.Fresh();
            s.Tier = 2; s.BeltTier = 1; s.ArmTier = 4; s.Variant = 5;
            var plan = Build(planner, s, Basket(product), rate, null, 1120, 1121, 1208);
            var q = ChainSheets.One(plan, s);
            var page = RoundTrip(q.Layouts.Pages.Single());
            Layout.ValidatePowerClearance(page);
            TransportGraph(page, q);
            GridCheck(page);
            q.Layouts.Pages[0] = page;
            var flow = q.Forecast(plan, s, null, true, 720);
            A(ChainSheets.FitsPage(page, s) && q.TransportBound >= .999999 && AutoPlan.Safe(flow) &&
                flow.Rate[product] >= rate - 1e-8, "mixed bank flow");
            float edge = page.buildings.Where(b => b.recipeId > 0).Max(b => sign * b.localOffset_x);
            var lanes = page.buildings.Where(b => Stock.Belts.Contains(b.itemId) && b.outputObj != null &&
                b.outputObj.localOffset_x == b.localOffset_x && b.outputObj.localOffset_y != b.localOffset_y &&
                b.localOffset_z == b.outputObj.localOffset_z && sign * b.localOffset_x > edge).ToArray();
            var bank = lanes.Where(b => flow.Load[b.index].Limit == (four ? 4 : 2) * 360).ToArray();
            A(bank.Length > 0 && q.FeedPilers >= (four ? 6 : 2), "missing packed trunk");
            float outer = bank.Max(b => sign * b.localOffset_x);
            var shared = lanes.GroupBy(b => sign * b.localOffset_x).Any(g => g.Key >= outer + 5 &&
                g.Any(b => b.localOffset_z == 0) && g.Any(b => b.localOffset_z == (four ? 2 : 3) &&
                    b.localOffset_y >= bank.Min(v => v.localOffset_y) && b.localOffset_y <= bank.Max(v => v.localOffset_y)));
            A(shared, "no shared 3D column overlapping the packed trunk on its own side");
            Console.WriteLine("Mixed {0} x{1}, {2}x{3}, {4} pilers, {5:F6}/min, fatal {6}, backpressure {7}",
                product, rate, page.dragBoxSize_x, page.dragBoxSize_y, q.FeedPilers, flow.Rate[product], flow.FatalBlocked, flow.Backpressure);
            if (folder != "") File.WriteAllText(Path.Combine(folder, "mixed-" + product + "-" + rate + ".txt"), page.ToBase64String());
        }
    }

    // Exercise two wide shelf arrangements and a high-rate line directly. The outer search
    // can legitimately choose a different starting template on a new save.
    static void RowGapChecks(Planner planner, Stock basic)
    {
        foreach(int product in new[]{5002,2211,1203})
        {
            bool ship=product==5002;
            bool large=product==1203;
            int rate=large?3000:ship?15:9;
            var stock=basic.Fresh();
            stock.BeltTier=stock.ArmTier=3;
            stock.Grid=stock.Routing=1;
            stock.Variant=large||ship?0:2;
            stock.Shelves=large?0:ship?7:6;
            var excluded=new HashSet<int>{2303,2304,2318,2315,2319,2309};
            stock.Unlocked=id=>basic.Unlocked(id)&&!excluded.Contains(id);
            if(product==2211)stock.RecipeIds=new Dictionary<int,int>{{1124,35}};
            var model=new AutoPlan{Product=product,PerMinute=rate,Recipes=planner,Stock=stock,Family=i=>i,
                Outside=new HashSet<int>{1116,1120,1121,1208}};
            model.Chain=Build(planner,stock,Basket(product),rate,null,model.Outside.ToArray());
            var before=ChainSheets.AssembleOne(model.Chain,stock.Fresh(),false,true,null,true);
            before.Raw=RawValuation.Total(planner,before.NetInlets);
            int trials=0;
            A(before.VerifyProcess(model,stock,()=>false,ref trials),"row fixture supply "+product);
            var page=before.Layouts.Pages.Single();
            var saved=page.ToBase64String();
            var locked=stock.Fresh();
            locked.KeepLanes=true;
            A(before.CloseRowGaps(model,locked,()=>false,ref trials)==before,"locked aisles");
            var after=before.CloseRowGaps(model,stock,()=>false,ref trials);
            var tight=after.Layouts.Pages.Single();
            A(saved==page.ToBase64String() && stock.Used.Count==0,"cached geometry or inventory changed");
            A(before.DominantLayout(after) && after.PackedSupply && after.Area<=(large ? .96 : .85)*before.Area,
                "wide row compaction "+product);
            A(tight.dragBoxSize_x<=page.dragBoxSize_x && tight.dragBoxSize_y<=page.dragBoxSize_y &&
                Layout.AccessibleEnds(tight) && Layout.Approaches(tight).Fits(Layout.Approaches(page)),
                "row bounds and port access");
            A(tight.buildings.Count(b=>b.recipeId>0)==page.buildings.Count(b=>b.recipeId>0),"machine count");
            if(large)A(before.Parts>4800,"large page boundary");
            else A(tight.buildings.Count(b=>b.recipeId>0)==(ship?159:113),"photo equipment");
            AssertPublished(after,stock);
            TransportGraph(tight,after);
            Console.WriteLine("PASS rows {0} area {1} -> {2}, parts {3} -> {4}",
                product,before.Area,after.Area,before.Parts,after.Parts);
        }
    }

    public static void GeometryChecks(string fixture, string folder)
    {
        Layout.CheckBoardReuse();
        Stock basic;
        var planner = Vanilla(fixture, out basic);
        if (folder != "") Directory.CreateDirectory(folder);
        ProjectedPortChecks();
        OpenEndChecks();
        CompactGridChecks(planner, basic);
        RowGapChecks(planner,basic);
        Layout.CheckBankLimits(basic);
        MixedTrunks(planner, basic, folder);
        foreach (int product in new[] {1101, 1301, 2040, 2302})
        {
            var s = basic.Fresh();
            s.BeltTier = 3;
            s.ArmTier = 4;
            s.Tier = product == 1101 ? 3 : 2;
            s.RowSpan = product == 1101 ? 0 : 12;
            s.Outlet = product == 1101 ? 1 : 0;
            s.Routing = product == 1101 || product == 1301 ? 0 : 1;
            int rate = product == 1101 ? 360 : product == 1301 ? 900 : product == 2040 ? 60 : 240;
            var chain = Build(planner, s, Basket(product), rate, null, planner.Get(product).In);
            var q = ChainSheets.One(chain, s);
            var page = RoundTrip(q.Layouts.Pages.Single());
            Layout.ValidatePowerClearance(page);
            TransportGraph(page, q);
            GridCheck(page);
            q.Layouts.Pages[0] = page;
            var trial = q.Forecast(chain, s);
            A(AutoPlan.Safe(trial) && trial.Rate[product] >= rate - 1e-8,
                "incomplete physical forecast for " + product);
            var pieces = page.buildings;
            if (product == 1101 || product == 1301)
            {
                int model = product == 1101 ? 39 : 40;
                var tap = pieces.First(v => v.itemId == GameIds.Splitter && v.modelIndex == model);
                // Reverse the whole page through the normal generation path.
                // Local slot numbers must remain unchanged.
                var mirrored = s.Fresh();
                mirrored.Reverse = true;
                RoundTrip(ChainSheets.One(chain, mirrored).Layouts.Pages.Single());
                RejectGeometry(page, bad => {
                    var device = bad.buildings[tap.index];
                    var upper = bad.buildings.First(b => (b.inputObj == device || b.outputObj == device) && b.localOffset_z == 1);
                    upper.localOffset_z = 0;
                }, "wrong elevated port");
                RejectGeometry(page, bad => {
                    var device = bad.buildings[tap.index];
                    int slot = Enumerable.Range(0, 4).Single(k => !bad.buildings.Any(b =>
                        b.inputObj == device && b.inputFromSlot == k || b.outputObj == device && b.outputToSlot == k));
                    // With 90-degree yaw, model 39 leaves the upper west port
                    // unused and model 40 leaves one upper east/west port free.
                    int dx = model == 39 || slot == 2 ? -1 : 1;
                    SpareBelt(bad, device.localOffset_x + dx, device.localOffset_y, 1);
                }, "through belt at an unused upper mouth");
            }
            else
            {
                var belts = pieces.Where(v => Stock.Belts.Contains(v.itemId)).ToArray();
                var lanes = belts.Where(v => v.outputObj != null && v.localOffset_x == v.outputObj.localOffset_x &&
                    v.localOffset_y != v.outputObj.localOffset_y && v.localOffset_z == v.outputObj.localOffset_z);
                A(lanes.GroupBy(v => v.localOffset_x).Any(g => g.Any(v => v.localOffset_z == 0) &&
                    g.Any(v => v.localOffset_z == 2) && g.Any(v => v.localOffset_z == 3)), "shared vertical column");
                var original = s.Fresh();
                original.KeepLanes = true;
                var flat = ChainSheets.One(chain, original);
                A(q.Area < flat.Area && q.Parts < flat.Parts, "3D compression must help");
                RejectGeometry(page, bad => {
                    var unit = bad.buildings.First(v => v.recipeId > 0);
                    SpareBelt(bad, unit.localOffset_x + 1, unit.localOffset_y, 1);
                }, "upper belt through an unsprayed machine");
                RejectGeometry(page, bad => {
                    var arm = bad.buildings.First(v => Stock.Arms.Contains(v.itemId));
                    arm.localOffset_x2 = arm.localOffset_x + 4;
                }, "sorter span");
                RejectGeometry(page, bad => {
                    var arm = bad.buildings.First(v => Stock.Arms.Contains(v.itemId) && v.outputObj.recipeId > 0);
                    arm.outputToSlot = 12;
                }, "sorter slot outside the machine");
                RejectGeometry(page, bad => {
                    var arm = bad.buildings.First(v => Stock.Arms.Contains(v.itemId) && v.outputObj.recipeId > 0);
                    arm.inputObj = bad.buildings.First(v => Stock.Arms.Contains(v.itemId) && v.inputObj.recipeId > 0).outputObj;
                }, "opposing sorter heads at one belt node");
                RejectGeometry(page, bad => {
                    var ramp = bad.buildings.First(v => Stock.Belts.Contains(v.itemId) && v.localOffset_z == .5f);
                    ramp.localOffset_z = 2;
                }, "ramp steeper than 0.5 per cell");
                RejectGeometry(page, bad => {
                    var high = bad.buildings.First(v => Stock.Belts.Contains(v.itemId) && v.localOffset_z == 3);
                    SpareBelt(bad, high.localOffset_x, high.localOffset_y, 2.5f);
                }, "less than one level of separation");
                RejectGeometry(page, bad => {
                    var span = bad.buildings.First(v => Stock.Belts.Contains(v.itemId) && v.outputObj != null &&
                        (Math.Abs(v.outputObj.localOffset_x - v.localOffset_x) == 1.5f ||
                         Math.Abs(v.outputObj.localOffset_y - v.localOffset_y) == 1.5f));
                    SpareBelt(bad, span.localOffset_x + Math.Sign(span.outputObj.localOffset_x - span.localOffset_x),
                        span.localOffset_y + Math.Sign(span.outputObj.localOffset_y - span.localOffset_y), span.localOffset_z);
                }, "interior of a stretched belt");
            }
            Console.WriteLine("{0} x{1}/min, {2} cells, {3} parts, {4:F6}/min, fatal {5}, steady side {6}",
                product, rate, q.Area, q.Parts, trial.Rate[product], trial.FatalBlocked, trial.SteadySideBlocked);
            if (folder != "") File.WriteAllText(Path.Combine(folder, "geometry-" + product + "-" + rate + ".txt"), page.ToBase64String());
        }
        foreach(int product in new[]{1101,1201})
        foreach(int rate in new[]{600,1200,1440}){
            var stock=basic.Fresh();
            stock.BeltTier=1;stock.ArmTier=3;stock.Routing=3;
            stock.MachineIds[1201]=2304;stock.MachineIds[1101]=2302;
            var plan=Build(planner,stock,Basket(product),rate);
            var layout=ChainSheets.One(plan,stock);
            var sheet=RoundTrip(layout.Layouts.Pages.Single());
            Layout.ValidatePowerClearance(sheet);GridCheck(sheet);TransportGraph(sheet,layout);
            layout.Layouts.Pages[0]=sheet;
            var flow=layout.Forecast(plan,stock,null,true,720);
            A(AutoPlan.Safe(flow)&&flow.Rate[product]>=rate-1e-8,"vanilla packed flow "+product+" "+rate);
            A(layout.Packed.Contains(1001)&&(product==1101||layout.Packed.Contains(1101)),"missing bank "+product+" "+rate);
            int layers=rate==600?2:4;
            Eq(layers*360,sheet.buildings.Where(q=>Stock.Belts.Contains(q.itemId)).Max(q=>flow.Load[q.index].Limit));
            Console.WriteLine("Stack {0} x{1}, {2} cells, {3} parts, {4:F6}/min, fatal {5}, steady side {6}, waits {7}, steady waits {8}, {9} pilers, {10} splitters, {11} MW",
                product,rate,layout.Area,layout.Parts,flow.Rate[product],flow.FatalBlocked,flow.SteadySideBlocked,flow.Waiting,flow.SteadyWaiting,
                layout.FeedPilers,layout.FeedSplitters,layout.Power);
            if(folder!="")File.WriteAllText(Path.Combine(folder,"stack-"+product+"-"+rate+".txt"),sheet.ToBase64String());
        }
    }
}

namespace FactoryCompass
{
    internal sealed partial class Layout
    {
        internal static void CheckBankLimits(Stock stock)
        {
            foreach (int sign in new[] {-1, 1})
            foreach (bool makeup in new[] {false, true})
            {
                var net = new Circuit {Trunk = true, Stacked = true, PackedInputs = 4, External = makeup};
                var bank = new Corridor {Side = sign, X = 25 * sign, Min = 0, Max = 20, Net = net};
                int end = makeup ? 40 : 30;
                for (int z = 0; z <= 3; ++z)
                    for (int x = 10; x <= end; ++x)
                        if (ClearDeck(new[] {bank}, x, z, sign) != (x == 10 || x == end))
                            throw new Exception("incomplete packed-tree clearance");
                var run = new Corridor {Side = sign, X = 45 * sign, Min = 4, Max = 15, Net = new Circuit()};
                var layout = new Layout(stock.Fresh()) {margin = 5};
                layout.LayerPass(new List<Corridor> {bank, run}, sign, new HashSet<int>(), false);
                if (run.X != sign * end || bank.X != 25 * sign || bank.Z != 0)
                    throw new Exception("a deck jumped across a fixed piler bank");
            }
        }
    }
}
