using System.Collections.Generic;

namespace PerkeleRim
{
    // A skinned mesh drawn as rigid pieces, one per bone, each moved by its bone alone (TeimoModel):
    // Skyrim has no skinning for MSC's models, but it moves their nodes. Each triangle goes with the
    // bone that weighs most on its three corners together, so a piece is whole triangles and a joint
    // bends at the triangles' seams. Where the skin blends between bones (his waist, his shoulders)
    // a triangle goes with every bone that weighs enough on a corner of it as well: the pieces overlap
    // across the joint, and bending it opens no gap. Unity-free.
    public static class RigidSkin
    {
        // How much a bone weighs on one corner of a triangle for that triangle to go with its piece too.
        public const float Share = 0.2f;

        // A bone node's name for the wire, which holds Wire.ModelNodeNameMax - 1 bytes and cuts the rest off its end:
        // a longer path below his root loses its start instead, at a '/', so the bone's own name (what Skyrim looks
        // for: his head) and the bones above it nearest to it stay.
        public static string NodeName(string path)
        {
            int max = (int)Protocol.Wire.ModelNodeNameMax - 1;
            if (path == null || System.Text.Encoding.UTF8.GetByteCount(path) <= max) return path;
            for (int slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
            {
                var tail = path.Substring(slash + 1);
                if (System.Text.Encoding.UTF8.GetByteCount(tail) <= max) return tail;
            }
            return path.Substring(path.LastIndexOf('/') + 1);  // its own name alone, cut by the wire if even that is long
        }

        // A neck or head bone by its name (TeimoMoves.Rig straightens them), not a head's end or nub.
        public static bool IsNeckOrHead(string bone)
        {
            var name = bone.ToLowerInvariant();
            return name.Contains("neck") || (name.Contains("head") && !name.Contains("end") && !name.Contains("nub") && !name.Contains("top"));
        }

        // triangles: three vertex indices each. bones and weights: four per vertex (Unity's BoneWeight:
        // boneIndex0..3, weight0..3). The bone each triangle goes with, -1 where no bone weighs on it.
        public static int[] TriangleBones(int[] triangles, int[] bones, float[] weights, int boneCount)
        {
            var result = new int[triangles.Length / 3];
            var sum = new float[boneCount];
            for (int t = 0; t < result.Length; t++)
            {
                for (int b = 0; b < boneCount; b++) sum[b] = 0f;
                for (int c = 0; c < 3; c++)
                {
                    int v = triangles[t * 3 + c];
                    for (int k = 0; k < 4; k++)
                    {
                        int bone = bones[v * 4 + k];
                        float w = weights[v * 4 + k];
                        if (bone >= 0 && bone < boneCount && w > 0f) sum[bone] += w;
                    }
                }
                int best = -1;
                for (int b = 0; b < boneCount; b++)
                    if (sum[b] > 0f && (best < 0 || sum[b] > sum[best])) best = b;
                result[t] = best;
            }
            return result;
        }

        // Rings of triangles a piece reaches past its own across a joint, into the bone's above or below it: a
        // joint that bends or stretches far (his chest thrown back in anger) still shows skin, not a hole.
        public const int Reach = 3;

        // TrianglePieces, then each piece grown Reach rings of triangles (sharing a corner) into the triangles
        // of the bone above or below its own (parents: each bone's nearest bone above it, -1 for none).
        public static int[][] TrianglePieces(int[] triangles, int[] bones, float[] weights, int boneCount, int[] parents)
        {
            var pieces = TrianglePieces(triangles, bones, weights, boneCount);
            int vertexCount = 0;
            foreach (int v in triangles) vertexCount = System.Math.Max(vertexCount, v + 1);
            var around = new List<int>[vertexCount];  // the triangles at each vertex
            for (int t = 0; t < pieces.Length; t++)
                for (int c = 0; c < 3; c++)
                {
                    int v = triangles[t * 3 + c];
                    if (around[v] == null) around[v] = new List<int>(6);
                    around[v].Add(t);
                }
            var sets = new List<int>[pieces.Length];
            for (int t = 0; t < pieces.Length; t++) sets[t] = new List<int>(pieces[t]);
            var grow = new List<KeyValuePair<int, int>>();
            for (int ring = 0; ring < Reach; ring++)
            {
                grow.Clear();
                for (int t = 0; t < sets.Length; t++)
                    foreach (int b in sets[t])
                        for (int c = 0; c < 3; c++)
                            foreach (int n in around[triangles[t * 3 + c]])
                            {
                                if (n == t || sets[n].Count == 0 || sets[n].Contains(b)) continue;
                                int own = sets[n][0];
                                if (Joined(own, b, parents, boneCount)) grow.Add(new KeyValuePair<int, int>(n, b));
                            }
                foreach (var g in grow)
                    if (!sets[g.Key].Contains(g.Value)) sets[g.Key].Add(g.Value);
            }
            var result = new int[sets.Length][];
            for (int t = 0; t < sets.Length; t++) result[t] = sets[t].ToArray();
            return result;
        }

        static bool Joined(int a, int b, int[] parents, int boneCount) =>
            a >= 0 && b >= 0 && a < boneCount && b < boneCount && parents != null && a < parents.Length && b < parents.Length &&
            (parents[a] == b || parents[b] == a);

        // Every bone each triangle goes with: the one weighing most on it (TriangleBones) first, then
        // each other bone weighing at least Share on one of its corners. Empty where no bone weighs on it.
        public static int[][] TrianglePieces(int[] triangles, int[] bones, float[] weights, int boneCount)
        {
            var best = TriangleBones(triangles, bones, weights, boneCount);
            var result = new int[best.Length][];
            var with = new List<int>(4);
            for (int t = 0; t < best.Length; t++)
            {
                with.Clear();
                if (best[t] >= 0) with.Add(best[t]);
                for (int c = 0; c < 3; c++)
                {
                    int v = triangles[t * 3 + c];
                    for (int k = 0; k < 4; k++)
                    {
                        int bone = bones[v * 4 + k];
                        if (bone >= 0 && bone < boneCount && weights[v * 4 + k] >= Share && !with.Contains(bone)) with.Add(bone);
                    }
                }
                result[t] = with.ToArray();
            }
            return result;
        }
    }
}
