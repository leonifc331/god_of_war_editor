using System.Numerics;

namespace GowEditor.Serialization;

/// Converts indexed triangle lists into triangle strips for PS2 GS rendering.
/// Uses loneliest-first seed selection (via min-heap of triangle degrees) combined
/// with forward+backward strip extension. The heap prevents triangle isolation by
/// processing triangles with fewest unvisited neighbors first.
public static class TriangleStripifier
{
    public static ushort CountStrips(List<bool> skipFlags)
    {
        ushort count = 0;
        for (int i = 0; i < skipFlags.Count; i++)
        {
            if (!skipFlags[i] && (i == 0 || skipFlags[i - 1]))
                count++;
        }
        return count;
    }


    private static void MarkTriAsTaken(int tri, int[][] neighbors,
        bool[] marked, MutableMinHeap heap, List<int> candidates)
    {
        marked[tri] = true;

        if (!heap.Removed(tri))
            heap.Erase(tri);

        foreach (int neighbor in neighbors[tri])
        {
            if (!marked[neighbor] && !heap.Removed(neighbor))
            {
                int newDegree = heap.Peek(neighbor) - 1;
                heap.Update(neighbor, newDegree);

                if (newDegree > 0)
                    candidates.Add(neighbor);
            }
        }
    }

    private static (int j1, int j2) ComputeTriJointKey(
        int v0, int v1, int v2, SkinningReducer.VertexSkinning[] skinning)
    {
        var boneWeights = new Dictionary<int, float>();
        foreach (int vi in new[] { v0, v1, v2 })
        {
            if (vi >= skinning.Length) continue;
            var s = skinning[vi];
            if (s.SkeletonJoint1 == s.SkeletonJoint2)
            {
                boneWeights.TryGetValue(s.SkeletonJoint1, out float w);
                boneWeights[s.SkeletonJoint1] = w + 1.0f;
            }
            else
            {
                boneWeights.TryGetValue(s.SkeletonJoint1, out float w1);
                boneWeights[s.SkeletonJoint1] = w1 + s.Weight;
                boneWeights.TryGetValue(s.SkeletonJoint2, out float w2);
                boneWeights[s.SkeletonJoint2] = w2 + (1.0f - s.Weight);
            }
        }

        if (boneWeights.Count == 0) return (0, 0);

        // Sort by weight descending
        var sorted = boneWeights.OrderByDescending(kv => kv.Value).ToList();
        if (sorted.Count == 1)
        {
            int j = sorted[0].Key;
            return (j, j);
        }

        int j1 = sorted[0].Key, j2 = sorted[1].Key;
        if (j1 < j2) (j1, j2) = (j2, j1); // higher bone index first
        return (j1, j2);
    }

    private static bool JgCheckUvContinuity(int tri1, int tri2, int[] triVerts, int[] canonId,
        Vector2[] uvs, int canonEdgeA, int canonEdgeB)
    {
        Span<int> ev1 = stackalloc int[2];
        int ev1Count = 0;
        for (int k = 0; k < 3; k++)
        {
            int v = triVerts[tri1 * 3 + k];
            int c = canonId[v];
            if ((c == canonEdgeA || c == canonEdgeB) && ev1Count < 2)
                ev1[ev1Count++] = v;
        }
        if (ev1Count != 2) return false;

        Span<int> ev2 = stackalloc int[2];
        int ev2Count = 0;
        for (int k = 0; k < 3; k++)
        {
            int v = triVerts[tri2 * 3 + k];
            int c = canonId[v];
            if ((c == canonEdgeA || c == canonEdgeB) && ev2Count < 2)
                ev2[ev2Count++] = v;
        }
        if (ev2Count != 2) return false;

        // If both triangles share actual vertex indices (not just positions), no seam crossing
        for (int i = 0; i < 2; i++)
        {
            int p1 = canonId[ev1[i]];
            for (int j = 0; j < 2; j++)
            {
                if (canonId[ev2[j]] != p1) continue;
                // Same canonical position — require same vertex index
                // Different indices mean a seam (different normals/UVs/colors)
                if (ev1[i] != ev2[j])
                    return false;
            }
        }
        return true;
    }

