using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;

namespace TownRoadLane.Systems.Auto
{
    // Rules of the automatic marking: what to leave out at level Auto. They only count and
    // compare, so equal junctions stay equal, and so do the matching lines of a symmetric one.
    internal static partial class AutoMarkingRules
    {
        // A guide line that crosses more lines than this is no longer a guide.
        private const int kAutoMaxCrossings = 2;
        // Lines meet at the ends of roads; that is not crossing.
        private const float kAutoMeetingM = 1f;
        private const float kAutoPieceReachM = 0.5f;
        private const int kAutoCrossingSamples = 24;

        /// <summary>Takes lines out of a tangle. Guide lines go all together: one that happens to
        /// cross less than the others would look like a mistake. Those that an island leans on, or
        /// that are the edge of a road at first, only lose the part that is in traffic.</summary>
        private static void Lighten(List<AutoLine> wanted, Junction junction, List<MarkingLine> existing)
        {
            bool[] isDiagonal = FindDiagonals(wanted, junction);
            List<List<float2[]>> painted = wanted.ConvertAll(line => PaintedPieces(line, junction));
            var isTangled = new bool[wanted.Count];
            for (int i = 0; i < wanted.Count; i++)
            {
                if (!wanted[i].dashedInTraffic) continue;
                // The dashes between lanes going straight on are sparse and do not count.
                int crossings = 0;
                for (int j = 0; j < wanted.Count; j++)
                    if (j != i && !isDiagonal[j] && !wanted[j].isStraightDivider && IsCrossedBy(painted[i], painted[j], wanted[i])) crossings++;
                isTangled[i] = crossings > kAutoMaxCrossings;
            }
            bool hasTangle = Array.IndexOf(isTangled, true) >= 0;
            if (!hasTangle && Array.IndexOf(isDiagonal, true) < 0) return;

            HashSet<int> aroundIslands = LinesAroundIslands(Draw(wanted, junction, existing, withIslands: true, int.MaxValue), existing.Count);
            for (int i = wanted.Count - 1; i >= 0; i--)
            {
                AutoLine line = wanted[i];
                bool isLoose = !aroundIslands.Contains(i);
                bool isGuide = hasTangle && line.isGuide && RunsThroughTraffic(line, junction);
                if (isLoose && (isDiagonal[i] || (isGuide && !IsEdgeAtFirst(line, junction)))) wanted.RemoveAt(i);
                else if (isGuide || isTangled[i])
                {
                    // Lanes that turn together stay apart where they leave the road.
                    line.dashedInTraffic = false;
                    wanted[i] = line;
                }
            }
        }

        /// <summary>Which of the new lines the outlines of the islands run along or end at.
        /// </summary>
        private static HashSet<int> LinesAroundIslands(Drawing drawing, int firstLine)
        {
            var found = new HashSet<int>();
            foreach (MarkingAreaVertex[] island in drawing.islands)
            {
                for (int i = 0; i < island.Length; i++)
                {
                    MarkingAreaVertex corner = island[i], next = island[(i + 1) % island.Length];
                    if (corner.kind == AreaAnchorKind.LineIntersection)
                    {
                        MarkingIntersectionExtractor.Unpack(corner.refIndex, out int a, out int b, out _);
                        found.Add(a - firstLine);
                        found.Add(b - firstLine);
                    }
                    else if (next.kind == AreaAnchorKind.LaneEndpoint)
                    {
                        found.Add(drawing.lines.FindIndex(line => Joins(line, corner, next) || Joins(line, next, corner)));
                    }
                }
            }
            return found;

            bool Joins(MarkingLine line, MarkingAreaVertex from, MarkingAreaVertex to)
                => line.sourceEdge == from.refEdgeA && line.sourceGapIndex == from.refGap && line.targetEdge == to.refEdgeA && line.targetGapIndex == to.refGap;
        }

