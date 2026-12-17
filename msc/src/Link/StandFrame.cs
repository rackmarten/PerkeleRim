using System;

namespace PerkeleRim
{
    // Where MSC's Teimo stands, in his root's frame (TeimoModel bakes and moves him in it): his pelvis over the
    // ground and the way his hips face. His root (STORE/TeimoInShop) stays put while MSC moves him about his shop, so
    // baked relative to it he'd stand off the middle of his Skyrim spot and face wherever MSC's Teimo did; Skyrim turns
    // and places the model by its origin and front. Unity's axes (y up, z his root's front), his root's scale applied
    // (ModelSender.RelativeTo). Unity-free.
    public struct StandFrame
    {
        public float X, Z;   // his pelvis over the ground (metres in his root's frame); heights stay his root's
        public float Yaw;    // degrees about Unity's up from his root's front, as Quaternion.Euler(0, Yaw, 0) turns +z to +x
        public bool Facing;  // his hips found: Yaw is the way they face (else 0, his root's)

        // pelvis: his pelvis bone; left and right: his hip joints (thig_left, thig_right), null if not found. His hips
        // face square to the line from his left hip to his right: Unity's right (+x) is his front's (+z) right.
        public static StandFrame Of(Vec3 pelvis, Vec3? left, Vec3? right)
        {
            var frame = new StandFrame { X = pelvis.x, Z = pelvis.z };
            if (left.HasValue && right.HasValue)
            {
                float rx = right.Value.x - left.Value.x, rz = right.Value.z - left.Value.z;
                if (rx * rx + rz * rz > 1e-8f)
                {
                    frame.Yaw = (float)(Math.Atan2(-rz, rx) * (180.0 / Math.PI));
                    frame.Facing = true;
                }
            }
            return frame;
        }

        // How far (metres, flat) his pelvis stands from his root's origin.
        public float Offset => (float)Math.Sqrt(X * X + Z * Z);

        // A point of his root's frame in this one: his pelvis over the ground at 0, his hips' front +z.
        public Vec3 Into(Vec3 p)
        {
            double a = Yaw * (Math.PI / 180.0);
            float dx = p.x - X, dz = p.z - Z, c = (float)Math.Cos(a), s = (float)Math.Sin(a);
            return new Vec3(dx * c - dz * s, p.y, dx * s + dz * c);
        }

        // His bones by name, MSC's (pelvis, thig_left, thig_right) or the common spellings of them.
        public static bool IsPelvis(string bone) => bone != null && Lower(bone).Contains("pelvis") && !IsEnd(bone);

        public static bool IsHip(string bone, bool left)
        {
            if (bone == null || IsEnd(bone)) return false;
            var name = Lower(bone);
            return name.Contains("thig") && name.Contains(left ? "left" : "right");
        }

        static string Lower(string s) => s.ToLowerInvariant();
        static bool IsEnd(string bone)
        {
            var name = Lower(bone);
            return name.Contains("end") || name.Contains("nub");
        }
    }
}
