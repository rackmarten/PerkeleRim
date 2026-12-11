using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using NUnit.Framework;
using PerkeleRim.Protocol;

namespace PerkeleRim.Tests
{
    // Mirrors protocol/tests/cpp/test_link.cpp: both ends in one process, each test on its own section.
    public unsafe class LinkTests
    {
        static int counter;

        static string UniqueName() =>
            @"Local\PerkeleRim.CsTest." + Environment.ProcessId + "." + Interlocked.Increment(ref counter);

        sealed class Pair : IDisposable
        {
            public readonly string Name = UniqueName();
            public readonly List<string> SkyrimLog = new List<string>(), MscLog = new List<string>();
            public Link Skyrim, Msc;
            public ulong Now = 1000;

            public Pair()
            {
                Skyrim = new Link(Side.Skyrim, SkyrimLog.Add, Name);
                Msc = new Link(Side.Msc, MscLog.Add, Name);
            }

            public void Tick(int times = 1)
            {
                for (int i = 0; i < times; i++)
                {
                    Now += 50;
                    Skyrim?.Tick(Now);
                    Msc?.Tick(Now);
                }
            }

            public void Dispose()
            {
                Skyrim?.Dispose();
                Msc?.Dispose();
            }
        }

        static bool Has(List<string> log, string needle) => log.Any(l => l.Contains(needle));

        [Test]
        public void ComesUpOnceBothSidesTick()
        {
            using var p = new Pair();
            p.Tick(1);
            Assert.That(p.Skyrim.IsUp, Is.False);
            p.Tick(2);
            Assert.That(p.Skyrim.IsUp && p.Msc.IsUp, Is.True);
            Assert.That(Has(p.SkyrimLog, "created shared memory"));
            Assert.That(Has(p.MscLog, "joined shared memory"));
            Assert.That(Has(p.MscLog, "link up: Skyrim plugin pid"));
            Assert.That(Has(p.SkyrimLog, "link up: MSC mod pid"));
        }

