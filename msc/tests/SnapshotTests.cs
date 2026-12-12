using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using PerkeleRim.Protocol;

namespace PerkeleRim.Tests
{
    public class SnapshotTests
    {
        string root;

        [SetUp]
        public void MakeRoot()
        {
            root = Path.Combine(Path.GetTempPath(), "PerkeleRim.Snapshot." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void RemoveRoot() => Directory.Delete(root, true);

        [Test]
        public void PayloadCarriesKeyThenUtf8Path()
        {
            var payload = Snapshot.Encode(0x123456789ABCDEF0ul, @"C:\Saves\PerkeleRim\Päivi");
            Assert.That(BitConverter.ToUInt64(payload, 0), Is.EqualTo(0x123456789ABCDEF0ul));
            Assert.That(BitConverter.ToUInt32(payload, 8), Is.EqualTo(26u));  // ä is two bytes
            Assert.That(Snapshot.Decode(payload, payload.Length, out var key, out var path), Is.True);
            Assert.That(key, Is.EqualTo(0x123456789ABCDEF0ul));
            Assert.That(path, Is.EqualTo(@"C:\Saves\PerkeleRim\Päivi"));
        }

        [Test]
        public void MalformedPayloadsAreRefused()
        {
            Assert.That(Snapshot.Encode(0, "x"), Is.Null);
            Assert.That(Snapshot.Encode(1, new string('a', (int)Wire.MscSnapshotPathMax + 1)), Is.Null);
            var payload = Snapshot.Encode(5, "folder");
            Assert.That(Snapshot.Decode(payload, 8, out _, out _), Is.False);
            Assert.That(Snapshot.Decode(payload, payload.Length - 1, out _, out _), Is.False);
            var zero = (byte[])payload.Clone();
            Array.Clear(zero, 0, 8);
            Assert.That(Snapshot.Decode(zero, zero.Length, out _, out _), Is.False);
        }

        static Snapshot Sample()
        {
            var s = new Snapshot { Key = 0xFEDCBA9876543210ul, World = true };
            s.Globals.Add(new Snapshot.Global { Kind = 'f', Name = "PlayerThirst", Value = 12.345678f });
            s.Globals.Add(new Snapshot.Global { Kind = 'i', Name = "PlayerCigarettes", Value = 7 });
            s.Globals.Add(new Snapshot.Global { Kind = 'b', Name = "PlayerHelmet", Value = 1 });
            s.Fsms.Add(new Snapshot.FsmValue { Path = "MAP/SUN/Pivot/SUN", Fsm = "Color", Kind = 's', Name = "18-20" });
            s.Fsms.Add(new Snapshot.FsmValue { Path = "MAP/SUN/Pivot", Fsm = "Rotation", Kind = 'f', Name = "Rotation", Value = 60.25f });
            s.Vehicles.Add(new Snapshot.Body
            {
                Name = "HAYOSIKO(1500kg, 250)",
                Position = new Vec3(15170.5f, -14516.25f, 3021f),
                Rotation = new Quat(0.1f, 0.7f, -0.05f, 0.7f),
                Velocity = new Vec3(3f, -0.5f, 12.75f),
                Angular = new Vec3(0f, 0.25f, 0f),
                Fuel = 41.5f,
                Driven = true,
            });
            s.Items.Add(new Snapshot.Body { Id = -12345, Name = "beer case(itemx)", Position = new Vec3(1, 2, 3), Rotation = new Quat(0, 0, 0, 1), Bottles = 18 });
            s.Items.Add(new Snapshot.Body { Id = 678, Name = "sausages(itemx)", Rotation = new Quat(0, 0, 0, 1) });
            return s;
        }

        [Test]
        public void TextKeepsEveryValueExactly()
        {
            var w = new StringWriter();
            Sample().Write(w);
            var s = Snapshot.Read(new StringReader(w.ToString()));

            Assert.That(s, Is.Not.Null);
            Assert.That(s.Key, Is.EqualTo(0xFEDCBA9876543210ul));
            Assert.That(s.World, Is.True);
            Assert.That(s.Globals.Count, Is.EqualTo(3));
            Assert.That(s.Globals[0].Kind, Is.EqualTo('f'));
            Assert.That((float)s.Globals[0].Value, Is.EqualTo(12.345678f));
            Assert.That(s.Globals[1].Name, Is.EqualTo("PlayerCigarettes"));
            Assert.That(s.Globals[1].Value, Is.EqualTo(7));
            Assert.That(s.Fsms.Count, Is.EqualTo(2));
            Assert.That(s.Fsms[0].Path, Is.EqualTo("MAP/SUN/Pivot/SUN"));
            Assert.That(s.Fsms[0].Kind, Is.EqualTo('s'));
            Assert.That(s.Fsms[0].Name, Is.EqualTo("18-20"));
            Assert.That(s.Fsms[1].Fsm, Is.EqualTo("Rotation"));
            Assert.That((float)s.Fsms[1].Value, Is.EqualTo(60.25f));
            var v = s.Vehicles[0];
            Assert.That(v.Name, Is.EqualTo("HAYOSIKO(1500kg, 250)"));
            Assert.That(v.Position.y, Is.EqualTo(-14516.25f));
            Assert.That(v.Rotation.y, Is.EqualTo(0.7f));
            Assert.That(v.Velocity.z, Is.EqualTo(12.75f));
            Assert.That(v.Angular.y, Is.EqualTo(0.25f));
            Assert.That(v.Fuel, Is.EqualTo(41.5f));
            Assert.That(v.Driven, Is.True);
            Assert.That(s.Items.Count, Is.EqualTo(2));
            Assert.That(s.Items[0].Id, Is.EqualTo(-12345));
            Assert.That(s.Items[0].Name, Is.EqualTo("beer case(itemx)"));
            Assert.That(s.Items[0].Bottles, Is.EqualTo(18));
            Assert.That(s.Items[1].Bottles, Is.EqualTo(-1));
            Assert.That(s.HungParts, Is.Empty);
            Assert.That(s.Run, Is.Empty);  // an older snapshot: no run, so no refit
        }

        [Test]
        public void HungPartsKeepTheirIdNameAndTightness()
        {
            var s = new Snapshot { Key = 1, World = true, Run = "5f2e" };
            s.HungParts.Add(new Snapshot.Hung { Id = -4242, Name = "exhaust muffler(Clone)", Tight = true });
            s.HungParts.Add(new Snapshot.Hung { Id = 99, Name = "door left(Clone)" });
            var w = new StringWriter();
            s.Write(w);
            var loaded = Snapshot.Read(new StringReader(w.ToString()));
            Assert.That(loaded.HungParts.Count, Is.EqualTo(2));
            Assert.That(loaded.HungParts[0].Id, Is.EqualTo(-4242));
            Assert.That(loaded.HungParts[0].Name, Is.EqualTo("exhaust muffler(Clone)"));
            Assert.That(loaded.HungParts[0].Tight, Is.True);
            Assert.That(loaded.HungParts[1].Tight, Is.False);
            Assert.That(loaded.Run, Is.EqualTo("5f2e"));
        }

        [Test]
        public void OnlyHungPartsLooseNowFellOff()
        {
            // The playtest: the muffler's joint broke after the save, the door is still on, the battery's body is gone.
            var saved = new List<Snapshot.Hung>
            {
                new Snapshot.Hung { Id = 1, Name = "exhaust muffler(Clone)", Tight = true },
                new Snapshot.Hung { Id = 2, Name = "door left(Clone)" },
                new Snapshot.Hung { Id = 3, Name = "battery(Clone)" },
            };
            var now = new Dictionary<int, bool> { { 1, false }, { 2, true } };
            var off = Snapshot.FellOff(saved, id => now.ContainsKey(id) ? now[id] : (bool?)null);
            Assert.That(off.Count, Is.EqualTo(1));
            Assert.That(off[0].Name, Is.EqualTo("exhaust muffler(Clone)"));
        }

        [Test]
        public void OnlyALooseBodyOfTheSavedNameFellOff()
        {
            // Saved with the engine in, hoisted out since: the block on the hook and the head bolted to it aren't loose.
            Assert.That(Snapshot.OnCarNow(true, true, false), Is.True);
            Assert.That(Snapshot.OnCarNow(true, true, true), Is.False);  // the muffler on the floor
            Assert.That(Snapshot.OnCarNow(false, false, false), Is.Null);  // gone
            Assert.That(Snapshot.OnCarNow(true, false, true), Is.Null);  // another object under that id now
            var saved = new List<Snapshot.Hung>
            {
                new Snapshot.Hung { Id = 1, Name = "block(Clone)", Tight = true },
                new Snapshot.Hung { Id = 2, Name = "cylinder head(Clone)", Tight = true },
                new Snapshot.Hung { Id = 3, Name = "exhaust muffler(Clone)", Tight = true },
            };
            var loose = new Dictionary<int, bool> { { 1, false }, { 2, false }, { 3, true } };
            var off = Snapshot.FellOff(saved, id => Snapshot.OnCarNow(true, true, loose[id]));
            Assert.That(off.ConvertAll(h => h.Name), Is.EqualTo(new List<string> { "exhaust muffler(Clone)" }));
        }

        [Test]
        public void NoFuelStaysNoFuel()
        {
            var s = new Snapshot { Key = 1 };
            s.Vehicles.Add(new Snapshot.Body { Name = "JONNEZ ES(Clone)" });
            var w = new StringWriter();
            s.Write(w);
            Assert.That(float.IsNaN(Snapshot.Read(new StringReader(w.ToString())).Vehicles[0].Fuel), Is.True);
        }

        [Test]
        public void VehicleKeepsTheSpaceItWasLeftIn()
        {
            var s = new Snapshot { Key = 1 };
            s.Vehicles.Add(new Snapshot.Body { Name = "HAYOSIKO(1500kg, 250)", InSpace = true, Worldspace = 0x3C, Cell = 0 });
            s.Vehicles.Add(new Snapshot.Body { Name = "JONNEZ ES(Clone)", InSpace = true, Worldspace = 0, Cell = 0x165A3 });
            var w = new StringWriter();
            s.Write(w);
            var back = Snapshot.Read(new StringReader(w.ToString()));
            Assert.That(back.Vehicles[0].InSpace, Is.True);
            Assert.That(back.Vehicles[0].Worldspace, Is.EqualTo(0x3Cu));
            Assert.That(back.Vehicles[1].Cell, Is.EqualTo(0x165A3u));
        }

        [Test]
        public void OlderVehicleLinesHaveNoSpace()
        {
            var s = new Snapshot { Key = 1 };
            s.Vehicles.Add(new Snapshot.Body { Name = "HAYOSIKO(1500kg, 250)", Driven = true });
            var w = new StringWriter();
            s.Write(w);
            var v = Snapshot.Read(new StringReader(w.ToString())).Vehicles[0];
            Assert.That(v.InSpace, Is.False);
            Assert.That(v.Driven, Is.True);
        }

        [Test]
        public void EngineAndParkingBrakeComeBackOnTheirVehicle()
        {
            var s = new Snapshot { Key = 1 };
            s.Vehicles.Add(new Snapshot.Body { Name = "HAYOSIKO(1500kg, 250)", Engine = 0, Handbrake = 1 });
            s.Vehicles.Add(new Snapshot.Body { Name = "SATSUMA(557kg, 248)", Engine = 1, Handbrake = -1 });
            s.Vehicles.Add(new Snapshot.Body { Name = "JONNEZ ES(Clone)" });  // neither known: no engine line
            var w = new StringWriter();
            s.Write(w);
            Assert.That(w.ToString(), Does.Not.Contain("engine\tJONNEZ"));
            var back = Snapshot.Read(new StringReader(w.ToString()));
            Assert.That(back.Vehicles[0].Engine, Is.EqualTo(0));
            Assert.That(back.Vehicles[0].Handbrake, Is.EqualTo(1));
            Assert.That(back.Vehicles[1].Engine, Is.EqualTo(1));
            Assert.That(back.Vehicles[1].Handbrake, Is.EqualTo(-1));
            Assert.That(back.Vehicles[2].Engine, Is.EqualTo(-1));
        }

        [Test]
        public void AnEngineLineFindsItsVehicleWhereverItIs()
        {
            var text = "PerkeleRim snapshot 1\nkey\t2A\nengine\tHAYOSIKO\t1\t0\nengine\tGHOST\t0\t1\nengine\tHAYOSIKO\tx\t1\n" +
                "vehicle\tHAYOSIKO\t1\t2\t3\t0\t0\t0\t1\t0\t0\t0\t0\t0\t0\t10\t0\n";
            var s = Snapshot.Read(new StringReader(text));
            Assert.That(s.Vehicles.Count, Is.EqualTo(1));
            Assert.That(s.Vehicles[0].Engine, Is.EqualTo(1));  // the damaged line after it is skipped, not taken
            Assert.That(s.Vehicles[0].Handbrake, Is.EqualTo(0));
        }

        [Test]
        public void TheRadioComesBackOnItsVehicle()
        {
            var s = new Snapshot { Key = 1 };
            s.Vehicles.Add(new Snapshot.Body { Name = "HAYOSIKO(1500kg, 250)", Radio = 0.3f, RadioTune = 0.091f });
            s.Vehicles.Add(new Snapshot.Body { Name = "KEKMET(350-400psi)", Radio = 0f, RadioTune = 0.071f });
            s.Vehicles.Add(new Snapshot.Body { Name = "JONNEZ ES(Clone)" });  // no radio: no radio line
            var w = new StringWriter();
            s.Write(w);
            Assert.That(w.ToString(), Does.Not.Contain("radio\tJONNEZ"));
            var back = Snapshot.Read(new StringReader(w.ToString()));
            Assert.That(back.Vehicles[0].Radio, Is.EqualTo(0.3f));
            Assert.That(back.Vehicles[0].RadioTune, Is.EqualTo(0.091f));
            Assert.That(back.Vehicles[1].Radio, Is.EqualTo(0f));
            Assert.That(back.Vehicles[1].RadioTune, Is.EqualTo(0.071f));
            Assert.That(back.Vehicles[2].Radio, Is.EqualTo(-1f));
            Assert.That(float.IsNaN(back.Vehicles[2].RadioTune), Is.True);
        }

        [Test]
        public void AnOlderSnapshotHasNoRadioAndADamagedRadioLineIsSkipped()
        {
            var text = "PerkeleRim snapshot 1\nkey\t2A\nengine\tHAYOSIKO\t1\t0\n" +
                "vehicle\tHAYOSIKO\t1\t2\t3\t0\t0\t0\t1\t0\t0\t0\t0\t0\t0\t10\t0\n";
            var s = Snapshot.Read(new StringReader(text));
            Assert.That(s.Vehicles[0].Engine, Is.EqualTo(1));
            Assert.That(s.Vehicles[0].Radio, Is.EqualTo(-1f));
            s = Snapshot.Read(new StringReader(text + "radio\tHAYOSIKO\t0.5\tx\nradio\tHAYOSIKO\t-1\t0.09\nradio\tGHOST\t0.5\t0.09\n"));
            Assert.That(s.Vehicles.Count, Is.EqualTo(1));
            Assert.That(s.Vehicles[0].Radio, Is.EqualTo(-1f));
        }

        [Test]
        public void TheSatsumaBuildKeepsItsPartsAndBoltStages()
        {
            var s = new Snapshot { Key = 1, Run = "ab", Build = true };
            s.Parts.Add("Chassis/sub frame(xxxxx)");
            s.Parts.Add("Wheels/wheel(Clone)#2");
            s.Bolts.Add(new Snapshot.BoltStage { Path = "Chassis/sub frame(xxxxx)/Bolts/bolt", Stage = 8 });
            s.Bolts.Add(new Snapshot.BoltStage { Path = "Chassis/sub frame(xxxxx)/Bolts/bolt#2", Stage = 3 });
            var w = new StringWriter();
            s.Write(w);
            var back = Snapshot.Read(new StringReader(w.ToString()));
            Assert.That(back.Build, Is.True);
            Assert.That(back.Parts, Is.EqualTo(new[] { "Chassis/sub frame(xxxxx)", "Wheels/wheel(Clone)#2" }));
            Assert.That(back.Bolts.Count, Is.EqualTo(2));
            Assert.That(back.Bolts[1].Path, Is.EqualTo("Chassis/sub frame(xxxxx)/Bolts/bolt#2"));
            Assert.That(back.Bolts[1].Stage, Is.EqualTo(3));
        }

        [Test]
        public void ASaveWhileSkyrimHasThePlayerStillKeepsAHeldBuild()
        {
            // World false (no vehicles or items), but a restore from another run still waiting: its build and run stay.
            var s = new Snapshot { Key = 1, World = false, Run = "ab", Build = true };
            s.Parts.Add("Chassis/sub frame(xxxxx)");
            s.Bolts.Add(new Snapshot.BoltStage { Path = "Chassis/sub frame(xxxxx)/Bolts/bolt", Stage = 8 });
            var w = new StringWriter();
            s.Write(w);
            var back = Snapshot.Read(new StringReader(w.ToString()));
            Assert.That(back.World, Is.False);
            Assert.That(back.Vehicles, Is.Empty);
            Assert.That(back.Run, Is.EqualTo("ab"));
            Assert.That(back.Build, Is.True);
            Assert.That(back.Parts, Is.EqualTo(new[] { "Chassis/sub frame(xxxxx)" }));
            Assert.That(back.Bolts[0].Stage, Is.EqualTo(8));
        }

        [Test]
        public void AnOlderSnapshotHasNoBuildAndNoEngine()
        {
            var text = "PerkeleRim snapshot 1\nkey\t2A\nrun\tab\nhung\t5\tdoor left(Clone)\t1\n" +
                "vehicle\tHAYOSIKO\t1\t2\t3\t0\t0\t0\t1\t0\t0\t0\t0\t0\t0\t10\t0\n";
            var s = Snapshot.Read(new StringReader(text));
            Assert.That(s.Build, Is.False);
            Assert.That(s.Parts, Is.Empty);
            Assert.That(s.Bolts, Is.Empty);
            Assert.That(s.HungParts.Count, Is.EqualTo(1));
            Assert.That(s.Vehicles[0].Engine, Is.EqualTo(-1));
            Assert.That(s.Vehicles[0].Handbrake, Is.EqualTo(-1));
        }

        [Test]
        public void TheSatsumaOnItsStandStaysOnItAndAnOlderSnapshotHasNone()
        {
            var s = new Snapshot { Key = 1, World = true, Stand = true };
            var w = new StringWriter();
            s.Write(w);
            Assert.That(w.ToString(), Does.Contain("stand\t1"));
            Assert.That(Snapshot.Read(new StringReader(w.ToString())).Stand, Is.True);
            w = new StringWriter();
            new Snapshot { Key = 1, World = true }.Write(w);
            Assert.That(w.ToString(), Does.Not.Contain("stand"));
            Assert.That(Snapshot.Read(new StringReader(w.ToString())).Stand, Is.False);
            Assert.That(Snapshot.Read(new StringReader("PerkeleRim snapshot 1\nkey\t2A\nstand\t0\n")).Stand, Is.False);
            Assert.That(Snapshot.Read(new StringReader("PerkeleRim snapshot 1\nkey\t2A\nstand\n")).Stand, Is.False);
        }

        [Test]
        public void ADamagedBuildIsNotPutBack()
        {
            var text = "PerkeleRim snapshot 1\nkey\t2A\nbuild\t1\npart\t\npart\ta(xxxxx)\nbolt\ta(xxxxx)/bolt\tloose\nbolt\ta(xxxxx)/bolt#2\t8\nbolt\t\t4\n";
            var s = Snapshot.Read(new StringReader(text));
            Assert.That(s.Key, Is.EqualTo(0x2Aul));
            Assert.That(s.Build, Is.False);
            Assert.That(s.Parts, Is.Empty);
            Assert.That(s.Bolts, Is.Empty);
        }

        [Test]
        public void ADamagedBoltStageAloneStopsTheBuildToo()
        {
            var text = "PerkeleRim snapshot 1\nkey\t2A\nbuild\t1\npart\ta(xxxxx)\nbolt\ta(xxxxx)/bolt\tloose\n";
            Assert.That(Snapshot.Read(new StringReader(text)).Build, Is.False);
        }

        [Test]
        public void DamagedLinesAreSkippedAndOthersKept()
        {
            var text = "PerkeleRim snapshot 1\nkey\t2A\nglobal\tf\tPlayerMoney\tlots\nglobal\tf\tPlayerHunger\t5\nsomething new\t1\nitem\t1\tshort\n";
            var s = Snapshot.Read(new StringReader(text));
            Assert.That(s.Key, Is.EqualTo(0x2Aul));
            Assert.That(s.Globals.Count, Is.EqualTo(1));
            Assert.That(s.Globals[0].Name, Is.EqualTo("PlayerHunger"));
            Assert.That(s.Items, Is.Empty);
        }

        [Test]
        public void NotASnapshotWithoutHeaderOrKey()
        {
            Assert.That(Snapshot.Read(new StringReader("hello\nkey\t2A\n")), Is.Null);
            Assert.That(Snapshot.Read(new StringReader("PerkeleRim snapshot 1\nworld\t1\n")), Is.Null);
            Assert.That(Snapshot.Read(new StringReader("")), Is.Null);
        }

        [Test]
        public void StoreReplacesAndLoadReadsBack()
        {
            string folder = Path.Combine(root, "Saves", "Quicksave0");
            var first = new Snapshot { Key = 1 };
            first.Store(folder);
            var second = Sample();
            second.Store(folder);

            var loaded = Snapshot.Load(folder);
            Assert.That(loaded.Key, Is.EqualTo(second.Key));
            Assert.That(loaded.Items.Count, Is.EqualTo(2));
            Assert.That(Directory.GetFiles(folder), Has.Length.EqualTo(1));  // no .tmp left over
        }

        [Test]
        public void NothingToLoadWithoutAFile()
        {
            Assert.That(Snapshot.Load(Path.Combine(root, "missing")), Is.Null);
            File.WriteAllText(Path.Combine(root, Snapshot.FileName), "not a snapshot");
            Assert.That(Snapshot.Load(root), Is.Null);
        }
    }
}
