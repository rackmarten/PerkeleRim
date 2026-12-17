using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // The Satsuma as a Skyrim save had it built, put back after a load in another MSC run (Game/SatsumaParts, Restore):
    // MSC loads its own save as it starts, so the car is as MSC last saved it, not as it was at Skyrim's save. Parts and
    // bolts go by their path below the car, which a stock car has the same in every run (instance ids don't). What the
    // car has now and the save didn't comes off, what the save had and the car hasn't goes on by its loose part's name
    // (what an Assembly's HandChild asks for), and every bolt turns to its saved stage. Unity-free, so the tests cover it.
    public static class SatsumaPlan
    {
        public sealed class Plan
        {
            public readonly List<string> Remove = new List<string>();  // paths on the car now, not at the save: deepest first
            public readonly Dictionary<string, int> Fit = new Dictionary<string, int>();  // loose part name -> how many to put on
            public readonly List<string> Missing = new List<string>();  // the saved paths not on the car now, in saved order
            public int Kept;  // paths on the car both now and at the save
        }

        // Paths made unique in their order: the second "a/bolt" is "a/bolt#2", the third "a/bolt#3" (a part's bolts often
        // share a name; their order below one part is the prefab's, the same every run).
        public static List<string> Numbered(IEnumerable<string> paths)
        {
            var seen = new Dictionary<string, int>();
            var list = new List<string>();
            foreach (var p in paths)
            {
                int n;
                seen.TryGetValue(p, out n);
                seen[p] = ++n;
                list.Add(n == 1 ? p : p + "#" + n);
            }
            return list;
        }

        // The part's own name in a (Numbered) path: its last step, without the number.
        public static string LastName(string path)
        {
            int hash = path.LastIndexOf('#');
            int slash = path.LastIndexOf('/');
            if (hash > slash && hash + 1 < path.Length && IsDigits(path, hash + 1)) path = path.Substring(0, hash);
            return slash >= 0 ? path.Substring(slash + 1) : path;
        }

        static bool IsDigits(string s, int from)
        {
            for (int i = from; i < s.Length; i++) if (s[i] < '0' || s[i] > '9') return false;
            return true;
        }

        // A fitted copy's name as its loose part has it: "sub frame(xxxxx)" -> "sub frame(Clone)", and the sided ones too
        // ("coil spring(rlxxx)", "discbrake(flxxx)", "rearlight(leftx)" and "(right)" -> "(Clone)"); a part hung on the car
        // itself (a door, a wheel) keeps its own.
        public static string LooseName(string name) =>
            name != null && name.Length > 7 && name[name.Length - 1] == ')' && name[name.Length - 7] == '('
                ? name.Substring(0, name.Length - 7) + "(Clone)" : name;

        // What to do to the car (its parts now, in hierarchy order: a part before the parts on it) to have it as saved.
        public static Plan Compare(List<string> saved, List<string> now) => Compare(saved, now, null);

        // looseOf: a fitted part's name -> the loose part its place takes, where the places say (PlaceNames); LooseName
        // for the rest.
        public static Plan Compare(List<string> saved, List<string> now, Dictionary<string, string> looseOf)
        {
            var plan = new Plan();
            var savedSet = new HashSet<string>(saved);
            var nowSet = new HashSet<string>(now);
            for (int i = now.Count - 1; i >= 0; i--)  // the parts on a part before it
                if (!savedSet.Contains(now[i])) plan.Remove.Add(now[i]);
            foreach (var p in saved)
            {
                if (nowSet.Contains(p)) { plan.Kept++; continue; }
                plan.Missing.Add(p);
                var last = LastName(p);
                string name;
                if (looseOf == null || !looseOf.TryGetValue(last, out name) || name == null) name = LooseName(last);
                int n;
                plan.Fit.TryGetValue(name, out n);
                plan.Fit[name] = n + 1;
            }
            return plan;
        }

        // Which of plan.Remove (deepest first) come off, deepest first. A part that can't (removable false: no Remove part,
        // such as the block, held by its mount bolts) stays with every part on it: taking those off would leave it bare in
        // the car and them loose. One below a part that comes off goes with it, except one that anchors (anchors true: the
        // block, a loose part MSC moves into the car): the extra parts it sits on stay too (the sub frame under the block),
        // as taking one of those off switches its copy off with the block in it, which no later restore finds again while
        // MSC still has it fitted. Their other extra parts still come off. under(child, parent): child is somewhere below
        // parent on the car. staying gets the stuck parts that stay, parents first; holding (when given) the extra parts
        // kept on under an anchor, parents first. anchors null: none does.
        public static List<string> Removal(List<string> remove, Func<string, bool> removable, Func<string, string, bool> under,
            List<string> staying, List<string> holding = null, Func<string, bool> anchors = null)
        {
            var stuck = new List<string>();
            for (int i = remove.Count - 1; i >= 0; i--)  // parents first
            {
                var p = remove[i];
                if (!stuck.Exists(s => under(p, s)) && !removable(p)) stuck.Add(p);
            }
            var anchored = anchors != null ? stuck.FindAll(s => anchors(s)) : new List<string>();
            var list = new List<string>();
            foreach (var p in remove)
                if (!stuck.Exists(s => s == p || under(p, s)) && !anchored.Exists(a => under(a, p))) list.Add(p);
            if (staying != null) foreach (var s in stuck) if (!list.Exists(g => under(s, g))) staying.Add(s);
            if (holding != null)
                for (int i = remove.Count - 1; i >= 0; i--)
                {
                    var p = remove[i];
                    if (!stuck.Contains(p) && anchored.Exists(a => under(a, p))) holding.Add(p);
                }
            return list;
        }

        // Parts by their path on the car, grouped under the highest of them: each with how many of the others are below it
        // (for the log: "sub frame(xxxxx) and 41 on it"), in the order the tops come. under(child, parent) as in Removal
        // (a Numbered path's number is at its end, so a part below "X#2" doesn't start with "X#2/": the car decides).
        public static List<KeyValuePair<string, int>> Tops(List<string> paths, Func<string, string, bool> under)
        {
            var tops = new List<KeyValuePair<string, int>>();
            foreach (var p in paths)
            {
                if (paths.Exists(q => q != p && under(p, q))) continue;
                int below = 0;
                foreach (var q in paths) if (q != p && under(q, p)) below++;
                tops.Add(new KeyValuePair<string, int>(p, below));
            }
            return tops;
        }

        // The loose part each fitted part's place takes, from the places on the car (fitted copy's name, the place's
        // wanted part): "rearlight(leftx)" -> "rear light left(Clone)", which no rule on the name gives. A fitted name whose
        // places want different parts maps to null (LooseName decides then).
        public static Dictionary<string, string> PlaceNames(IEnumerable<KeyValuePair<string, string>> fittedAndWanted)
        {
            var map = new Dictionary<string, string>();
            foreach (var kv in fittedAndWanted)
            {
                if (string.IsNullOrEmpty(kv.Key) || string.IsNullOrEmpty(kv.Value)) continue;
                string had;
                if (!map.TryGetValue(kv.Key, out had)) map[kv.Key] = kv.Value;
                else if (had != null && had != kv.Value) map[kv.Key] = null;
            }
            return map;
        }

        // Whether the saved paths can be from this car at all: one of them on it now, or either side empty (a bare car, a
        // save of a bare car). None in common on two built cars: another layout (a mod moved its parts), not touched.
        public static bool SameCar(List<string> saved, List<string> now)
        {
            if (saved.Count == 0 || now.Count == 0) return true;
            var nowSet = new HashSet<string>(now);
            foreach (var p in saved) if (nowSet.Contains(p)) return true;
            return false;
        }

        // The turn that brings a bolt at stage now one stage nearer saved (its Screw's event), null when it's there.
        public static string Turn(int now, int saved) =>
            now < saved ? "TIGHTEN" : now > saved ? "UNTIGHTEN" : null;

        // The saved stages (target, one per bolt, in place) with a part that hangs on a joint kept on. MSC's BoltCheck
        // sets such a part's break force from its bolts' tightness, so it drops as its bolts come out (a fender came off
        // with one bolt a stage in); one the save had on with every bolt out only held by the force it went on with.
        // Such a part with a bolt in now keeps its tightest bolt as it is. part: each bolt's part, hangs: that part hangs
        // on a joint. Returns how many parts keep a bolt.
        public static int KeepHanging(List<int> now, List<int> target, List<string> part, Func<string, bool> hangs)
        {
            var tightest = new Dictionary<string, int>();  // a part every saved bolt of is out: its tightest bolt now
            var savedIn = new HashSet<string>();
            for (int i = 0; i < part.Count; i++)
            {
                if (target[i] > 0) savedIn.Add(part[i]);
                int best;
                if (now[i] > 0 && (!tightest.TryGetValue(part[i], out best) || now[i] > now[best])) tightest[part[i]] = i;
            }
            int kept = 0;
            foreach (var kv in tightest)
            {
                if (savedIn.Contains(kv.Key) || !hangs(kv.Key)) continue;
                target[kv.Value] = now[kv.Value];
                kept++;
            }
            return kept;
        }
    }
}
