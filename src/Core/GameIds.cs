namespace FactoryCompass {
    internal static class LayoutLimits {
        // Count buildings on individual blueprints separately from the
        // number of pages in a saved, tower-connected production plan.
        internal const int PageParts = 12500;
        internal const int SheetParts = 60000;
        internal const int Pages = 2048;
        internal const int LabLevels = 15;
    }

    // LDB item identifiers. Recipe IDs, technology IDs and model indices use
    // separate namespaces and must never be substituted for item identifiers.
    internal static class GameIds {
        internal const int Water = 1000;
        internal const int IronOre = 1001;
        internal const int CopperOre = 1002;
        internal const int SiliconOre = 1003;
        internal const int Stone = 1005;
        internal const int MonopoleMagnet = 1016;

        internal const int IronIngot = 1101;
        internal const int Magnet = 1102;
        internal const int Steel = 1103;
        internal const int CopperIngot = 1104;
        internal const int HighPuritySilicon = 1105;
        internal const int StoneBrick = 1108;
        internal const int Glass = 1110;
        internal const int Prism = 1111;
        internal const int PlasmaExciter = 1401;
        internal const int SulfuricAcid = 1116;
        internal const int OrganicCrystal = 1117;
        internal const int Hydrogen = 1120;
        internal const int Deuterium = 1121;
        internal const int Graphene = 1123;
        internal const int FrameMaterial = 1125;
        internal const int StrangeMatter = 1127;

        internal const int ProliferatorI = 1141;
        internal const int ProliferatorII = 1142;
        internal const int ProliferatorIII = 1143;

        internal const int Gear = 1201;
        internal const int MagneticCoil = 1202;
        internal const int Motor = 1203;
        internal const int Turbine = 1204;
        internal const int MagneticRing = 1205;
        internal const int Photon = 1208;
        internal const int SpaceWarper = 1210;
        internal const int CircuitBoard = 1301;
        internal const int Processor = 1303;
        internal const int QuantumChip = 1305;
        internal const int SmallRocket = 1503;
        internal const int Coal = 1006, Graphite = 1109, RefinedOil = 1114, GravitonLens = 1209;
        internal const int HydrogenRod = 1801, DeuteronRod = 1802;
        internal const int AntimatterRod = 1803, AnnihilationRod = 1804;
        internal const int ArtificialStar = 2210, FusionPlant = 2211;

        internal const int BeltI = 2001;
        internal const int BeltII = 2002;
        internal const int BeltIII = 2003;
        internal const int SorterI = 2011;
        internal const int SorterII = 2012;
        internal const int SorterIII = 2013;
        internal const int PileSorter = 2014;
        internal const int Splitter = 2020;
        internal const int StorageTank = 2106;
        internal const int Piler = 2040;

        internal const int SmallStorage = 2101;
        internal const int PLS = 2103;
        internal const int ILS = 2104;
        internal const int Dispenser = 2107;

        internal const int TeslaTower = 2201;
        internal const int WirelessTower = 2202;
        internal const int WindTurbine = 2203;
        internal const int ThermalPlant = 2204;
        internal const int SolarPanel = 2205;
        internal const int Accumulator = 2206;
        internal const int FullAccumulator = 2207;
        internal const int RayReceiver = 2208;
        internal const int EnergyExchanger = 2209;
        internal const int SatelliteSubstation = 2212;

        internal const int MiningMachine = 2301;
        internal const int ArcSmelter = 2302;
        internal const int AssemblerI = 2303;
        internal const int AssemblerII = 2304;
        internal const int AssemblerIII = 2305;
        internal const int WaterPump = 2306;
        internal const int OilExtractor = 2307;
        internal const int LargeMiner = 2316;
        internal const int Refinery = 2308;
        internal const int ChemicalPlant = 2309;
        internal const int ParticleCollider = 2310;
        internal const int SprayCoater = 2313;
        internal const int Fractionator = 2314;
        internal const int PlaneSmelter = 2315;
        internal const int QuantumChemicalPlant = 2317;
        internal const int RecomposingAssembler = 2318;
        internal const int NegentropySmelter = 2319;

        internal const int MatrixLab = 2901;
        internal const int SelfEvolutionLab = 2902;
        internal const int AnalysisBase = 3009;
        internal const int LogisticsDrone = 5001;
        internal const int LogisticsVessel = 5002;
        internal const int LogisticsBot = 5003;

        internal const int DarkFogMatrix = 5201;
        internal const int SiliconNeuron = 5202;
        internal const int MatterRecombinator = 5203;
        internal const int NegentropySingularity = 5204;
        internal const int CoreElement = 5205;
        internal const int EnergyShard = 5206;

        internal const int BlueMatrix = 6001;
        internal const int RedMatrix = 6002;
        internal const int YellowMatrix = 6003;
        internal const int PurpleMatrix = 6004;
        internal const int GreenMatrix = 6005;
        internal const int WhiteMatrix = 6006;

        internal const int FirstBuilding = 2000;
        internal const int FirstPowerBuilding = 2200;
        internal const int FirstFactoryBuilding = 2300;
        internal const int EndFactoryBuildings = 3000;
        internal const int LastRawResource = MonopoleMagnet;
        internal const int FogDropCount = EnergyShard - DarkFogMatrix + 1;

        internal static int Proliferator(int tier) { return ProliferatorI + tier - 1; }
        internal static int Belt(int tier) { return BeltI + tier - 1; }
        internal static int Sorter(int tier) { return SorterI + tier - 1; }
    }

    internal static class RecipeIds {
        internal const int SiliconFromStone = 34;
        internal const int BasicBelt = 84;
        internal const int BasicSorter = 85;
    }
}
