#nullable disable  // esp-gen compiles this file too, with nullable checks on
using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // The garage near Whiterun (one hall: the van's lane and the Satsuma's) and the Satsuma's bay in it:
    // where its pieces stand (tools/esp-gen computed the garage site's layout from this, linking this file)
    // and where each of the Satsuma's loose parts goes (MSC's GarageMover puts them there). One layout for
    // both, in the hall's own frame: Skyrim units (70 a meter), origin on the floor in the hall's middle
    // (the bay marker Skyrim sends), +X out of the open front, +Y to the left seen from inside looking
    // out (the Satsuma's side), Z up from the floor. Unity-free, so the tests cover the slot map.
    public static class SatsumaBay
    {
        // ---- The garage hall (vanilla Skyrim pieces, by EditorID) ----

        // One big garage for everything: two lanes side by side under four farm sheds, on a light stone
        // floor raised on a stone foundation high enough that the landscape's grass shows through neither
        // the floor nor the pits' (tools/esp-gen picks the height from the terrain). The Satsuma's lane on
        // the left (+Y), the van's on the right (-Y), an inspection pit under each, shelves by section
        // along the walls, the bed in the back corner on the van's side, and a railed ramp from the road up
        // into each lane at the open front.

        // The floor: grey, matte stone tiles (Riften keep's, 256 square, their top FloorTileTop above their
        // origin; mid-toned so neither it nor the Satsuma's dark parts glare or vanish) in four rows along X, a strip
        // PitHalfWidth wide down the middle of each lane between them. Under the pits that strip is the pit;
        // elsewhere a row of tiles ChannelDrop lower fills it (a shallow channel), so the strip's tiles, which
        // reach under the rows either side, never lie in their plane. Neighbours in a row overlap only by the sliver
        // FloorTileScale gives them at the seam.
        public const string FloorPiece = "RifRmBgKeepFloorStone01";
        public const float FloorTileTop = 1f;
        // Every floor tile (the hall's and the ramps') scaled up a little so neighbours overlap by about 2.5 at each seam.
        // MSC's collision island takes the tiles' Havok shapes without the skin Havok puts round them (their tops come out
        // 1 below the drawn floor), which left a crack about 1 wide at every seam, here and there along it: a wheel's ray
        // dropped through for a frame and knocked the car, and a creeping Satsuma stalled on it leaving the pit.
        public const float FloorTileScale = 1.01f;
        public const float Tile = 256f;
        public const int TilesX = 6;
        public const float FloorHalfX = Tile * TilesX / 2f;      // 768
        public const float PitHalfWidth = 30f;                    // the strip, and the pits: 0.86 m wide
        public const float LaneY = PitHalfWidth + Tile;           // 286: the Satsuma's lane at +LaneY, the van's at -LaneY
        public const float FloorHalfY = 2f * LaneY;               // 572
        public const float ChannelDrop = 4f;

        // The pits, one down the middle of each lane: two tiles long, PitDepth deep, a plank ramp down into
        // each at its back end (-X), the vehicle over its front part.
        public const float PitX0 = -FloorHalfX + Tile, PitX1 = 0f;  // x -512..0
        public const float PitDepth = 105f;                          // 1.5 m
        // The ramp into a pit (RTDockRamp01: 445 long, its plank top 19 above its origin), tilted so its
        // upper end meets the floor at PitX0; its lower part runs on under the pit's floor.
        public const float PitRampPitch = (float)(Math.PI / 6);
        public static readonly float[] PitY = { LaneY, -LaneY };

        // The walls' inner faces (the shelves stand against them); the front (+X) is open.
        public const float WallY = 555f, BackWallX = -751f;

        // CommonShelf01: 134 wide (along its local X), 54 deep, boards at these heights above its origin
        // (measured on the island in game: the top at 153 and three below).
        public const string ShelfPiece = "CommonShelf01";
        public const float ShelfWidth = 134f;
        public const float ShelfDepth = 54f;
        public static readonly float[] BoardHeights = { 18f, 63f, 108f, 153f };

        // The sections: shelves grouped by the car's systems, each with a sign on its stretch of wall.
        public enum Section { Engine, Body, Suspension, Electrics, Interior }
        public static readonly string[] SectionNames = { "Engine", "Body", "Suspension and steering", "Wiring and electrics", "Interior" };

        // The shelves, against the walls, facing into the hall. Along is also the rotation esp-gen places
        // the shelf with (at 0 its width runs along +X and its open front faces -Y; seen in game): 0 on the
        // left wall (+Y), half a turn on the right one (-Y), a quarter back on the back wall.
        public struct Shelf
        {
            public float X, Y;      // its middle, bay frame
            public float Along;     // radians: the way its width runs (its local +X), clockwise from the bay's +X
            public Section Section;
            public Shelf(float x, float y, float along, Section section = Section.Engine) { X = x; Y = y; Along = along; Section = section; }
        }

        const float Quarter = (float)(Math.PI / 2), Half = (float)Math.PI;
        public const float ShelfY = WallY - 30f;      // 525: its back 3 off the wall
        public const float BackShelfX = BackWallX + 30f;
        public static readonly Shelf[] Shelves =
        {
            // the left wall in front of the Satsuma: the engine, then the interior's small parts
            new Shelf(120f, ShelfY, 0f, Section.Engine), new Shelf(270f, ShelfY, 0f, Section.Engine), new Shelf(420f, ShelfY, 0f, Section.Engine),
            new Shelf(570f, ShelfY, 0f, Section.Interior),
            // the left wall beside the Satsuma: suspension, brakes and steering
            new Shelf(-640f, ShelfY, 0f, Section.Suspension), new Shelf(-490f, ShelfY, 0f, Section.Suspension),
            // the back wall behind the Satsuma: wiring and electrics
            new Shelf(BackShelfX, 270f, -Quarter, Section.Electrics),
            // the right wall in front of the van: the body's small parts (its panels lie on the floor between the lanes)
            new Shelf(300f, -ShelfY, Half, Section.Body),
        };

        // The signs: an activator each, named after its section, on a hanging shop sign's model, flat
        // against the wall beside its section's shelves, hanging from the wall's top.
        public struct Sign
        {
            public Section Section;
            public float At;        // where along the wall its board starts (it runs SignLength toward +X, or +Y on the back wall)
            public int Wall;        // +1 the left wall, -1 the right one, 0 the back wall
            public Sign(Section section, float at, int wall) { Section = section; At = at; Wall = wall; }
        }
        public const string SignModelFrom = "SignWRBlacksmith01";
        public const float SignTop = 192f, SignLength = 98f, SignDrop = 98f;
        public static readonly Sign[] Signs =
        {
            new Sign(Section.Engine, -60f, 1), new Sign(Section.Interior, 650f, 1), new Sign(Section.Suspension, -400f, 1),
            new Sign(Section.Electrics, 360f, 0), new Sign(Section.Body, 380f, -1),
        };

        // Lanterns hanging from the roof (CaveLamp02: hangs 87 below and above its origin), each with a dim,
        // warm light like a Skyrim interior's: one over each vehicle and one along each wall with shelves,
        // none near the open front (so no light falls on the ramps outside); and a light down in each pit.
        public const string LampPiece = "CaveLamp02";
        public const string LightBase = "SLightCandleStreet01";
        public static readonly float[][] Lamps =  // x, y, and z above the floor of the lantern's origin
        {
            new[] { -110f, LaneY, 270f }, new[] { -200f, -LaneY, 270f },
            new[] { -50f, 430f, 260f }, new[] { -640f, 150f, 260f }, new[] { 100f, -430f, 260f },
        };
        public const float LampFlame = -30f;  // the light, from the lantern's origin
        public const float LampRadius = 250f;
        public const float LampFade = -2.2f;  // its light about a quarter as bright as the base's (fade 3)
        public const float PitLightX = -200f, PitLightZ = -60f, PitLightRadius = 160f;

        // The Satsuma: over its pit's front part, nose toward +X (out of the open front) and just past the
        // pit's end (so a radiator is reached from the floor), standing on its own wheels either side of the
        // pit (or, bare, on its sills).
        public const float BodyX = -110f, BodyY = LaneY;  // the car spans x -240..20
        public const float BodyHalfLength = 130f, BodyHalfWidth = 56f;
        public const float WheelX = 84f, WheelY = 46f;  // its wheels from its middle: half the wheelbase, half the track

        // The van's spot over its own pit (the garage's van marker): its middle, nose out.
        public const float VanX = -200f, VanY = -LaneY;

        // Where the garage board's "Bring all vehicles home" parks the moped, the Kekmet and the Gifu: on the
        // open ground left of the Satsuma's ramp, nose out (x, y, and the ground's height from the floor:
        // tools/esp-gen checks it against the terrain). MSC parks each on the surface nearest that height.
        public static readonly float[][] VehicleSpots =
        {
            new[] { 1000f, 700f, -233f },   // Jonnez
            new[] { 1350f, 720f, -233f },   // Kekmet
            new[] { 1850f, 650f, -253f },   // Gifu
        };
        public static readonly float[] VehicleHalfLength = { 70f, 140f, 265f }, VehicleHalfWidth = { 25f, 65f, 90f };

        // Open ground the test scenarios put Kumpo on (scenarios/README.md): Skyrim world (16300, -15300), south-east
        // of the van's ramp. They face south-east from there for the long runs (a 3-word Whirlwind Sprint, the van
        // or the Satsuma in front), and the other ways for one vehicle each called in front (its call offset plus its
        // reach): north-east the van or the Satsuma, east the Kekmet (the farm's fences are about 10 m east),
        // south-west the Gifu, south the moped (a rock pile lies about 7 m beyond it), and 214 for the hitbox test
        // (its melee bandit didn't path south-east). Every free way from here is the van's ramp, so a scenario that
        // leaves the Satsuma or another vehicle parked sends them all home at its end (the garage board's
        // "vehicles"). Each heading (Skyrim's, degrees clockwise from north) with the open ground it needs ahead and
        // to each side; the test checks them against the hall and its ramps only (the rocks and fences aren't in
        // this layout).
        public static readonly float[] OpenGround = { 1732f, -779f };
        public static readonly float[] ScenarioHeadings = { 135f, 45f, 90f, 225f, 180f, 214f };
        public static readonly float[] ScenarioRuns = { 3300f, 700f, 700f, 1100f, 300f, 1000f };
        public static readonly float[] ScenarioSides = { 300f, 150f, 200f, 100f, 100f, 200f };
        // The hall's +X as a Skyrim heading (tools/esp-gen checks it against the bay marker).
        public const float HallHeadingDegrees = 46.7f;

        // Room kept free for the floor jack (about 1 m of floor beside the Satsuma's front left wheel) and
        // the engine hoist (beside the car's right, level with its engine bay, its arm toward the car: off the lane, so
        // the car drives out past it, and rolled in sideways over the engine bay for the block; stood in front of the
        // nose on the lane, the car drove into its legs): no slot, shelf or pile in it. x0, y0, x1, y1.
        public static readonly float[] JackRoom = { -110f, LaneY + BodyHalfWidth, 60f, LaneY + BodyHalfWidth + 70f };
        public static readonly float[] HoistRoom = { -80f, 60f, 40f, LaneY - BodyHalfWidth - 5f };

        // MSC's spanner set (ITEMS/spanner set(itemx)) on the floor by the Satsuma's nose: MSC takes a
        // wrench's size from it while it lies open, so bolting the Satsuma needs it at hand.
        public const float ToolX = 60f, ToolY = 190f;

        // MSC's tools for the car, which come with it (MSC's GarageMover moves and keeps them like the
        // parts), by their object names under MSC's ITEMS: the spanner set laid flat, the floor jack and
        // the engine hoist standing (Upright; TiltX is the turn about Unity's X its root stands with in
        // MSC's scene), Along their heading (radians clockwise from the bay's +X).
        public struct Tool
        {
            public string Name;
            public float X, Y, Along;
            public bool Upright;
            public float TiltX;
            public Tool(string name, float x, float y, float along, bool upright, float tiltX)
            { Name = name; X = x; Y = y; Along = along; Upright = upright; TiltX = tiltX; }
        }

        // The floor jack in its room beside the front left wheel, its handle toward the open front; the engine
        // hoist in its room beside the car's right at the engine bay, its arm (1.3 m) toward the car and clear of it.
        public const float JackX = -30f, JackY = LaneY + BodyHalfWidth + 35f, JackAlong = 0f;
        public const float HoistX = -20f, HoistY = LaneY - BodyHalfWidth - 15f - 95f, HoistAlong = -Quarter;

        public const string SpannerSet = "spanner set(itemx)", FloorJack = "floor jack(itemx)", MotorHoist = "motor hoist(itemx)";

        public static readonly Tool[] Tools =
        {
            new Tool(SpannerSet, ToolX, ToolY, 0f, false, 0f),
            new Tool(FloorJack, JackX, JackY, JackAlong, true, 0f),
            new Tool(MotorHoist, HoistX, HoistY, HoistAlong, true, -90f),
        };

        public static int ToolIndex(string name)
        {
            for (int i = 0; i < Tools.Length; i++)
                if (Tools[i].Name == name) return i;
            return -1;
        }

        // Whether an object named name lies where a bay tool of the player's lies: a direct child of MSC's ITEMS (parent
        // "ITEMS", itself at the scene's root), as MSC's scene has them, or at the scene's root itself (parent null), where
        // MSC's hand leaves an item it carried. Not in the hand (under ItemPivot), nor another copy elsewhere in the scene
        // (the repair shop's floor jack under REPAIRSHOP/LOD).
        public static bool IsToolPlace(string name, string parent, bool parentAtRoot) =>
            ToolIndex(name) >= 0 && (parent == null || (parent == "ITEMS" && parentAtRoot));

        // The garage board: an activator (Skyrim's war map, CivilWarMap01: 136 x 100, flat) lying on a low
        // table (CommonShelf04: 134 x 54, 63 tall) between the lanes near the front, long side along X.
        public const string TablePiece = "CommonShelf04";
        public const string BoardStatic = "CivilWarMap01";  // its model is the board's
        public const float TableX = 550f, TableY = -160f, TableTop = 63f;

        // The low stone kerb along the open front between and beside the ramps (Stonewall01 lying inside the
        // floor's edge, 138 deep): nothing lies on the floor in front of FrontKerbX there.
        public const float FrontKerbX = FloorHalfX - 138f;
        public const float RampHalfWidth = Tile / 2f + 19f;  // a ramp's deck and rails, from its lane's middle

        // The van's side: the shelves MSC stocks with beer and food (three spots each on the top board), and
        // the bed in the back corner (CommonBed01: 171 x 176) where the first handover wakes Kumpo.
        public struct Stock
        {
            public string Piece;
            public float X, Top;    // its middle along the right wall, and its top board's height
            public Stock(string piece, float x, float top) { Piece = piece; X = x; Top = top; }
        }
        public static readonly Stock[] StockShelves = { new Stock("CommonShelf03", -90f, 112f), new Stock("CommonShelf04", 60f, 63f) };
        public static readonly float[] StockOffsets = { -40f, 0f, 40f };
        public const float BedX = -650f, BedY = -460f, WakeX = -520f, WakeY = -420f;

        // ---- Slots ----

        public enum Kind { Small, Medium, Floor }

        public struct Slot
        {
            public int Index;      // in Slots
            public Kind Kind;
            public float X, Y, Z;  // bay frame: where the part's middle goes, Z the surface it lies on
            public float Along;    // radians, clockwise from the bay's +X: the way the part's long side lies
            public int Shelf;      // -1 on the floor
            public int Board;      // 0 bottom .. 3 top, -1 on the floor
        }

        // What each board holds, shelf by shelf (as Shelves), bottom board first: a small board has 4 slots
        // (about 0.45 m each), a medium one 2 (0.95 m). Parts by MSC's object names (a name listed n times
        // takes n slots: MSC has n of them). "" is a free slot, for a part not listed here.
        static readonly string[][][] Boards =
        {
            // the engine
            new[]
            {
                new[] { "gearbox(Clone)", "headers(Clone)" },
                new[] { "piston1(Clone)", "piston2(Clone)", "piston3(Clone)", "piston4(Clone)" },
                new[] { "crankshaft(Clone)", "crankshaft pulley(Clone)", "camshaft(Clone)", "camshaft gear(Clone)" },
                new[] { "main bearing1(Clone)", "main bearing2(Clone)", "main bearing3(Clone)", "oil filter(Clone)" },
            },
            new[]
            {
                new[] { "oilpan(Clone)", "exhaust muffler(Clone)" },
                new[] { "cylinder head(Clone)", "head gasket(Clone)", "rocker shaft(Clone)", "rocker cover(Clone)" },
                new[] { "timing chain(Clone)", "", "drive gear(Clone)", "engine plate(Clone)" },  // the timing cover rolled off: on the floor
                new[] { "water pump(Clone)", "water pump pulley(Clone)", "inspection cover(Clone)", "radiator hose2(Clone)" },
            },
            new[]
            {
                new[] { "flywheel(Clone)", "clutch disc(Clone)", "clutch cover plate(Clone)", "clutch pressure plate(Clone)" },
                new[] { "carburator(Clone)", "airfilter(Clone)", "fuel pump(Clone)", "fuel strainer(Clone)" },
                new[] { "radiator(Clone)", "radiator hose1(Clone)", "radiator hose3(Clone)", "fuel tank pipe(Clone)" },
                new[] { "", "", "", "" },
            },
            // the interior's small parts
            new[]
            {
                new[] { "gear linkage(Clone)", "handbrake(Clone)" },
                new[] { "stock steering wheel(Clone)", "gear stick(Clone)", "fur dices(Clone)", "" },
                new[] { "", "" },
                new[] { "", "", "", "" },
            },
            // suspension, brakes and steering
            new[]
            {
                new[] { "strut fl(Clone)", "strut fr(Clone)" },
                new[] { "shock absorber(Clone)", "shock absorber(Clone)" },
                new[] { "disc brake(Clone)", "disc brake(Clone)", "drum brake(Clone)", "drum brake(Clone)" },
                new[] { "wishbone fl(Clone)", "wishbone fr(Clone)", "coil spring(Clone)", "coil spring(Clone)" },
            },
            new[]
            {
                new[] { "trail arm rl(Clone)", "trail arm rr(Clone)" },
                new[] { "brake lining(Clone)", "clutch lining(Clone)" },
                new[] { "spindle fl(Clone)", "spindle fr(Clone)", "steering rod fl(Clone)", "steering rod fr(Clone)" },
                new[] { "steering rack(Clone)", "brake master cylinder(Clone)", "clutch master cylinder(Clone)", "" },
            },
            // wiring and electrics
            new[]
            {
                new[] { "electrics(Clone)", "dashboard meters(Clone)" },
                new[] { "battery(Clone)", "alternator(Clone)", "starter(Clone)", "distributor(Clone)" },
                new[] { "headlight left(Clone)", "headlight right(Clone)", "rear light left(Clone)", "rear light right(Clone)" },
                new[] { "radio(Clone)", "clock gauge(Clone)", "", "" },
            },
            // the body's small parts
            new[]
            {
                new[] { "mudflap fl(Clone)", "mudflap fr(Clone)", "mudflap rl(Clone)", "mudflap rr(Clone)" },
                new[] { "hubcap(Clone)", "hubcap(Clone)", "hubcap(Clone)", "hubcap(Clone)" },
                new[] { "", "" },
                new[] { "", "", "", "" },
            },
        };

        // The floor: body panels, seats and the heavy pieces, each by its section. Each spot (x, y, along)
        // in the bay frame.
        static readonly float[][] FloorSpots =
        {
            // the body's panels between the lanes, in front, two rows clear of the posts down the middle (the
            // sheds' edges meet at y 0), long side along X
            new[] { 120f, 80f, 0f }, new[] { 205f, 80f, 0f }, new[] { 290f, 80f, 0f }, new[] { 375f, 80f, 0f }, new[] { 460f, 80f, 0f },
            new[] { 160f, -90f, 0f }, new[] { 280f, -90f, 0f }, new[] { 400f, -90f, 0f }, new[] { 520f, -90f, 0f }, new[] { 570f, 80f, 0f },
            // the engine's heavy pieces in front of its shelves
            new[] { 160f, 430f, 0f }, new[] { 290f, 430f, 0f }, new[] { 420f, 430f, 0f },
            // the interior: seats, the rear seat, the dashboard and the subwoofer panel in front of its shelf
            new[] { 540f, 430f, Quarter }, new[] { 620f, 430f, Quarter }, new[] { 700f, 430f, Quarter },
            new[] { 300f, 170f, 0f }, new[] { 450f, 170f, 0f },
            // suspension and steering: beside the Satsuma, past its shelves
            new[] { -380f, 440f, 0f }, new[] { -300f, 440f, 0f }, new[] { -220f, 440f, 0f }, new[] { -150f, 440f, 0f },
            // the timing cover (round, it rolled off its board) by the engine's shelves
            new[] { 100f, 430f, 0f },
            // the four stock rims, lying flat behind the Satsuma's pit
            new[] { -600f, 240f, 0f }, new[] { -600f, 320f, 0f }, new[] { -540f, 160f, 0f }, new[] { -540f, 400f, 0f },
            // free, behind the Satsuma's pit
            new[] { -620f, 160f, 0f }, new[] { -620f, 400f, 0f },
        };

        static readonly string[] FloorParts =
        {
            "door left(Clone)", "door right(Clone)", "fender left(Clone)", "fender right(Clone)", "grille(Clone)",
            "hood(Clone)", "bootlid(Clone)", "bumper front(Clone)", "bumper rear(Clone)", "back panel(Clone)",
            "block(Clone)", "exhaust pipe(Clone)", "fuel tank(Clone)",
            "seat driver(Clone)", "seat passenger(Clone)", "subwoofer panel(Clone)", "seat rear(Clone)", "dashboard(Clone)",
            // round and long: woken on a board they rolled off its open front
            "halfshaft(Clone)", "halfshaft(Clone)", "sub frame(Clone)", "steering column(Clone)",
            "timing cover(Clone)",
            Rim, Rim, Rim, Rim,
        };

        // Free spots past every slot, for parts with nowhere else to go: a grid on the floor behind the
        // pits, between the lanes, then on top of each other there.
        public const float PileX = -680f, PileY = 100f, PileStep = 40f;
        public const int PileColumns = 2, PileRows = 6;

        public static readonly Slot[] Slots;
        static readonly Dictionary<string, List<int>> byName = new Dictionary<string, List<int>>();

        static SatsumaBay()
        {
            var slots = new List<Slot>();
            for (int s = 0; s < Boards.Length; s++)
            {
                var shelf = Shelves[s];
                float ca = (float)Math.Cos(shelf.Along), sa = (float)Math.Sin(shelf.Along);
                for (int b = 0; b < Boards[s].Length; b++)
                {
                    var names = Boards[s][b];
                    var kind = names.Length == 4 ? Kind.Small : Kind.Medium;
                    float step = ShelfWidth / names.Length;
                    for (int k = 0; k < names.Length; k++)
                    {
                        float along = -ShelfWidth / 2 + step * (k + 0.5f);
                        // Clockwise headings: a run along heading a moves (cos a, -sin a) in (x, y).
                        Add(slots, names[k], new Slot
                        {
                            Kind = kind, Shelf = s, Board = b, Along = shelf.Along,
                            X = shelf.X + along * ca, Y = shelf.Y - along * sa, Z = BoardHeights[b],
                        });
                    }
                }
            }
            for (int i = 0; i < FloorSpots.Length; i++)
            {
                var f = FloorSpots[i];
                Add(slots, i < FloorParts.Length ? FloorParts[i] : "", new Slot { Kind = Kind.Floor, Shelf = -1, Board = -1, X = f[0], Y = f[1], Z = 0f, Along = f[2] });
            }
            Slots = slots.ToArray();
        }

        static void Add(List<Slot> slots, string name, Slot slot)
        {
            slot.Index = slots.Count;
            slots.Add(slot);
            if (name.Length == 0) return;
            List<int> list;
            if (!byName.TryGetValue(name, out list)) byName[name] = list = new List<int>();
            list.Add(slot.Index);
        }

        // Whether MSC's object name is one of the Satsuma's parts with slots of its own.
        public static bool Listed(string name) => byName.ContainsKey(Key(name));

        // The Satsuma's stock rims ("wheel_regula", whatever MSC appends to the name) share their slots.
        public const string Rim = "wheel_regula";
        public static bool IsRim(string name) => name != null && name.StartsWith(Rim, StringComparison.Ordinal);
        static string Key(string name) => IsRim(name) ? Rim : name;

        // The slots listed for that part name, in order (empty if none).
        public static IList<int> SlotsFor(string name)
        {
            List<int> list;
            return byName.TryGetValue(Key(name), out list) ? (IList<int>)list : new int[0];
        }

        // The kind of free slot a part of that size takes (meters: its longest extent, and how tall it
        // lies): boards are 0.64 m apart.
        public static Kind KindFor(float longest, float height)
        {
            if (longest <= 0.42f && height <= 0.4f) return Kind.Small;
            if (longest <= 0.9f && height <= 0.4f) return Kind.Medium;
            return Kind.Floor;
        }

        public struct Part
        {
            public string Name;
            public float Longest;  // meters, its longest extent
            public float Height;   // meters, how tall it lies
        }

        public struct Placement
        {
            public int Slot;       // in Slots, -1 when it went on the pile
            public int Pile;       // its place on the pile when Slot is -1
        }

        // Where each part goes: a listed part takes the next of its own slots still free, a part that
        // isn't listed (or a second of one MSC should have only one of) the first free slot of its size
        // or bigger (small, medium, then the floor), and the rest the pile. taken: slots already held
        // (a part already lying there), left as they are. Same parts, same answer.
        public static Placement[] Assign(IList<Part> parts, ICollection<int> taken = null)
        {
            var used = new bool[Slots.Length];
            if (taken != null) foreach (var t in taken) if (t >= 0 && t < used.Length) used[t] = true;
            var result = new Placement[parts.Count];
            var later = new List<int>();
            for (int i = 0; i < parts.Count; i++)
            {
                result[i] = new Placement { Slot = -1, Pile = -1 };
                int slot = -1;
                foreach (var s in SlotsFor(parts[i].Name))
                    if (!used[s]) { slot = s; break; }
                if (slot < 0) { later.Add(i); continue; }
                used[slot] = true;
                result[i].Slot = slot;
            }
            int pile = 0;
            foreach (var i in later)
            {
                int slot = FreeSlot(used, KindFor(parts[i].Longest, parts[i].Height));
                if (slot >= 0)
                {
                    used[slot] = true;
                    result[i].Slot = slot;
                }
                else result[i].Pile = pile++;
            }
            return result;
        }

        // The first slot not listed for any part, free, of that kind or a bigger one.
        static int FreeSlot(bool[] used, Kind kind)
        {
            for (var k = kind; k <= Kind.Floor; k++)
                for (int s = 0; s < Slots.Length; s++)
                    if (!used[s] && Slots[s].Kind == k && !IsListed(s)) return s;
            // Then any free slot of that kind or bigger, listed or not: a part that isn't there leaves its slot.
            for (var k = kind; k <= Kind.Floor; k++)
                for (int s = 0; s < Slots.Length; s++)
                    if (!used[s] && Slots[s].Kind == k) return s;
            return -1;
        }

        static bool IsListed(int slot)
        {
            foreach (var list in byName.Values) if (list.Contains(slot)) return true;
            return false;
        }

        // The pile's spot n (bay frame): a grid on the floor, then stacked, 0.3 m a layer.
        public static void PileSpot(int n, out float x, out float y, out float z)
        {
            int per = PileColumns * PileRows;
            int layer = n / per, at = n % per;
            x = PileX + (at % PileColumns) * PileStep;
            y = PileY - (at / PileColumns) * PileStep;
            z = layer * 21f;
        }

        // Bay frame to Skyrim world: the bay marker's position and heading (radians clockwise from north,
        // the way its +X points).
        public static void ToWorld(float bx, float by, float bz, float mx, float my, float mz, float heading, out float x, out float y, out float z)
        {
            // +X points along heading: (sin h, cos h) in Skyrim's (x east, y north); +Y is 90 degrees
            // counterclockwise from it: (-cos h, sin h).
            float s = (float)Math.Sin(heading), c = (float)Math.Cos(heading);
            x = mx + bx * s - by * c;
            y = my + bx * c + by * s;
            z = mz + bz;
        }
    }
}
