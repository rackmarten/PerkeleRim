#nullable disable  // esp-gen compiles this file too, with nullable checks on
using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // The Satsuma bay next to the garage near Whiterun: where its pieces stand (tools/esp-gen builds them
    // from this, linking this file) and where each of the Satsuma's loose parts goes (MSC's GarageMover
    // puts them there). One layout for both, in the bay's own frame: Skyrim units (70 a meter), origin on
    // the bay's floor in its middle (the bay marker Skyrim sends), +X out of the open front, +Y to the left
    // seen from inside looking out (away from the garage), Z up from the floor. Unity-free, so the tests
    // cover the slot map.
    public static class SatsumaBay
    {
        // ---- The hall (vanilla Skyrim pieces, by EditorID) ----

        // A long open hall of two farm sheds end to end on a raised stone floor: the back half (-X) is the
        // car's, its body standing on its wheels over an inspection pit, the front half (+X, open) the
        // workshop. The floor stands high enough above the ground that the landscape's grass never shows
        // through it, nor through the pit's floor (tools/esp-gen picks the height from the terrain).

        // The floor: light stone tiles (256 square, their top at their origin) in two rows along X, one
        // each side of a strip PitHalfWidth wide down the middle. Under the car that strip is the pit;
        // elsewhere a row of tiles ChannelDrop lower fills it (a shallow channel), so no two tiles ever
        // overlap at one height.
        public const string FloorPiece = "WRTempIntFloorMid01";
        public const float Tile = 256f;
        public const int TilesX = 6;
        public const float FloorHalfX = Tile * TilesX / 2f;      // 768
        public const float PitHalfWidth = 30f;                    // the strip, and the pit: 0.86 m wide
        public const float FloorHalfY = PitHalfWidth + Tile;      // 286
        public const float ChannelDrop = 4f;

        // The pit: two tiles long, from the floor's second tile line to its middle, PitDepth deep, a plank
        // ramp down into it at its back end (-X), the car over its front part.
        public const float PitX0 = -FloorHalfX + Tile, PitX1 = 0f;  // x -512..0
        public const float PitDepth = 105f;                          // 1.5 m
        // The ramp into the pit (RTDockRamp01: 445 long, its plank top 19 above its origin), tilted so its
        // upper end meets the floor at PitX0; its lower part runs on under the pit's floor.
        public const float PitRampPitch = (float)(Math.PI / 6);

        // The hall's walls: their inner faces (the shelves stand against them).
        public const float WallY = 223f, BackWallX = -759f;

        // CommonShelf01: 134 wide (along its local X), 54 deep, boards at these heights above its origin
        // (measured on the island in game: the top at 153 and three below).
        public const string ShelfPiece = "CommonShelf01";
        public const float ShelfWidth = 134f;
        public const float ShelfDepth = 54f;
        public static readonly float[] BoardHeights = { 18f, 63f, 108f, 153f };

        // The sections: shelves grouped by the car's systems, each with a sign on its stretch of wall.
        public enum Section { Engine, Body, Suspension, Electrics, Interior }
        public static readonly string[] SectionNames = { "Engine", "Body", "Suspension and steering", "Wiring and electrics", "Interior" };

        // The shelves, against the side walls, facing into the hall. Along is also the rotation esp-gen
        // places the shelf with (at 0 its width runs along +X and its open front faces -Y; seen in game):
        // 0 on the far wall (+Y), half a turn on the near one (-Y, toward the garage).
        public struct Shelf
        {
            public float X, Y;      // its middle, bay frame
            public float Along;     // radians: the way its width runs (its local +X), clockwise from the bay's +X
            public Section Section;
            public Shelf(float x, float y, float along, Section section = Section.Engine) { X = x; Y = y; Along = along; Section = section; }
        }

        const float Quarter = (float)(Math.PI / 2), Half = (float)Math.PI;
        public const float ShelfY = WallY - 30f;  // 193: its back 3 off the wall
        public static readonly Shelf[] Shelves =
        {
            // the workshop's far wall: the engine, then the interior's small parts
            new Shelf(40f, ShelfY, 0f, Section.Engine), new Shelf(190f, ShelfY, 0f, Section.Engine), new Shelf(340f, ShelfY, 0f, Section.Engine),
            new Shelf(490f, ShelfY, 0f, Section.Interior),
            // the car's far wall: suspension, brakes and steering
            new Shelf(-640f, ShelfY, 0f, Section.Suspension), new Shelf(-490f, ShelfY, 0f, Section.Suspension),
            // the car's near wall: wiring and electrics (the rest of that wall is the floor jack's)
            new Shelf(-640f, -ShelfY, Half, Section.Electrics),
            // the workshop's near wall: the body's small parts (its panels lie on the floor beside it)
            new Shelf(40f, -ShelfY, Half, Section.Body),
        };

        // The signs: an activator each, named after its section, on a hanging shop sign's model, flat
        // against the wall over its section's floor or beside its shelves, hanging from the wall's top.
        public struct Sign
        {
            public Section Section;
            public float X;         // where along the wall its board starts (it runs SignLength toward +X)
            public float Side;      // +1 the far wall, -1 the near one
            public Sign(Section section, float x, float side) { Section = section; X = x; Side = side; }
        }
        public const string SignModelFrom = "SignWRBlacksmith01";
        public const float SignTop = 192f, SignLength = 98f, SignDrop = 98f;
        public static readonly Sign[] Signs =
        {
            new Sign(Section.Engine, -130f, 1f), new Sign(Section.Interior, 560f, 1f), new Sign(Section.Suspension, -400f, 1f),
            new Sign(Section.Electrics, -550f, -1f), new Sign(Section.Body, 250f, -1f),
        };

        // Lanterns hanging from the roof (CaveLamp02: hangs 87 below and above its origin), each with a
        // light: two over the car, one over each section; and a light (no lantern) down in the pit.
        public const string LampPiece = "CaveLamp02";
        public const string LightBase = "SLightCandleStreet01";
        public static readonly float[][] Lamps =  // x, y, and z above the floor of the lantern's origin
        {
            new[] { -170f, 0f, 250f }, new[] { -50f, 0f, 250f },
            new[] { 190f, 110f, 240f }, new[] { 560f, 110f, 240f }, new[] { -565f, 110f, 240f },
            new[] { -565f, -110f, 240f }, new[] { 250f, -110f, 240f },
        };
        public const float LampFlame = -30f;  // the light, from the lantern's origin
        public const float LampRadius = 520f;
        public static readonly float[] PitLight = { -200f, 0f, -60f };
        public const float PitLightRadius = 260f;

        // The car: over the pit's front part, nose toward +X (out of the open front) and just past the pit's end (so
        // a radiator is reached from the floor), standing on its own wheels either side of the pit (or, bare, on its sills).
        public const float BodyX = -110f, BodyY = 0f;  // the body's middle: the car spans x -240..20, its nose past the pit's end
        public const float BodyHalfLength = 130f, BodyHalfWidth = 56f;
        public const float WheelX = 84f, WheelY = 46f;  // its wheels from its middle: half the wheelbase, half the track

        // Room kept free for the floor jack (beside the car, on its near side) and the engine hoist (in
        // front of its nose): no slot, shelf or pile in it. x0, y0, x1, y1.
        public static readonly float[] JackRoom = { -330f, -160f, -50f, -60f };
        public static readonly float[] HoistRoom = { 30f, -60f, 210f, 60f };

        // MSC's spanner set (ITEMS/spanner set(itemx)) on the floor by the car's nose: MSC takes a
        // wrench's size from it while it lies open, so bolting the Satsuma needs it at hand.
        public const float ToolX = -20f, ToolY = -110f;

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

        // The floor jack in its room beside the car, its handle toward the open front; the engine hoist in its
        // room in front of the nose, its arm toward the car.
        public const float JackX = -190f, JackY = -110f, JackAlong = 0f;
        public const float HoistX = 180f, HoistY = 0f, HoistAlong = Half;

        public static readonly Tool[] Tools =
        {
            new Tool("spanner set(itemx)", ToolX, ToolY, 0f, false, 0f),
            new Tool("floor jack(itemx)", JackX, JackY, JackAlong, true, 0f),
            new Tool("motor hoist(itemx)", HoistX, HoistY, HoistAlong, true, -90f),
        };

        public static int ToolIndex(string name)
        {
            for (int i = 0; i < Tools.Length; i++)
                if (Tools[i].Name == name) return i;
            return -1;
        }

        // The garage board: an activator (Skyrim's war map, CivilWarMap01: 136 x 100, flat) lying on a low
        // table (CommonShelf04: 134 x 54, 63 tall) at the front end of the near wall, long side along X.
        public const string TablePiece = "CommonShelf04";
        public const string BoardStatic = "CivilWarMap01";  // its model is the board's
        public const float TableX = 610f, TableY = -ShelfY, TableTop = 63f;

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
                new[] { "timing chain(Clone)", "timing cover(Clone)", "drive gear(Clone)", "engine plate(Clone)" },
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
            // the body's panels along the workshop's near wall, two rows, long side along X
            new[] { 150f, -150f, 0f }, new[] { 235f, -150f, 0f }, new[] { 320f, -150f, 0f }, new[] { 405f, -150f, 0f }, new[] { 490f, -150f, 0f },
            new[] { 250f, -75f, 0f }, new[] { 350f, -75f, 0f }, new[] { 450f, -75f, 0f }, new[] { 550f, -75f, 0f }, new[] { 650f, -75f, 0f },
            // the engine's heavy pieces in front of its shelves
            new[] { 60f, 110f, 0f }, new[] { 210f, 110f, 0f }, new[] { 360f, 110f, 0f },
            // the interior: seats against the far wall past its shelf, the rear seat and the dashboard in front
            new[] { 600f, 175f, Quarter }, new[] { 665f, 175f, Quarter }, new[] { 730f, 175f, Quarter },
            new[] { 470f, 90f, 0f }, new[] { 620f, 90f, 0f },
            // suspension and steering: on the car's far side, past its shelves
            new[] { -380f, 150f, 0f }, new[] { -290f, 150f, 0f }, new[] { -195f, 150f, 0f }, new[] { -100f, 150f, 0f },
            // free, behind the pit
            new[] { -600f, -100f, 0f }, new[] { -600f, 100f, 0f },
        };

        static readonly string[] FloorParts =
        {
            "door left(Clone)", "door right(Clone)", "fender left(Clone)", "fender right(Clone)", "grille(Clone)",
            "hood(Clone)", "bootlid(Clone)", "bumper front(Clone)", "bumper rear(Clone)", "back panel(Clone)",
            "block(Clone)", "exhaust pipe(Clone)", "fuel tank(Clone)",
            "seat driver(Clone)", "seat passenger(Clone)", "subwoofer panel(Clone)", "seat rear(Clone)", "dashboard(Clone)",
            // round and long: woken on a board they rolled off its open front
            "halfshaft(Clone)", "halfshaft(Clone)", "sub frame(Clone)", "steering column(Clone)",
        };

        // Free spots past every slot, for parts with nowhere else to go: a grid on the floor behind the
        // pit, between the back shelves, then on top of each other there.
        public const float PileX = -720f, PileY = 100f, PileStep = 40f;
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
        public static bool Listed(string name) => byName.ContainsKey(name);

        // The slots listed for that part name, in order (empty if none).
        public static IList<int> SlotsFor(string name)
        {
            List<int> list;
            return byName.TryGetValue(name, out list) ? (IList<int>)list : new int[0];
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