    public static List<List<int>> StripifyTopology(
        Vector3[] positions, Vector3[] normals, Vector2[] uvs, int[] indices,
        List<int> triangleIndices, SkinningReducer.VertexSkinning[]? skinning = null)
    {
        if (triangleIndices.Count == 0)
            return new List<List<int>>();

        int triCount = triangleIndices.Count;
        var triVerts = new int[triCount * 3];
        for (int i = 0; i < triCount; i++)
        {
            int orig = triangleIndices[i];
            triVerts[i * 3] = indices[orig * 3];
            triVerts[i * 3 + 1] = indices[orig * 3 + 1];
            triVerts[i * 3 + 2] = indices[orig * 3 + 2];
        }

        // Build canonical position IDs and topology
        var canonId = MeshTopology.BuildCanonicalPositionIds(positions);
        var topology = new MeshTopology(triVerts, triCount, canonId);
        var neighbors = topology.BuildNeighborArray();

        // Compute per-triangle dominant joint pair for boundary classification
        SkinningReducer.JointPair[]? vertexPairs = null;
        SkinningReducer.JointPair[]? triJointPairs = null;
        if (skinning != null)
        {
            vertexPairs = new SkinningReducer.JointPair[skinning.Length];
            for (int i = 0; i < skinning.Length; i++)
                vertexPairs[i] = new SkinningReducer.JointPair(
                    skinning[i].SkeletonJoint1, skinning[i].SkeletonJoint2);

            triJointPairs = new SkinningReducer.JointPair[triCount];
            for (int i = 0; i < triCount; i++)
            {
                var (j1, j2) = ComputeTriJointKey(
                    triVerts[i * 3], triVerts[i * 3 + 1], triVerts[i * 3 + 2], skinning);
                triJointPairs[i] = new SkinningReducer.JointPair(j1, j2);
            }
        }

        // Classify boundary triangles for seed prioritization
        var meshBoundary = topology.FindBoundaryTriangles();
        var jgBoundary = triJointPairs != null
            ? topology.FindJointGroupBoundaryTriangles(triJointPairs)
            : new HashSet<int>();

        // Priority tiers: 0=jg+mesh corner, 1=jg boundary, 2=mesh boundary, 3=interior
        var seedPriority = new int[triCount];
        for (int i = 0; i < triCount; i++)
        {
            bool isMeshBound = meshBoundary.Contains(i);
            bool isJgBound = jgBoundary.Contains(i);
            if (isJgBound && isMeshBound) seedPriority[i] = 0;
            else if (isJgBound) seedPriority[i] = 1;
            else if (isMeshBound) seedPriority[i] = 2;
            else seedPriority[i] = 3;
        }

        // Track which boundary triangles are still available as seeds
        var boundarySeeds = new HashSet<int>();
        for (int i = 0; i < triCount; i++)
            if (seedPriority[i] < 3) boundarySeeds.Add(i);

        var marked = new bool[triCount];
        var heap = new MutableMinHeap(triCount);
        var result = new List<List<int>>();

        for (int i = 0; i < triCount; i++)
            heap.Push(neighbors[i].Length);
        heap.Lock();

        while (!heap.Empty && heap.Top == 0)
            heap.Pop();

        var trialVisited = new bool[triCount];
        var trialList = new List<int>();
        var bestStripVerts = new List<int>();
        var bestStripTris = new List<int>();
        var currentStripVerts = new List<int>();
        var currentStripTris = new List<int>();
        var candidates = new List<int>();

        while (!heap.Empty)
        {
            // Boundary-preferring seed selection:
            // Try to find lowest-degree boundary triangle, preferring higher priority (lower number)
            int seed = -1;
            if (boundarySeeds.Count > 0)
            {
                int bestDegree = int.MaxValue;
                int bestPriority = int.MaxValue;
                foreach (int bs in boundarySeeds)
                {
                    if (marked[bs] || heap.Removed(bs)) continue;
                    int deg = heap.Peek(bs);
                    int pri = seedPriority[bs];
                    if (pri < bestPriority || (pri == bestPriority && deg < bestDegree))
                    {
                        bestPriority = pri;
                        bestDegree = deg;
                        seed = bs;
                    }
                }
            }
            // Fall back to heap top if no boundary seed found
            if (seed < 0)
                seed = heap.TopPosition;

            candidates.Clear();
            candidates.Add(seed);

            while (candidates.Count > 0)
            {
                bestStripVerts.Clear();
                bestStripTris.Clear();

                for (int ci = candidates.Count - 1; ci >= 0; ci--)
                {
                    int cand = candidates[ci];
                    if (marked[cand] || heap.Removed(cand))
                    {
                        candidates.RemoveAt(ci);
                        continue;
                    }

                    int v0 = triVerts[cand * 3], v1 = triVerts[cand * 3 + 1], v2 = triVerts[cand * 3 + 2];

                    foreach (var (a, b, c) in new[] { (v0, v1, v2), (v1, v2, v0), (v2, v0, v1) })
                    {
                        currentStripVerts.Clear();
                        currentStripTris.Clear();
                        trialList.Clear();

                        trialVisited[cand] = true;
                        trialList.Add(cand);
                        currentStripTris.Add(cand);
                        currentStripVerts.Add(a);
                        currentStripVerts.Add(b);
                        currentStripVerts.Add(c);

                        ExtendForwardBoundaryStitch(currentStripVerts, currentStripTris,
                            triVerts, neighbors, marked, trialVisited, trialList,
                            vertexPairs, triJointPairs, canonId, uvs);

                        int countBefore = currentStripVerts.Count;
                        currentStripVerts.Reverse();
                        currentStripTris.Reverse();
                        ExtendForwardBoundaryStitch(currentStripVerts, currentStripTris,
                            triVerts, neighbors, marked, trialVisited, trialList,
                            vertexPairs, triJointPairs, canonId, uvs);
                        currentStripVerts.Reverse();
                        currentStripTris.Reverse();

                        int prependedCount = currentStripVerts.Count - countBefore;
                        if (prependedCount % 2 != 0)
                            currentStripVerts.Insert(0, currentStripVerts[0]);

                        if (currentStripTris.Count > bestStripTris.Count)
                        {
                            (bestStripVerts, currentStripVerts) = (currentStripVerts, bestStripVerts);
                            (bestStripTris, currentStripTris) = (currentStripTris, bestStripTris);
                        }

                        foreach (int t in trialList)
                            trialVisited[t] = false;
                    }

                    candidates.RemoveAt(ci);
                }

                if (bestStripTris.Count == 0) break;

                result.Add(new List<int>(bestStripVerts));
                foreach (int tri in bestStripTris)
                {
                    MarkTriAsTaken(tri, neighbors, marked, heap, candidates);
                    boundarySeeds.Remove(tri);
                }
            }

            if (!heap.Removed(seed))
                heap.Erase(seed);
            boundarySeeds.Remove(seed);

            while (!heap.Empty && heap.Top == 0)
                heap.Pop();
        }

        for (int i = 0; i < triCount; i++)
        {
            if (!marked[i])
                result.Add(new List<int> { triVerts[i * 3], triVerts[i * 3 + 1], triVerts[i * 3 + 2] });
        }

        return result;
    }

