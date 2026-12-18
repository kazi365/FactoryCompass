using System.Linq;

namespace FactoryCompass {
    // Only the selected, verified layout is authoritative for the preview.
    // Never derive page boundaries, station slots or equipment order here.
    internal static class CraftProjection {
        internal static Plan Read(AutoPlan model,AutoPlan.Result result){
            var pick=result.Pick;
            var plan=pick.SpecialLine?Special(model,result):RecipeSearch.Route(model,result);
            plan.Coating=pick.Drug;
            return plan;
        }

        // Loops and fractionator banks are sized for full load. Their return
        // belts and starting inventory are not continuous external inputs.
        static Plan Special(AutoPlan model,AutoPlan.Result result){
            var pick=result.Pick;
            int id=model.Product;
            double rate=pick.Capacity[id];
            var stock=result.Equipment;
            var units=pick.Units[id];
            var recipe=pick.IsFractionator?Planner.FractionRecipe():model.Recipes.Loops[pick.LoopRecipe];
            double gain=pick.IsFractionator?1:stock.Gain(recipe);
            var plan=pick.IsFractionator?new Plan():Planner.Balance(recipe,id,rate,gain-1);
            var machine=pick.IsFractionator?new Machine(GameIds.Fractionator,1,.72):
                model.Recipes.Machines[recipe.Type].First(m=>m.Id==units[0].FixedMachine);
            plan.FromLayout=true;
            plan.Steps[id]=new Line{Product=id,Machine=machine,Formula=recipe,Rate=rate,
                Equivalent=units.Count,Factor=stock.Spray==0?1:stock.Power,Boost=gain};
            plan.Order.Add(id);
            plan.Extra.Remove(id);
            plan.Supply.Clear();
            foreach(var p in pick.NetInlets)plan.Supply[p.Key]=p.Value;
            return plan;
        }
    }
}