        [Test]
        public void SlotsCarryTheLatestValue()
        {
            using var p = new Pair();
            p.Tick(3);
            Assert.That(p.Msc.ReadInput(out _), Is.False);

            for (uint frame = 1; frame <= 3; frame++)
            {
                var input = new InputState { frame = frame, flags = Wire.InputOwnsPlayer, mouseX = 1.5 * frame, vertical = 1f };
                input.SetKey(119, true);  // KeyCode.W
                p.Skyrim.WriteInput(ref input);
            }
            Assert.That(p.Msc.ReadInput(out var read), Is.True);
            Assert.That(read.frame, Is.EqualTo(3));
            Assert.That(read.mouseX, Is.EqualTo(4.5));
            Assert.That(read.IsKeyDown(119), Is.True);
            Assert.That(read.IsKeyDown(120), Is.False);

            var player = new PlayerState { frame = 7, flags = Wire.PlayerValid, heading = 1.25f, stance = 2 };
            player.position[2] = -12.5f;
            p.Msc.WritePlayer(ref player);
            Assert.That(p.Skyrim.ReadPlayer(out var back), Is.True);
            Assert.That(back.frame, Is.EqualTo(7));
            Assert.That(back.position[2], Is.EqualTo(-12.5f));
            Assert.That(back.stance, Is.EqualTo(2));

            Assert.That(p.Skyrim.ReadVehicle(Wire.VehicleHayosiko, out _), Is.False);  // never written
            var vehicle = new VehicleState { frame = 9, flags = Wire.VehicleValid | Wire.VehicleDriven, vehicle = Wire.VehicleHayosiko };
            vehicle.rotation[3] = 1f;
            vehicle.wheelSpin[3] = 2.5f;
            vehicle.seat[2] = 60f;
            p.Msc.WriteVehicle(ref vehicle);
            Assert.That(p.Skyrim.ReadVehicle(Wire.VehicleHayosiko, out var vback), Is.True);
            Assert.That(vback.frame, Is.EqualTo(9));
            Assert.That(vback.flags, Is.EqualTo(Wire.VehicleValid | Wire.VehicleDriven));
            Assert.That(vback.rotation[3], Is.EqualTo(1f));
            Assert.That(vback.wheelSpin[3], Is.EqualTo(2.5f));
            Assert.That(vback.seat[2], Is.EqualTo(60f));
            // Each vehicle has its own slot; unknown ids are neither written nor read.
            Assert.That(p.Skyrim.ReadVehicle(Wire.VehicleJonnez, out _), Is.False);
            var kekmet = new VehicleState { frame = 11, vehicle = Wire.VehicleKekmet };
            p.Msc.WriteVehicle(ref kekmet);
            Assert.That(p.Skyrim.ReadVehicle(Wire.VehicleKekmet, out var kback), Is.True);
            Assert.That(kback.frame, Is.EqualTo(11));
            Assert.That(p.Skyrim.ReadVehicle(Wire.VehicleHayosiko, out vback), Is.True);
            Assert.That(vback.frame, Is.EqualTo(9));
            var unknown = new VehicleState { frame = 12, vehicle = Wire.VehicleCount + 1 };
            p.Msc.WriteVehicle(ref unknown);
            Assert.That(p.Skyrim.ReadVehicle(0, out _), Is.False);
            Assert.That(p.Skyrim.ReadVehicle(Wire.VehicleCount + 1, out _), Is.False);

            Assert.That(p.Skyrim.ReadVehicleParts(Wire.VehicleHayosiko, out _), Is.False);  // never written
            var parts = new VehicleParts { frame = 9, vehicle = Wire.VehicleHayosiko, count = Wire.VehiclePartCapacity, model = 0x373B0001 };
            var part = new VehiclePart { flags = Wire.PartVisible };
            part.rotation[3] = 1f;
            part.translation[1] = 42f;
            parts.Set((int)Wire.VehiclePartCapacity - 1, part);
            p.Msc.WriteVehicleParts(ref parts);
            Assert.That(p.Skyrim.ReadVehicleParts(Wire.VehicleJonnez, out _), Is.False);
            var gifu = new VehicleParts { frame = 10, vehicle = Wire.VehicleGifu, count = 1 };
            p.Msc.WriteVehicleParts(ref gifu);  // the last slot, just before the items
            Assert.That(p.Skyrim.ReadVehicleParts(Wire.VehicleGifu, out var gback), Is.True);
            Assert.That(gback.frame, Is.EqualTo(10));
            Assert.That(p.Skyrim.ReadVehicleParts(Wire.VehicleHayosiko, out var pback), Is.True);
            Assert.That(pback.count, Is.EqualTo(Wire.VehiclePartCapacity));
            Assert.That(pback.model, Is.EqualTo(0x373B0001u));
            var last = pback.Get((int)Wire.VehiclePartCapacity - 1);
            Assert.That(last.flags, Is.EqualTo(Wire.PartVisible));
            Assert.That(last.rotation[3], Is.EqualTo(1f));
            Assert.That(last.translation[1], Is.EqualTo(42f));
            Assert.That(pback.Get(0).flags, Is.EqualTo(0u));

            Assert.That(p.Skyrim.ReadItems(out _), Is.False);  // never written
            var items = new ItemState { frame = 9, generation = 3, count = Wire.ItemCapacity };
            var item = new ItemPose { id = 7, model = 2, flags = Wire.ItemVisible | Wire.ItemHeld };
            item.position[2] = 3f;
            item.rotation[3] = 1f;
            items.Set((int)Wire.ItemCapacity - 1, item);
            p.Msc.WriteItems(ref items);
            Assert.That(p.Skyrim.ReadItems(out var iback), Is.True);
            Assert.That(iback.count, Is.EqualTo(Wire.ItemCapacity));
            var lastItem = iback.Get((int)Wire.ItemCapacity - 1);
            Assert.That(lastItem.id, Is.EqualTo(7u));
            Assert.That(lastItem.model, Is.EqualTo(2u));
            Assert.That(lastItem.flags, Is.EqualTo(Wire.ItemVisible | Wire.ItemHeld));
            Assert.That(lastItem.position[2], Is.EqualTo(3f));
            Assert.That(lastItem.rotation[3], Is.EqualTo(1f));
            Assert.That(iback.Get(0).id, Is.EqualTo(0u));

            Assert.That(p.Skyrim.ReadParticles(out _), Is.False);  // never written
            var particles = new ParticleState { frame = 10, generation = 3, count = Wire.ParticleCapacity };
            var particle = new ParticlePose { model = 5, size = 30f, rotation = 0.5f };
            particle.position[1] = 2f;
            particle.color[3] = 64;
            particles.Set((int)Wire.ParticleCapacity - 1, particle);
            p.Msc.WriteParticles(ref particles);
            Assert.That(p.Skyrim.ReadParticles(out var pkback), Is.True);
            Assert.That(pkback.count, Is.EqualTo(Wire.ParticleCapacity));
            var lastParticle = pkback.Get((int)Wire.ParticleCapacity - 1);
            Assert.That(lastParticle.model, Is.EqualTo(5u));
            Assert.That(lastParticle.size, Is.EqualTo(30f));
            Assert.That(lastParticle.rotation, Is.EqualTo(0.5f));
            Assert.That(lastParticle.position[1], Is.EqualTo(2f));
            Assert.That(lastParticle.color[3], Is.EqualTo((byte)64));
            Assert.That(pkback.Get(0).model, Is.EqualTo(0u));

            Assert.That(p.Skyrim.ReadHandLayer(out _), Is.False);  // never written
            var hands = new HandLayer { frame = 12, flags = Wire.HandLayerValid, texture = 0x40000A42UL, width = 1920, height = 1080, format = 28, costMicros = 350 };
            p.Msc.WriteHandLayer(ref hands);
            Assert.That(p.Skyrim.ReadHandLayer(out var hback), Is.True);
            Assert.That(hback.texture, Is.EqualTo(0x40000A42UL));
            Assert.That(hback.width, Is.EqualTo(1920u));
            Assert.That(hback.height, Is.EqualTo(1080u));
            Assert.That(hback.format, Is.EqualTo(28u));
            Assert.That(hback.costMicros, Is.EqualTo(350u));
            Assert.That(hback.flags, Is.EqualTo(Wire.HandLayerValid));
        }