        /// <summary>Of two lines that go straight on from one dot, the one that shifts more, if
        /// most of it is in traffic: it only runs across the road at a narrow angle.</summary>
        private static bool[] FindDiagonals(List<AutoLine> wanted, Junction junction)
        {
            var found = new bool[wanted.Count];
            if (IsOneRoad(junction)) return found;
            for (int i = 0; i < found.Length; i++)
            {
                AutoLine line = wanted[i];
                found[i] = !line.isTurn
                    && wanted.Exists(other => !other.isTurn && SharesOneDot(line, other) && Shift(other) < Shift(line) - kAutoSameShiftM)
                    && StepsInTraffic(line, junction) * 2 > kAutoStretchSteps;
            }
            return found;

            float Shift(AutoLine line)
            {
                float2 across = line.to.position.xz - line.from.position.xz, from = line.from.tangent, to = line.to.tangent;
                return math.abs(across.x * from.y - across.y * from.x) + math.abs(across.x * to.y - across.y * to.x);
            }
        }

        private static bool SharesOneDot(AutoLine a, AutoLine b)
        {
            bool SameRoads(MarkingEndpoint from, MarkingEndpoint to) => a.from.edge == from.edge && a.to.edge == to.edge && SameDot(a.from, from) != SameDot(a.to, to);
            return SameRoads(b.from, b.to) || SameRoads(b.to, b.from);
        }

        /// <summary>The inside of a right turn is the edge of the road, and hardly in traffic.
        /// </summary>
        private static bool RunsThroughTraffic(AutoLine line, Junction junction) => StepsInTraffic(line, junction) * 4 > kAutoStretchSteps;

        /// <summary>True when an end of the line has no traffic across it for a while.</summary>
        private static bool IsEdgeAtFirst(AutoLine line, Junction junction)
        {
            Bezier4x3 curve = CurveOf(line, junction);
            Paint[] steps = PaintSteps(curve, line, junction.lanes);
            int first = Array.FindIndex(steps, paint => paint != Paint.Own), last = Array.FindLastIndex(steps, paint => paint != Paint.Own);
            return LengthBetween(curve, 0f, first / (float)kAutoStretchSteps) > kAutoMinLoosePieceM
                || LengthBetween(curve, (last + 1f) / kAutoStretchSteps, 1f) > kAutoMinLoosePieceM;
        }

        private static int StepsInTraffic(AutoLine line, Junction junction)
            => Array.FindAll(PaintSteps(CurveOf(line, junction), line, junction.lanes), paint => paint != Paint.Own).Length;

        private static Bezier4x3 CurveOf(AutoLine line, Junction junction)
            => MarkingCurveBuilder.Build(junction.dots, line.from, line.to, ToMarkingLine(line).curvature);

        /// <summary>The visible parts of a line, each a little longer than drawn: they end at the
        /// border of a lane, which is where the next line runs, and rounding would decide whether
        /// the two cross.</summary>
        private static List<float2[]> PaintedPieces(AutoLine line, Junction junction)
        {
            Bezier4x3 curve = CurveOf(line, junction);
            var segments = new List<MarkingSegment>();
            AddStretches(segments, 0, line, curve, junction.lanes);
            float reach = kAutoPieceReachM / math.max(kAutoPieceReachM, LengthBetween(curve, 0f, 1f));
            var pieces = new List<float2[]>();
            foreach (MarkingSegment segment in segments)
            {
                if (!segment.visible) continue;
                float start = math.max(0f, segment.tStart - reach), end = math.min(1f, segment.tEnd + reach);
                var piece = new float2[math.max(2, (int)math.ceil((end - start) * kAutoCrossingSamples) + 1)];
                for (int i = 0; i < piece.Length; i++) piece[i] = MathUtils.Position(curve, math.lerp(start, end, i / (piece.Length - 1f))).xz;
                pieces.Add(piece);
            }
            return pieces;
        }

        private static bool IsCrossedBy(List<float2[]> pieces, List<float2[]> others, AutoLine line)
        {
            foreach (float2[] piece in pieces)
                foreach (float2[] other in others)
                    for (int i = 0; i + 1 < piece.Length; i++)
                        for (int j = 0; j + 1 < other.Length; j++)
                        {
                            if (!MathUtils.Intersect(new Line2.Segment(piece[i], piece[i + 1]), new Line2.Segment(other[j], other[j + 1]), out float2 t)) continue;
                            float2 point = math.lerp(piece[i], piece[i + 1], t.x);
                            if (math.distance(point, line.from.position.xz) > kAutoMeetingM && math.distance(point, line.to.position.xz) > kAutoMeetingM) return true;
                        }
            return false;
        }
    }
}
