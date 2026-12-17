using System;

namespace PerkeleRim
{
    // What Teimo at his stall does with his body (TeimoMoves plays it on a copy of MSC's skeleton): the
    // clips of MSC's own Teimo (STORE/TeimoInShop's skeleton Animation) for his lines and the till, and a
    // gesture now and then while Kumpo hangs about. Between them he stands as MSC's Teimo stands in his
    // shop. Unity-free.
    public static class TeimoGestures
    {
        public const string CashRegister = "teimo_cash_register";
        public const string AngryIn = "teimo_angry_in";
        public const string Angry = "teimo_angry";
        public const string AngryOut = "teimo_angry_out";
        public const string LeanIn = "teimo_lean_table_in";
        public const string LeanOut = "teimo_lean_table_out";
        public const string BringFood = "teimo_lean_bring_food";

        public const float IdleMin = 12f;  // seconds between gestures while Kumpo is near and nothing else plays
        public const float IdleMax = 25f;
        public const float Blend = 0.25f;  // seconds a run of clips blends in from his stance and back out to it

        static readonly string[] None = new string[0];

        // The clips one of his lines starts (TeimoLine's MasterAudio variation): anger at a punch, the
        // finger or the piss stream, none for the rest.
        public static string[] ForLine(string variation)
        {
            if (string.IsNullOrEmpty(variation)) return None;
            if (variation.StartsWith("maksa_vahinko", StringComparison.Ordinal) ||
                variation.StartsWith("keskari", StringComparison.Ordinal) ||
                variation.StartsWith("kusta", StringComparison.Ordinal))
                return new[] { AngryIn, Angry, Angry, AngryOut };
            return None;
        }

        // The till's sound (MSC's Store group): cash_register_2 as Kumpo pays, Teimo at his till.
        public static string[] ForTill(string sound) =>
            sound == "cash_register_2" ? new[] { CashRegister } : None;

        // A gesture while Kumpo hangs about: leaning on the counter and up again, or his hand out as when
        // he brings food. pick: 0 to 1 (random).
        public static string[] Idle(double pick) =>
            pick < 0.6 ? new[] { LeanIn, LeanOut } : new[] { BringFood };

        // Seconds to the next idle gesture. pick: 0 to 1 (random).
        public static float IdleWait(double pick) => IdleMin + (float)(pick * (IdleMax - IdleMin));

        // How much a run of clips that lasts length shows at time t of it: blended in over its first Blend
        // seconds and out over its last, 0 outside it.
        public static float Weight(float t, float length)
        {
            if (t < 0f || t > length) return 0f;
            float w = Math.Min(1f, Math.Min(t, length - t) / Blend);
            return Math.Max(0f, w);
        }
    }
}
