using System;
using System.IO;
using System.Linq;
using FactoryCompass;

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

    public static void GeometryChecks(string fixture, string folder)
    {
        Stock basic;
        var planner = Vanilla(fixture, out basic);
        if (folder != "") Directory.CreateDirectory(folder);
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
            A(trial.Blocked == 0 && trial.SideBlocked == 0 && trial.Fulfilment >= 1 && trial.Rate[product] >= rate,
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
            Console.WriteLine("{0} x{1}/min, {2} cells, {3} parts, {4:F6}/min, blocked {5}, side {6}",
                product, rate, q.Area, q.Parts, trial.Rate[product], trial.Blocked, trial.SideBlocked);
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
            Console.WriteLine("Stack {0} x{1}, {2} cells, {3} parts, {4:F6}/min, blocked {5}, side {6}, waits {7}, steady waits {8}, {9} pilers, {10} splitters, {11} MW",
                product,rate,layout.Area,layout.Parts,flow.Rate[product],flow.Blocked,flow.SideBlocked,flow.Waiting,flow.SteadyWaiting,
                layout.FeedPilers,layout.FeedSplitters,layout.Power);
            if(folder!="")File.WriteAllText(Path.Combine(folder,"stack-"+product+"-"+rate+".txt"),sheet.ToBase64String());
        }
    }
}
