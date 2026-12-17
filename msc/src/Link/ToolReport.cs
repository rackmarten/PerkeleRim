using System;
using PerkeleRim.Protocol;

namespace PerkeleRim
{
    // The ToolState message (v61): MSC's floor jack or engine hoist as MSC has it, for Skyrim's probe and camera target.
    // Unity-free, so the tests cover it; mirrored by protocol/cpp/tools.h. MSC's side that reads it is Game/ToolLink.cs.
    public struct ToolReport
    {
        public uint Tool;            // Wire.ToolJack, Wire.ToolHoist
        public uint Flags;           // Wire.Tool*
        public uint Generation;      // anchor the positions are for
        public Vec3 Position;        // the tool's root, Skyrim world units, with ToolPlaced
        public Vec3 Point;           // the jack's lift pad, the hoist's hook
        public float Heading;        // radians, Skyrim's
        public float Lift;           // the jack's lift (m), the hoist's arm angle (degrees)
        public float Tightness;      // the hoist's hook bolts
        public float TightnessFull;  // their BoltedYES

        public const int Size = 52;  // sizeof(ToolState)

        // Whether now has to go out after last went: a flag, the anchor or the hook's bolts changed, the lift moved more
        // than ToolLiftMoved or came to rest (the read before, previousLift, the same within LiftAtRest) anywhere but
        // where it went out, or the tool or its working point moved more than PartMoved or it turned more than
        // HeadingTurned while placed. last null: never sent (or sent again from scratch). The rest rule is for the jack
        // let down from a pump or two: Raised clears below 0.01 m, on its way down, so that message has the lift still
        // moving (0.001 to 0.008 in a playtest), and the last few millimetres never added up to ToolLiftMoved.
        public static bool ShouldSend(ToolReport? last, ToolReport now, float previousLift = float.NaN)
        {
            if (last == null) return true;
            var l = last.Value;
            if (l.Tool != now.Tool || l.Flags != now.Flags || l.Generation != now.Generation || l.Tightness != now.Tightness ||
                l.TightnessFull != now.TightnessFull)
                return true;
            if (Math.Abs(l.Lift - now.Lift) > Wire.ToolLiftMoved) return true;
            if (AtRest(previousLift, now.Lift) && Math.Abs(l.Lift - now.Lift) > LiftAtRest) return true;
            if ((now.Flags & Wire.ToolPlaced) == 0) return false;
            return Far(l.Position, now.Position) || Far(l.Point, now.Point) || Turned(l.Heading, now.Heading);
        }

        // The lift (m, or the hoist's degrees) moving less than this from one read to the next stands still.
        public const float LiftAtRest = 0.0005f;

        // The lift stands still: it read the same (within LiftAtRest) the read before. NaN (no read before): no.
        public static bool AtRest(float previousLift, float lift) => !float.IsNaN(previousLift) && Math.Abs(lift - previousLift) <= LiftAtRest;

        // Turned in place more than HeadingTurned radians, the long way round counted short.
        public const float HeadingTurned = 0.05f;

        static bool Turned(float a, float b)
        {
            double d = Math.Abs(a - b) % (2 * Math.PI);
            return Math.Min(d, 2 * Math.PI - d) > HeadingTurned;
        }

        static bool Far(Vec3 a, Vec3 b)
        {
            float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            return dx * dx + dy * dy + dz * dz > Wire.PartMoved * Wire.PartMoved;
        }

        public byte[] Encode()
        {
            var payload = new byte[Size];
            BitConverter.GetBytes(Tool).CopyTo(payload, 0);
            BitConverter.GetBytes(Flags).CopyTo(payload, 4);
            BitConverter.GetBytes(Generation).CopyTo(payload, 8);
            Put(payload, 12, Position);
            Put(payload, 24, Point);
            BitConverter.GetBytes(Heading).CopyTo(payload, 36);
            BitConverter.GetBytes(Lift).CopyTo(payload, 40);
            BitConverter.GetBytes(Tightness).CopyTo(payload, 44);
            BitConverter.GetBytes(TightnessFull).CopyTo(payload, 48);
            return payload;
        }

        // The report in a payload, null when it's malformed (the same rules as tools.h).
        public static ToolReport? Decode(byte[] payload, int size)
        {
            if (payload == null || size < Size || payload.Length < Size) return null;
            uint tool = BitConverter.ToUInt32(payload, 0);
            if (tool != Wire.ToolJack && tool != Wire.ToolHoist) return null;
            return new ToolReport
            {
                Tool = tool,
                Flags = BitConverter.ToUInt32(payload, 4),
                Generation = BitConverter.ToUInt32(payload, 8),
                Position = Get(payload, 12),
                Point = Get(payload, 24),
                Heading = BitConverter.ToSingle(payload, 36),
                Lift = BitConverter.ToSingle(payload, 40),
                Tightness = BitConverter.ToSingle(payload, 44),
                TightnessFull = BitConverter.ToSingle(payload, 48),
            };
        }

        static void Put(byte[] payload, int at, Vec3 v)
        {
            BitConverter.GetBytes(v.x).CopyTo(payload, at);
            BitConverter.GetBytes(v.y).CopyTo(payload, at + 4);
            BitConverter.GetBytes(v.z).CopyTo(payload, at + 8);
        }

        static Vec3 Get(byte[] payload, int at) =>
            new Vec3(BitConverter.ToSingle(payload, at), BitConverter.ToSingle(payload, at + 4), BitConverter.ToSingle(payload, at + 8));
    }
}
