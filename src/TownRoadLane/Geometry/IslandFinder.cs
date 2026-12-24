using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;
using static TownRoadLane.Geometry.PolygonUtils;

namespace TownRoadLane.Geometry
{
    /// <summary>
    /// Finds the traffic islands of a junction: places its marking lines enclose and no lane
    /// drives over. The lines, cut where they cross, and the road mouths between neighbouring dots
    /// form a flat graph; every closed cell of the graph that is free of traffic is an island.
    /// </summary>
    public sealed class IslandFinder
    {
        // Smaller or thinner cells are not worth painting. Width is estimated as 2 * area /
        // perimeter, which is exact for a long strip.
        private const float kMinAreaM2 = 3f;
        private const float kMinWidthM = 0.35f;
        // Lines and lanes are different curves, so a lane may reach this far into an island, and
        // over this share of it.
        private const float kLaneToleranceM = 0.3f;
        private const float kMaxCoveredShare = 0.1f;
        private const int kPieceSteps = 24;
        private const int kAngleSteps = 16;
        private const int kLaneSteps = 16;
        private const int kProbesPerSide = 14;

        // Crossings closer than this are one point, also through others in between. Where three
        // lines meet, their crossings are centimetres apart and can follow each other in a
        // different order on each line, which would tangle the graph.
        private const float kSamePointM = 0.2f;
        // Three lines crossing each other form a small triangle. When two of its corners are one
        // point, the third one joins them from this far: half a triangle turns the order of its
        // sides around.
        private const float kSameTriangleM = 1f;
        // Where to compare the directions of pieces leaving one point, as a share of the shortest
        // one. Two lines can run apart and meet again at the next point: near either end they
        // are too close to tell which is on the left.
        private const float kCompareAt = 0.5f;
        private const int kNoLine = -1;

        /// <summary>One corner of an island, a dot or a crossing (the other index is -1), and
        /// whether the outline follows a line to the next corner.</summary>
        public struct Corner
        {
            public int dot, crossing;
            public bool followsLine;
        }

        // Pieces are stored in pairs, one per direction: the way back from piece i is i ^ 1.
        private struct Piece
        {
            public int from, to;
            public int line;
            // The part of the line, from tFrom to tTo; not set on a road mouth.
            public Bezier4x3 curve;
            public float tFrom, tTo;
            public List<float3> path;
        }

        private readonly int _dotCount;
        private readonly List<MarkingIntersectionAnchor> _crossings;
        // Dots, then the points where lines cross.
        private readonly List<float3> _points;
        private readonly int[] _pointOfCrossing;
        private readonly List<Piece> _pieces = new List<Piece>();
        private readonly List<(float2[] path, float reach, Bounds2 bounds)> _lanes = new List<(float2[], float, Bounds2)>();

        public IslandFinder(List<float3> dots, List<MarkingIntersectionAnchor> crossings)
        {
            _dotCount = dots.Count;
            _crossings = crossings;
            _points = new List<float3>(dots);
            _pointOfCrossing = new int[crossings.Count];
            for (int c = 0; c < crossings.Count; c++) _pointOfCrossing[c] = -1;
            for (int c = 0; c < crossings.Count; c++)
            {
                if (_pointOfCrossing[c] >= 0) continue;
                _pointOfCrossing[c] = _points.Count;
                _points.Add(crossings[c].position);
                MergeNearby(c);
            }
        }

        /// <summary>Gives the point of <paramref name="first"/> to all crossings that belong
        /// there.</summary>
        private void MergeNearby(int first)
        {
            var merged = new List<int> { first };
            var lines = new HashSet<int> { _crossings[first].lineA, _crossings[first].lineB };
            bool grew = true;
            while (grew)
            {
                grew = false;
                for (int c = first + 1; c < _crossings.Count; c++)
                {
                    if (_pointOfCrossing[c] >= 0) continue;
                    MarkingIntersectionAnchor crossing = _crossings[c];
                    float reach = lines.Contains(crossing.lineA) && lines.Contains(crossing.lineB) ? kSameTriangleM : kSamePointM;
                    if (!merged.Exists(m => DistSqXZ(_crossings[m].position, crossing.position) < reach * reach)) continue;
                    _pointOfCrossing[c] = _pointOfCrossing[first];
                    merged.Add(c);
                    lines.Add(crossing.lineA);
                    lines.Add(crossing.lineB);
                    grew = true;
                }
            }
        }

