using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SatsumaModelTests
    {
        [Test]
        public void PartsAreTheCopiesTheLooseOnesAndWhatHasARemovalFsm()
        {
            Assert.That(SatsumaModel.IsPart("radiator(xxxxx)", false), "a copy MSC switches on");
            Assert.That(SatsumaModel.IsPart("wiring_coil(xxxxx)", false), "wiring has no Removal FSM");
            Assert.That(SatsumaModel.IsPart("door left(Clone)", true), "a loose part hung on a pivot");
            Assert.That(SatsumaModel.IsPart("wheel_regula", true), "the wheels go by their Removal FSM");
        }

        [Test]
        public void TheBodyAndItsOwnObjectsAreNotParts()
        {
            Assert.That(SatsumaModel.IsPart("car body(xxxxx)", false), Is.False, "the body shell");
            Assert.That(SatsumaModel.IsPart("car body masse(xxxxx)", false), Is.False);
            Assert.That(SatsumaModel.IsPart("pivot_door_left", false), Is.False);
            Assert.That(SatsumaModel.IsPart("trigger_radiator", false), Is.False);
            Assert.That(SatsumaModel.IsPart("panel_door_left2", false), Is.False);
            Assert.That(SatsumaModel.IsPart(null, false), Is.False);
        }

        // A stand-in for MSC's objects: a name and a parent, its FSMs.
        sealed class Node
        {
            public string Name;
            public Node Parent;
            public bool Mesh;
            public string[] Fsms = new string[0];
            public override string ToString() => Name;
        }

        static Node N(string name, Node parent, params string[] fsms) => new Node { Name = name, Parent = parent, Fsms = fsms };
        static Node M(string name, Node parent, params string[] fsms) => new Node { Name = name, Parent = parent, Fsms = fsms, Mesh = true };
        static bool IsPart(Node n) => SatsumaModel.IsPart(n.Name, System.Array.IndexOf(n.Fsms, "Removal") >= 0);
        static bool IsPiece(Node n) => !IsPart(n) && SatsumaModel.IsPiece(n.Fsms, n.Parent != null ? n.Parent.Fsms : null, n.Mesh);
        static Node Owner(Node n, Node car) => SatsumaModel.Owner(n, car, x => x.Parent, IsPart, IsPiece);

        [Test]
        public void BoltsAndWhatThePlayerMovesInsideAPartArePieces()
        {
            Assert.That(SatsumaModel.IsPiece(new string[0], new[] { "Screw" }, true), "a bolt's mesh, which its Screw FSM moves");
            Assert.That(SatsumaModel.IsPiece(new[] { "Screw" }, null, false), Is.False, "BoltPM itself stays put and draws nothing");
            Assert.That(SatsumaModel.IsPiece(new[] { "Paint", "Screw" }, null, true), "a meshed thread, a filler cap");
            Assert.That(SatsumaModel.IsPiece(new[] { "Use" }, null, true), "a seat's back, seattop; the glovebox lid");
            Assert.That(SatsumaModel.IsPiece(new[] { "Knob" }, null, true), "a door's opener");
            Assert.That(SatsumaModel.IsPiece(new[] { "BoltCheck", "Paint" }, null, true), Is.False);
            Assert.That(SatsumaModel.IsPiece(new string[0], new[] { "BoltCheck" }, true), Is.False, "a plain mesh stays with its part");
            Assert.That(SatsumaModel.IsPiece(null, null, true), Is.False);
        }

        [Test]
        public void OnlyABoltsOwnScrewMovesABoltMeshOfALooseItem()
        {
            // The bolts of parts fitted onto a loose engine block are drawn as pieces of their own (ItemLink): the Screw FSM on a BoltPM.
            Assert.That(SatsumaModel.IsBoltScrew("Screw", "BoltPM"));
            Assert.That(SatsumaModel.IsBoltScrew("Screw", "bolt1"));
            Assert.That(SatsumaModel.IsBoltScrew("Screw", "wheel bolt"), "a wheel's nut");
            Assert.That(SatsumaModel.IsBoltScrew("Screw", "OpenCap"), Is.False, "a filler cap's thread turns, but isn't a bolt");
            Assert.That(SatsumaModel.IsBoltScrew("BoltCheck", "BoltPM"), Is.False, "the part's own bolt counter moves nothing");
            Assert.That(SatsumaModel.IsBoltScrew("Screw", null), Is.False);
        }

        [Test]
        public void AnObjectMovedInsideAPartIsToldFromOneThatStayed()
        {
            var at = new Vec3(0.1f, -0.2f, 0.3f);
            var still = new Quat(0f, 0f, 0f, 1f);
            Assert.That(SatsumaModel.Moved(at, still, at, still), Is.False, "never set again");
            Assert.That(SatsumaModel.Moved(at, still, new Vec3(0.1f, -0.2f, 0.301f), still), Is.False, "a millimetre: float noise, not a move");
            Assert.That(SatsumaModel.Moved(at, still, new Vec3(0.1f, -0.2f, 0.31f), still), "a knob pulled out a centimetre (the choke)");
            float half = 10f * (float)System.Math.PI / 180f / 2f;
            var turned = new Quat(0f, 0f, (float)System.Math.Sin(half), (float)System.Math.Cos(half));
            Assert.That(SatsumaModel.Moved(at, still, at, turned), "a needle turned 10 degrees");
            float tiny = 0.2f * (float)System.Math.PI / 180f / 2f;
            Assert.That(SatsumaModel.Moved(at, still, at, new Quat(0f, (float)System.Math.Sin(tiny), 0f, (float)System.Math.Cos(tiny))), Is.False, "0.2 degrees");
            Assert.That(SatsumaModel.Moved(at, still, at, new Quat(0f, 0f, 0f, -1f)), Is.False, "the same rotation, its quaternion negated");
        }

        [Test]
        public void APiecesMeshesAreItsOwnAndThePartKeepsTheRest()
        {
            var car = N("SATSUMA(557kg, 248)", null);
            var pivot = N("pivot_seat_driver", car);
            var seat = N("seat driver(Clone)", pivot, "Removal", "BoltCheck");
            var top = N("seattop", seat, "Use");
            var handle = N("handle", top);
            var bolts = N("Bolts", seat);
            var bolt = N("BoltPM", bolts, "Screw");
            var boltMesh = M("bolt1", bolt);
            var frame = M("mesh", seat);
            Assert.That(Owner(handle, car), Is.SameAs(top), "the seat's back takes its handle with it");
            Assert.That(Owner(top, car), Is.SameAs(top));
            Assert.That(Owner(boltMesh, car), Is.SameAs(boltMesh), "the bolt's mesh, which its Screw moves");
            Assert.That(Owner(bolt, car), Is.SameAs(seat), "BoltPM draws nothing of its own");
            Assert.That(Owner(bolts, car), Is.SameAs(seat), "the Bolts holder is no piece");
            Assert.That(Owner(frame, car), Is.SameAs(seat));
            Assert.That(Owner(seat, car), Is.SameAs(seat));
            Assert.That(SatsumaModel.PartOf(boltMesh, car, x => x.Parent, IsPart), Is.SameAs(seat), "a piece's part");
        }

        [Test]
        public void TheBodysOwnBoltsAndKnobsStayTheBodys()
        {
            var car = N("SATSUMA(557kg, 248)", null);
            var body = N("Body", car);
            var bolt = N("BoltPM", body, "Screw");
            var mesh = M("bolt0", bolt);
            Assert.That(Owner(mesh, car), Is.Null, "its model moves each of its objects itself");
            Assert.That(Owner(bolt, car), Is.Null);
            Assert.That(SatsumaModel.PartOf(mesh, car, x => x.Parent, IsPart), Is.Null);
        }

        [Test]
        public void APartNestedInAPieceIsAPartAndAPartsUseFsmMakesNoPiece()
        {
            var car = N("SATSUMA(557kg, 248)", null);
            var hood = N("hood(Clone)", car, "Removal", "Use", "BoltCheck");
            var block = N("block(xxxxx)", car);
            var holder = N("Handle", block, "Use");
            var head = N("cylinder head(xxxxx)", holder);
            var headBolt = M("bolt3", N("BoltPM", head, "Screw"));
            Assert.That(Owner(hood, car), Is.SameAs(hood), "the hood opens as a part: its own pose");
            Assert.That(Owner(head, car), Is.SameAs(head), "a part is never a piece of another");
            Assert.That(Owner(headBolt, car), Is.SameAs(headBolt));
            Assert.That(SatsumaModel.PartOf(headBolt.Parent, car, x => x.Parent, IsPart), Is.SameAs(head), "a bolt is its nearest part's");
        }

        [Test]
        public void AStockBuildLeavesTheAftermarketChoicesOfAPlaceEmpty()
        {
            foreach (var t in new[] { "trigger_coilspring_rally_rl", "trigger_long_coilspring_rr", "trigger_shock_rally_fl", "trigger_bucket_seat",
                         "trigger_bucket_seat_passenger", "trigger_carburator_racing", "trigger_carburator_su", "trigger_racing",
                         "trigger_racing_muffler", "trigger_exhaust_dual_tip", "trigger_panel_subwoofer" })
                Assert.That(SatsumaModel.IsAftermarketChoice(t), t);
            foreach (var t in new[] { "trigger_coilspring_rl", "trigger_shock_fl", "trigger_seat_driver", "trigger_seat_passenger", "trigger_carburator",
                         "trigger_steel", "trigger_exhaust", "trigger_exhaust_muffler", "trigger_panel_stock", "trigger_steering_wheel",
                         "TriggerWheelFL_New", "trigger_radiator", "trigger_racing_harness" })
                Assert.That(SatsumaModel.IsAftermarketChoice(t), Is.False, t);
            Assert.That(SatsumaModel.IsAftermarketChoice(null), Is.False);
        }

        [Test]
        public void AStockBuildLeavesTheExtrasOff()
        {
            foreach (var t in new[] { "trigger_xmas_lights", "trigger_seat_cover1", "trigger_amplifier", "trigger_subwoofer_left", "trigger_racing_harness",
                         "trigger_extinguisher_holder", "trigger_n2o_holder", "trigger_black_wrap", "trigger_window_grille", "trigger_spoiler",
                         "trigger_rear_spoiler", "trigger_flare_fl", "trigger_sideskirt_l", "trigger_turbo", "trigger_tachometer1",
                         "trigger_extra_gauges", "trigger_fuel_mix_gauge", "trigger_dash_cover", "trigger_wheel_cover", "trigger_radar_buster" })
            {
                Assert.That(SatsumaModel.IsExtra(t), t);
                Assert.That(SatsumaModel.NotStock(t), t);
            }
            // The stock car's own places, the ones "satsuma full" fitted in the playtest among them.
            foreach (var t in new[] { "trigger_seat_driver", "trigger_seat_rear", "trigger_dashboard", "trigger_meters", "trigger_radio", "trigger_clock",
                         "trigger_hubcap", "trigger_mudflap_fl", "trigger_fur_dices", "trigger_headlight_left", "trigger_steering_wheel",
                         "trigger_alternator belt", "trigger_sparkplug1", "trigger_panel_stock", "trigger_regplate_front", "TriggerWheelFL_New",
                         "trigger_exhaust_muffler", "trigger_wishbone_fl" })
                Assert.That(SatsumaModel.NotStock(t), Is.False, t);
            Assert.That(SatsumaModel.NotStock("trigger_carburator_racing"), "an aftermarket choice too");
            Assert.That(SatsumaModel.IsExtra(null), Is.False);
        }

        [Test]
        public void BoltsAreBoltsNotAFillerCapsThread()
        {
            Assert.That(SatsumaModel.IsBolt("BoltPM"));
            Assert.That(SatsumaModel.IsBolt("OpenCap"), Is.False);
            Assert.That(SatsumaModel.IsBolt(null), Is.False);
        }

        [Test]
        public void ABuildTurnsInBoltsSparkPlugsAndTheOilFilter()
        {
            Assert.That(SatsumaModel.IsTightened("BoltPM"));
            Assert.That(SatsumaModel.IsTightened("spark plug(Clone)"), "left at 0 they misfired and the engine stalled pulling away");
            Assert.That(SatsumaModel.IsTightened("oil filter(Clone)"));
            Assert.That(SatsumaModel.IsTightened("OpenCap"), Is.False);
            Assert.That(SatsumaModel.IsTightened("throttle linkage(xxxxx)"), Is.False, "an adjustment, not a fastener");
            Assert.That(SatsumaModel.IsTightened(null), Is.False);
        }

        [Test]
        public void HalfBuiltPutsOnEachTriggerOnce()
        {
            Assert.That(SatsumaModel.HalfBuilt, Is.Unique);
            Assert.That(SatsumaModel.HalfBuilt, Has.All.StartsWith("trigger_"));
        }
    }
}
