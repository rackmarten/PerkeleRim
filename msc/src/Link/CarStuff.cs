using PerkeleRim.Protocol;

namespace PerkeleRim
{
    // The Workshop menu's "Spawn car stuff": what each entry makes in front of Kumpo, by its Wire.Spawn* id (the labels
    // are in protocol/cpp/workshop_menu.h). The store's goods come from MSC's own spawners (Spawner/CreateItems, the FSM
    // named here; names from a live dump), as buying one makes them. The bay's tools (SatsumaBay.Tools) have no spawner
    // and MSC has one of each: that one is brought, or remade when it's gone (ToolReturn). Unity-free, so the tests cover it.
    public static class CarStuff
    {
        public struct Item
        {
            public string Name;     // for the log and Skyrim's line
            public string Spawner;  // its Spawner/CreateItems FSM, null for a bay tool
            public int Count;       // how many one pick makes: a stock car's worth of plugs and bulbs
            public string Tool;     // the bay tool's object name, null for a store good

            public Item(string name, string spawner, int count, string tool = null)
            {
                Name = name;
                Spawner = spawner;
                Count = count;
                Tool = tool;
            }
        }

        // By Wire.Spawn*.
        public static readonly Item[] Items =
        {
            new Item("motor oil", "MotorOil", 1),
            new Item("coolant", "Coolant", 1),
            new Item("brake fluid", "BrakeFluid", 1),
            new Item("two-stroke fuel", "TwoStroke", 1),
            new Item("spark plugs", "Sparkplug", 4),
            new Item("alternator belt", "Alternatorbelt", 1),
            new Item("light bulbs", "Lightbulb", 2),
            new Item("battery", "Battery", 1),
            new Item("oil filter", "Oilfilter", 1),
            new Item("fuses", "FusePackage", 1),
            new Item("nitrous bottle", "N2OBottle", 1),
            new Item("fire extinguisher", "FireExtinguisher", 1),
            new Item("spanner set", null, 1, SatsumaBay.SpannerSet),
            new Item("floor jack", null, 1, SatsumaBay.FloorJack),
            new Item("engine hoist", null, 1, SatsumaBay.MotorHoist),
        };

        public static bool IsSpawn(uint action) => action >= Wire.WorkshopSpawn && action - Wire.WorkshopSpawn < Items.Length;

        public static Item For(uint action) => Items[(int)(action - Wire.WorkshopSpawn)];
    }

    // What came of asking for one of the bay's tools (GarageMover.BringTool): each refusal has its own line.
    public enum ToolResult
    {
        Brought,  // moved, or a new one made
        Left,     // carried or in use: left where it is
        NotMade,  // gone, and no new one could be made
    }

    // What to do with one of the bay's tools when the Workshop is asked for it: the spanner set's way back ("Get the
    // spanner set back", onto its spot in the bay) and "Spawn car stuff" (in front of Kumpo).
    public static class ToolReturn
    {
        public enum Plan
        {
            Move,    // it exists: moved there
            Make,    // gone (destroyed): a new one there
            InHand,  // Kumpo carries it: left to him
            InUse,   // a raised jack or a loaded hoist may be holding the car or its engine: left where it is
        }

        // exists: the player's own one is in the scene somewhere (under ITEMS, at the root, switched off or in the hand;
        // not the repair shop's jack). inHand: Kumpo carries it. inUse: the jack's lift is up, or the hoist has
        // something on its hook or the hook bolted.
        public static Plan Decide(bool exists, bool inHand, bool inUse)
        {
            if (!exists) return Plan.Make;
            if (inHand) return Plan.InHand;
            return inUse ? Plan.InUse : Plan.Move;
        }
    }
}