        /// <summary>Adds a marking line between two dots. <paramref name="line"/> is its index in
        /// the crossings.</summary>
        public void AddLine(int line, int source, int target, Bezier4x3 curve)
        {
            var stops = new List<(float t, int point)> { (0f, source), (1f, target) };
            for (int c = 0; c < _crossings.Count; c++)
            {
                if (_crossings[c].lineA == line) stops.Add((_crossings[c].tA, _pointOfCrossing[c]));
                if (_crossings[c].lineB == line) stops.Add((_crossings[c].tB, _pointOfCrossing[c]));
            }
            stops.Sort((a, b) => a.t.CompareTo(b.t));
            for (int s = 0; s + 1 < stops.Count; s++)
            {
                var (tFrom, from) = stops[s];
                var (tTo, to) = stops[s + 1];
                var path = new List<float3>(kPieceSteps + 1) { _points[from] };
                for (int i = 1; i < kPieceSteps; i++)
                    path.Add(MathUtils.Position(curve, math.lerp(tFrom, tTo, i / (float)kPieceSteps)));
                path.Add(_points[to]);
                AddPiece(new Piece { from = from, to = to, line = line, curve = curve, tFrom = tFrom, tTo = tTo, path = path });
            }
        }

        /// <summary>Adds the straight edge between two neighbouring dots of one road.</summary>
        public void AddMouth(int dotA, int dotB)
            => AddPiece(new Piece { from = dotA, to = dotB, line = kNoLine, path = new List<float3> { _points[dotA], _points[dotB] } });

        public void AddLane(Bezier4x3 curve, float halfWidth)
        {
            var path = new float2[kLaneSteps + 1];
            for (int i = 0; i <= kLaneSteps; i++) path[i] = MathUtils.Position(curve, i / (float)kLaneSteps).xz;
            float reach = halfWidth - kLaneToleranceM;
            var bounds = new Bounds2(path[0], path[0]);
            foreach (float2 point in path) bounds |= point;
            _lanes.Add((path, reach, MathUtils.Expand(bounds, reach)));
        }

        private void AddPiece(Piece piece)
        {
            if (piece.from == piece.to) return;
            _pieces.Add(piece);
            var back = new List<float3>(piece.path);
            back.Reverse();
            _pieces.Add(new Piece { from = piece.to, to = piece.from, line = piece.line, curve = piece.curve, tFrom = piece.tTo, tTo = piece.tFrom, path = back });
        }

        /// <summary>The islands, each as its corners in counter-clockwise order.</summary>
        public List<List<Corner>> Find()
        {
            var islands = new List<List<Corner>>();
            List<int>[] outgoing = SortedOutgoing();
            var visited = new bool[_pieces.Count];
            for (int start = 0; start < _pieces.Count; start++)
            {
                if (visited[start] || !outgoing[_pieces[start].from].Contains(start)) continue;
                var cell = new List<Piece>();
                var outline = new List<float3>();
                int current = start;
                do
                {
                    visited[current] = true;
                    Piece piece = _pieces[current];
                    cell.Add(piece);
                    for (int i = 0; i + 1 < piece.path.Count; i++) outline.Add(piece.path[i]);
                    // Keeping the cell on the left: at each point leave by the piece clockwise
                    // from the one just travelled.
                    List<int> exits = outgoing[piece.to];
                    current = exits[(exits.IndexOf(current ^ 1) + exits.Count - 1) % exits.Count];
                }
                while (current != start);
                if (IsIsland(cell, outline)) islands.Add(CornersOf(cell));
            }
            return islands;
        }

        /// <summary>The corner between two lines is the crossing of these two, also when others
        /// cross at the same point: the area then finds the line to follow from corner to
        /// corner.</summary>
        private List<Corner> CornersOf(List<Piece> cell)
        {
            var corners = new List<Corner>(cell.Count);
            for (int i = 0; i < cell.Count; i++)
            {
                Piece next = cell[i];
                int lineIn = cell[(i + cell.Count - 1) % cell.Count].line, lineOut = next.line;
                var corner = new Corner { dot = -1, crossing = -1, followsLine = lineOut != kNoLine };
                if (next.from < _dotCount) corner.dot = next.from;
                else
                {
                    int bestMatch = -1;
                    for (int c = 0; c < _crossings.Count; c++)
                    {
                        if (_pointOfCrossing[c] != next.from) continue;
                        bool hasIn = _crossings[c].lineA == lineIn || _crossings[c].lineB == lineIn;
                        bool hasOut = _crossings[c].lineA == lineOut || _crossings[c].lineB == lineOut;
                        int match = (hasIn ? 1 : 0) + (hasOut ? 1 : 0);
                        if (match <= bestMatch) continue;
                        bestMatch = match;
                        corner.crossing = c;
                    }
                }
                corners.Add(corner);
            }
            return corners;
        }