    // Extension that produces alternating joint-pair patterns at boundaries for stitching.
    //
    // When the strip reaches a joint-group boundary (last triangle's pair differs from a
    // neighbor's pair), and there are available triangles on both sides, it zigzags across
    // the boundary to create A,B,A,B... patterns. BuildPerVertexChunkBlocks detects these
    // patterns and emits PUSH/POP stitch metadata blocks, which are cheaper than regular
    // block transitions.
    //
    // When not at a boundary or when zigzag isn't possible, falls back to standard
    // same-pair-preferring behavior (like ExtendForwardWeldedUvSafe).
    private static void ExtendForwardBoundaryStitch(List<int> stripVerts, List<int> stripTris,
        int[] triVerts, int[][] neighbors,
        bool[] marked, bool[] trialVisited, List<int> trialList,
        SkinningReducer.JointPair[]? vertexPairs,
        SkinningReducer.JointPair[]? triJointPairs,
        int[] canonId, Vector2[] uvs)
    {
        // Zigzag state: when walking along a joint-group boundary, we deliberately
        // alternate between groups A and B to produce per-vertex ABAB patterns that
        // BuildPerVertexChunkBlocks can stitch (PUSH/POP metadata blocks).
        //
        // State machine: inZigzag tracks whether we're in an active zigzag.
        // nextWantPair tracks which pair we want the NEXT triangle to be.
        bool inZigzag = false;
        SkinningReducer.JointPair zigzagPairA = default, zigzagPairB = default;
        SkinningReducer.JointPair nextWantPair = default;

        while (true)
        {
            int len = stripVerts.Count;
            int edgeA, edgeB;
            if (len % 2 == 0)
            {
                edgeA = stripVerts[len - 2];
                edgeB = stripVerts[len - 1];
            }
            else
            {
                edgeA = stripVerts[len - 1];
                edgeB = stripVerts[len - 2];
            }

            int canonEdgeA = canonId[edgeA];
            int canonEdgeB = canonId[edgeB];
            int lastTri = stripTris[^1];

            var lastPair = triJointPairs != null ? triJointPairs[lastTri] : default;

            // Collect valid neighbor candidates, separated by pair relationship
            int bestSameTri = -1, bestSameVert = -1;
            int bestCrossTri = -1, bestCrossVert = -1;
            SkinningReducer.JointPair bestCrossPair = default;

            foreach (int neighbor in neighbors[lastTri])
            {
                if (marked[neighbor] || trialVisited[neighbor]) continue;

                int na = triVerts[neighbor * 3], nb = triVerts[neighbor * 3 + 1], nc = triVerts[neighbor * 3 + 2];
                int ca = canonId[na], cb = canonId[nb], cc = canonId[nc];

                int newVert = -1;
                if (ca != canonEdgeA && ca != canonEdgeB) newVert = na;
                else if (cb != canonEdgeA && cb != canonEdgeB) newVert = nb;
                else if (cc != canonEdgeA && cc != canonEdgeB) newVert = nc;
                if (newVert < 0) continue;

                bool hasA = (ca == canonEdgeA || cb == canonEdgeA || cc == canonEdgeA);
                bool hasB = (ca == canonEdgeB || cb == canonEdgeB || cc == canonEdgeB);
                if (!hasA || !hasB) continue;

                if (!JgCheckUvContinuity(lastTri, neighbor, triVerts, canonId, uvs,
                        canonEdgeA, canonEdgeB))
                    continue;

                bool samePair = triJointPairs != null && triJointPairs[neighbor].Equals(lastPair);

                if (samePair)
                {
                    if (bestSameTri < 0)
                    {
                        bestSameTri = neighbor;
                        bestSameVert = newVert;
                    }
                }
                else
                {
                    if (bestCrossTri < 0)
                    {
                        bestCrossTri = neighbor;
                        bestCrossVert = newVert;
                        if (triJointPairs != null)
                            bestCrossPair = triJointPairs[neighbor];
                    }
                }
            }

            bool hasSame = bestSameTri >= 0;
            bool hasCross = bestCrossTri >= 0;
            if (!hasSame && !hasCross) break;

            int chosenTri = -1, chosenVert = -1;
            bool picked = false;

            if (inZigzag)
            {
                // We're in a zigzag run. nextWantPair tells us which pair to pick next.
                bool wantSame = nextWantPair.Equals(lastPair);

                if (wantSame && hasSame)
                {
                    chosenTri = bestSameTri;
                    chosenVert = bestSameVert;
                    nextWantPair = lastPair.Equals(zigzagPairA) ? zigzagPairB : zigzagPairA;
                    picked = true;
                }
                else if (!wantSame && hasCross && bestCrossPair.Equals(nextWantPair))
                {
                    chosenTri = bestCrossTri;
                    chosenVert = bestCrossVert;
                    nextWantPair = lastPair;
                    picked = true;
                }
                else
                {
                    inZigzag = false;
                }
            }

            if (!picked && triJointPairs != null && hasSame && hasCross)
            {
                // At a boundary with both sides available — consider starting zigzag.
                bool canComeBack = false;
                foreach (int nn in neighbors[bestCrossTri])
                {
                    if (marked[nn] || trialVisited[nn] || nn == lastTri) continue;
                    if (triJointPairs[nn].Equals(lastPair))
                    {
                        canComeBack = true;
                        break;
                    }
                }

                if (canComeBack)
                {
                    inZigzag = true;
                    zigzagPairA = lastPair;
                    zigzagPairB = bestCrossPair;
                    nextWantPair = lastPair; // after B, want A
                    chosenTri = bestCrossTri;
                    chosenVert = bestCrossVert;
                    picked = true;
                }
            }

            if (!picked)
            {
                // Standard: prefer same pair, fall back to cross
                if (hasSame)
                {
                    chosenTri = bestSameTri;
                    chosenVert = bestSameVert;
                }
                else
                {
                    chosenTri = bestCrossTri;
                    chosenVert = bestCrossVert;
                }
            }

            trialVisited[chosenTri] = true;
            trialList.Add(chosenTri);
            stripTris.Add(chosenTri);
            stripVerts.Add(chosenVert);
        }
    }

