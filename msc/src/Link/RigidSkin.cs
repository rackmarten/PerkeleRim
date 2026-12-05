namespace PerkeleRim
{
    // A skinned mesh drawn as rigid pieces, one per bone, each moved by its bone alone (TeimoModel):
    // Skyrim has no skinning for MSC's models, but it moves their nodes. Each triangle goes with the
    // bone that weighs most on its three corners together, so a piece is whole triangles and a joint
    // bends at the triangles' seams. Unity-free.
    public static class RigidSkin
    {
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
    }
}