        /// <summary>Pieces leaving each point, counter-clockwise. Dead ends enclose nothing and
        /// are left out.</summary>
        private List<int>[] SortedOutgoing()
        {
            var outgoing = new List<int>[_points.Count];
            for (int i = 0; i < outgoing.Length; i++) outgoing[i] = new List<int>();
            for (int i = 0; i < _pieces.Count; i++) outgoing[_pieces[i].from].Add(i);

            // Not Stack: with the game's assemblies the compiler finds two of them.
            var deadEnds = new List<int>();
            for (int i = 0; i < outgoing.Length; i++) if (outgoing[i].Count == 1) deadEnds.Add(i);
            while (deadEnds.Count > 0)
            {
                int point = deadEnds[deadEnds.Count - 1];
                deadEnds.RemoveAt(deadEnds.Count - 1);
                if (outgoing[point].Count != 1) continue;
                int piece = outgoing[point][0];
                int other = _pieces[piece].to;
                outgoing[point].Clear();
                outgoing[other].Remove(piece ^ 1);
                if (outgoing[other].Count == 1) deadEnds.Add(other);
            }

            for (int point = 0; point < outgoing.Length; point++)
            {
                List<int> pieces = outgoing[point];
                if (pieces.Count < 2) continue;
                // Lines leave a dot in the same direction and fan out later, so they are compared
                // where they are all equally far from it. They do not cross before that: a
                // crossing would have ended the piece. A mouth runs across them at any distance.
                float shortest = float.MaxValue;
                foreach (int piece in pieces)
                    if (_pieces[piece].line != kNoLine) shortest = math.min(shortest, math.distance(_points[point].xz, _points[_pieces[piece].to].xz));
                var angles = new Dictionary<int, float>();
                foreach (int piece in pieces) angles[piece] = AngleAt(_pieces[piece], shortest * kCompareAt);
                pieces.Sort((a, b) => angles[a].CompareTo(angles[b]));
            }
            return outgoing;
        }

        /// <summary>Direction from the start of the piece to where it is <paramref name="radius"/>
        /// away from it. Taken from the curve itself: over the first metres lines from one dot are
        /// closer together than the error of a sampled path.</summary>
        private float AngleAt(Piece piece, float radius)
        {
            // From the point itself rather than the line's own crossing: merged crossings are a bit
            // apart, and the lines have to be compared from one place.
            float2 start = _points[piece.from].xz;
            float2 offset;
            if (piece.line == kNoLine) offset = _points[piece.to].xz - start;
            else
            {
                float near = piece.tFrom, far = piece.tTo;
                for (int i = 0; i < kAngleSteps; i++)
                {
                    float middle = (near + far) * 0.5f;
                    if (math.distance(start, MathUtils.Position(piece.curve, middle).xz) < radius) near = middle;
                    else far = middle;
                }
                offset = MathUtils.Position(piece.curve, far).xz - start;
            }
            return math.atan2(offset.y, offset.x);
        }

        private bool IsIsland(List<Piece> cell, List<float3> outline)
        {
            // An area needs three corners. A corner met twice means cells joined by a point.
            if (cell.Count < 3) return false;
            var seen = new HashSet<int>();
            foreach (Piece piece in cell) if (!seen.Add(piece.from)) return false;

            // The outside of the whole graph is a cell too, walked the other way round.
            float area = SignedAreaXZ(outline);
            if (area < kMinAreaM2) return false;
            float perimeter = 0f;
            for (int i = 0; i < outline.Count; i++) perimeter += math.distance(outline[i].xz, outline[(i + 1) % outline.Count].xz);
            return 2f * area / perimeter >= kMinWidthM && !IsDrivenOver(outline);
        }

        private bool IsDrivenOver(List<float3> outline)
        {
            float2 min = float.MaxValue, max = float.MinValue;
            foreach (float3 p in outline) { min = math.min(min, p.xz); max = math.max(max, p.xz); }
            int inside = 0, covered = 0;
            for (int i = 0; i < kProbesPerSide; i++)
            {
                for (int j = 0; j < kProbesPerSide; j++)
                {
                    float2 p = math.lerp(min, max, (new float2(i, j) + 0.5f) / kProbesPerSide);
                    if (!ContainsXZ(outline, new float3(p.x, 0f, p.y))) continue;
                    inside++;
                    if (IsOnLane(p)) covered++;
                }
            }
            // A sliver between the probes says nothing about traffic: leave it unpainted.
            return inside == 0 || covered > inside * kMaxCoveredShare;
        }

        private bool IsOnLane(float2 point)
        {
            foreach (var (path, reach, bounds) in _lanes)
            {
                if (!MathUtils.Intersect(bounds, point)) continue;
                for (int i = 0; i + 1 < path.Length; i++)
                    if (MathUtils.DistanceSquared(new Line2.Segment(path[i], path[i + 1]), point, out _) < reach * reach) return true;
            }
            return false;
        }
    }
}