        [Test]
        public void LookAtTextTravelsToSkyrim()
        {
            using var p = new Pair();
            p.Tick(3);
            foreach (var text in new[] { "IGNITION", "" })
            {
                var payload = LookAt.Encode(text);
                Assert.That(p.Msc.Send(MessageType.LookAtText, payload, payload.Length), Is.True);
            }
            var got = new List<string>();
            p.Skyrim.Receive((type, data, size) =>
            {
                Assert.That(type, Is.EqualTo(MessageType.LookAtText));
                got.Add(LookAt.Decode(data, size));
            });
            Assert.That(got, Is.EqualTo(new[] { "IGNITION", "" }));
        }

        [Test]
        public void RingDeliversInOrderAcrossTheWrapPoint()
        {
            using var p = new Pair();
            p.Tick(3);
            var payload = new byte[40000];
            int sent = 0, received = 0;
            for (int round = 0; round < 80; round++)
            {
                for (int i = 0; i < payload.Length; i++) payload[i] = (byte)(sent + i);
                Assert.That(p.Msc.Send(MessageType.WorldspaceChange, payload, payload.Length), Is.True);
                sent++;
                p.Skyrim.Receive((type, data, size) =>
                {
                    Assert.That(type, Is.EqualTo(MessageType.WorldspaceChange));
                    Assert.That(size, Is.EqualTo(40000));
                    Assert.That(data[0], Is.EqualTo((byte)received));
                    Assert.That(data[39999], Is.EqualTo((byte)(received + 39999)));
                    received++;
                });
            }
            Assert.That(received, Is.EqualTo(sent));
        }

        [Test]
        public void RingRefusesWhenFullOrTooLarge()
        {
            using var p = new Pair();
            p.Tick(3);
            var payload = new byte[100000];
            Assert.That(p.Msc.Send(MessageType.WorldspaceChange, payload, 100000), Is.True);
            Assert.That(p.Msc.Send(MessageType.WorldspaceChange, payload, 100000), Is.True);
            Assert.That(p.Msc.Send(MessageType.WorldspaceChange, payload, 100000), Is.False);
            Assert.That(p.Skyrim.Receive((t, d, s) => { }), Is.EqualTo(2));
            Assert.That(p.Msc.Send(MessageType.WorldspaceChange, payload, 100000), Is.True);
        }

        [Test]
        public void GoesDownWhenThePeerStallsOrDetaches()
        {
            using var p = new Pair();
            p.Tick(3);
            for (int i = 0; i < 50; i++) p.Msc.Tick(p.Now += 50);  // Skyrim stalls
            Assert.That(p.Msc.IsUp, Is.False);
            Assert.That(Has(p.MscLog, "link down: no heartbeat from the Skyrim plugin"));

            p.Tick(2);
            Assert.That(p.Msc.IsUp, Is.True);

            Assert.That(p.Msc.PeerPid, Is.EqualTo((uint)Environment.ProcessId));
            p.Skyrim.Dispose();
            p.Skyrim = null;
            p.Tick(1);
            Assert.That(p.Msc.IsUp, Is.False);
            Assert.That(Has(p.MscLog, "link down: the Skyrim plugin detached"));
            Assert.That(p.Msc.PeerPid, Is.EqualTo(0u));  // SkyrimWatch's Quit
        }