    private sealed class MutableMinHeap
    {
        private readonly List<(int Value, int OrigIndex)> _heap;
        private readonly int[] _finder;
        private int _pushCount;

        public MutableMinHeap(int capacity)
        {
            _heap = new List<(int, int)>(capacity);
            _finder = new int[capacity];
            _pushCount = 0;
        }

        public bool Empty => _heap.Count == 0;
        public int Top => _heap[0].Value;
        public int TopPosition => _heap[0].OrigIndex;

        public void Push(int value)
        {
            int id = _pushCount++;
            _finder[id] = _heap.Count;
            _heap.Add((value, id));
            Adjust(_heap.Count - 1);
        }

        public void Lock() { }

        public void Pop()
        {
            Swap(0, _heap.Count - 1);
            _heap.RemoveAt(_heap.Count - 1);
            if (_heap.Count > 0) Adjust(0);
        }

        public void Erase(int origIndex)
        {
            int j = _finder[origIndex];
            Swap(j, _heap.Count - 1);
            _heap.RemoveAt(_heap.Count - 1);
            if (j < _heap.Count) Adjust(j);
        }

        public bool Removed(int origIndex) => _finder[origIndex] >= _heap.Count;

        public int Peek(int origIndex) => _heap[_finder[origIndex]].Value;

        public void Update(int origIndex, int newValue)
        {
            int j = _finder[origIndex];
            _heap[j] = (newValue, _heap[j].OrigIndex);
            Adjust(j);
        }

        private void Adjust(int i)
        {
            int j = i;
            while (j > 0)
            {
                int parent = (j - 1) / 2;
                if (_heap[parent].Value <= _heap[j].Value) break;
                Swap(j, parent);
                j = parent;
            }

            i = j;
            while (true)
            {
                int left = 2 * i + 1;
                if (left >= _heap.Count) break;
                int right = left + 1;
                int smallest = i;
                if (_heap[left].Value < _heap[smallest].Value) smallest = left;
                if (right < _heap.Count && _heap[right].Value < _heap[smallest].Value) smallest = right;
                if (smallest == i) break;
                Swap(i, smallest);
                i = smallest;
            }
        }

        private void Swap(int a, int b)
        {
            (_heap[a], _heap[b]) = (_heap[b], _heap[a]);
            _finder[_heap[a].OrigIndex] = a;
            _finder[_heap[b].OrigIndex] = b;
        }
    }
}