        [Test]
        public void PeerProcessTellsARunningProcessFromAnEndedOne()
        {
            using var held = new PeerProcess();
            Assert.That(held.Hold((uint)Environment.ProcessId), Is.True);
            Assert.That(held.Exited((uint)Environment.ProcessId), Is.False);

            var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c exit 0")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;
            uint pid = (uint)child.Id;
            using var other = new PeerProcess();
            other.Hold(pid);  // held while it may still run: its handle answers even after it ends
            child.WaitForExit();
            Assert.That(other.Exited(pid), Is.True);
        }

        [Test]
        public void RestartedPeerDropsStaleMessages()
        {
            using var p = new Pair();
            p.Tick(3);
            Assert.That(p.Msc.Send(MessageType.WorldspaceChange, new byte[] { 42 }, 1), Is.True);
            p.Skyrim.Dispose();
            p.Skyrim = null;
            p.Tick(1);
            p.Skyrim = new Link(Side.Skyrim, p.SkyrimLog.Add, p.Name);
            p.Tick(3);
            Assert.That(p.Skyrim.IsUp, Is.True);
            Assert.That(p.Skyrim.Receive((t, d, s) => { }), Is.EqualTo(0));
        }

        [Test]
        public void PeerOnAnotherVersionDisablesTheLink()
        {
            using var p = new Pair();
            p.Tick(3);
            p.Skyrim.Dispose();
            p.Skyrim = null;
            using (var raw = new RawSection(p.Name, Wire.MappingSize))
            {
                raw.Header->peers0.pid = 1234;
                raw.Header->peers0.version = 99;
                p.Tick(1);
            }
            Assert.That(p.Msc.CurrentState, Is.EqualTo(Link.State.Disabled));
            Assert.That(Has(p.MscLog, "protocol mismatch: the Skyrim plugin speaks v99, this MSC mod speaks v" + Wire.ProtocolVersion));
        }

        [Test]
        public void SectionFromAnotherVersionDisablesTheJoiningSide()
        {
            string name = UniqueName();
            using var raw = new RawSection(name, 4096);
            raw.Header->headerSize = 128;
            raw.Header->mappingSize = 4096;
            raw.Header->creatorVersion = 99;
            raw.Header->magic = Wire.Magic;

            var log = new List<string>();
            using var msc = new Link(Side.Msc, log.Add, name);
            msc.Tick(1000);
            Assert.That(msc.CurrentState, Is.EqualTo(Link.State.Disabled));
            Assert.That(Has(log, "protocol mismatch: the shared memory was created with protocol v99, this MSC mod speaks v" + Wire.ProtocolVersion));
            Assert.That(raw.Header->peers1.version, Is.EqualTo(Wire.ProtocolVersion));
        }

        [Test]
        public void ForeignSectionIsRejected()
        {
            string name = UniqueName();
            using var raw = new RawSection(name, 4096);
            raw.Header->magic = 0xDEADBEEF;
            var log = new List<string>();
            using var skyrim = new Link(Side.Skyrim, log.Add, name);
            skyrim.Tick(1000);
            Assert.That(skyrim.CurrentState, Is.EqualTo(Link.State.Disabled));
            Assert.That(Has(log, "not a PerkeleRim link"));
        }

        // Raw view of a section, for faking a peer of another version.
        sealed class RawSection : IDisposable
        {
            readonly IntPtr handle, view;

            public RawSection(string name, uint size)
            {
                handle = CreateFileMappingW(new IntPtr(-1), IntPtr.Zero, 0x04, 0, size, name);
                view = MapViewOfFile(handle, 0xF001F, 0, 0, UIntPtr.Zero);
            }

            public LinkHeader* Header => (LinkHeader*)view;

            public void Dispose()
            {
                UnmapViewOfFile(view);
                CloseHandle(handle);
            }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            static extern IntPtr CreateFileMappingW(IntPtr file, IntPtr attributes, uint protect, uint maxSizeHigh, uint maxSizeLow, string name);

            [DllImport("kernel32.dll")]
            static extern IntPtr MapViewOfFile(IntPtr mapping, uint access, uint offsetHigh, uint offsetLow, UIntPtr bytes);

            [DllImport("kernel32.dll")]
            static extern bool UnmapViewOfFile(IntPtr view);

            [DllImport("kernel32.dll")]
            static extern bool CloseHandle(IntPtr handle);
        }
    }
}
