using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Tool;
using TownRoadLane.Utilities;
using static TownRoadLane.Systems.Auto.AutoMarkingRules;

namespace TownRoadLane.Systems.Auto
{
    /// <summary>
    /// Automatic marking of an ordinary junction: reads the lanes the game has already built on
    /// the node and draws what <see cref="AutoMarkingRules"/> decide for them.
    ///
    /// Lane connections edited with the Traffic mod need no special case: it replaces the node's
    /// lanes with its own of the same kind, so the lanes read here already follow its settings.
    ///
    /// The result is ordinary <see cref="MarkingLine"/>s and areas between ordinary dots. What
    /// was drawn is remembered on the node (<see cref="AutoMarking"/>), so that it can be replaced
    /// later; lines and areas of the user are kept.
    /// </summary>
    internal static partial class AutoMarker
    {
        private static readonly ILog log = Mod.log;

        // AutoMarking.lanesHash of a node whose marking was taken off for want of lanes.
        private const int kNothingDrawn = 0;
        // Positions are compared in steps of 10 cm.
        private const float kAutoHashStepsPerM = 10f;

        /// <summary>Marks the node at the given level, replacing its earlier automatic marking
        /// together with what the user changed in it.</summary>
        public static void Draw(EntityManager em, Entity node, AutoMarkingLevel level)
        {
            if (TryReadNode(em, node, out Junction junction)) Draw(em, node, level, junction);
        }

        /// <summary>Takes the automatic marking off the node.</summary>
        public static void Remove(EntityManager em, Entity node)
        {
            if (!em.HasComponent<AutoMarking>(node)) return;
            Erase(em, node);
            Forget(em, node);
        }

        private static void Erase(EntityManager em, Entity node)
        {
            RemoveOwnAreas(em, node);
            List<HeldCorner> held = HoldCorners(em, node);
            RemoveOwnLines(em, node);
            RestoreCorners(em, node, held);
            EmptyBuffer<AutoMarkingLine>(em, node);
            EmptyBuffer<AutoMarkingCut>(em, node);
            EmptyBuffer<AutoMarkingArea>(em, node);
            em.MarkUpdated(node);
        }

        /// <summary>Whether the node can be marked automatically at all.</summary>
        public static bool Supports(EntityManager em, Entity node)
            => node != Entity.Null && em.HasBuffer<Game.Net.SubLane>(node) && !em.HasComponent<Game.Net.Roundabout>(node);

        /// <summary>Draws the marking again if the lanes are no longer the ones it was drawn for.
        /// Leaves it alone when the user has changed it or has turned the redraw off. Returns
        /// whether the lines of the node were replaced.</summary>
        public static bool Redraw(EntityManager em, Entity node)
        {
            var marking = em.GetComponentData<AutoMarking>(node);
            if (!marking.keepUpdated || marking.edited) return false;
            if (!TryReadNode(em, node, out Junction junction))
            {
                // A roundabout now, or no lanes left. The choice stays with the node, so the
                // marking comes back when there are lanes again.
                if (marking.lanesHash == kNothingDrawn) return false;
                Erase(em, node);
                marking.lanesHash = kNothingDrawn;
                em.SetComponentData(node, marking);
                log.Info($"auto: node #{node.Index}: nothing to mark any more");
                return true;
            }
            if (HashLanes(junction) == marking.lanesHash && OwnLinesHaveDots(em, node, junction.dots)) return false;
            log.Info($"auto: node #{node.Index}: lanes changed, redrawing");
            Draw(em, node, marking.level, junction);
            return true;
        }

        /// <summary>False when a line starts or ends at a road that has been replaced: the new one
        /// can have exactly the same lanes in the same place.</summary>
        private static bool OwnLinesHaveDots(EntityManager em, Entity node, List<MarkingEndpoint> dots)
        {
            if (!em.HasBuffer<AutoMarkingLine>(node)) return true;
            var own = em.GetBuffer<AutoMarkingLine>(node, isReadOnly: true);
            for (int i = 0; i < own.Length; i++)
            {
                AutoMarkingLine line = own[i];
                if (line.sourceEdge == Entity.Null) continue;
                if (!dots.Exists(dot => dot.edge == line.sourceEdge && dot.gapIndex == line.sourceGapIndex)
                    || !dots.Exists(dot => dot.edge == line.targetEdge && dot.gapIndex == line.targetGapIndex)) return false;
            }
            return true;
        }

        private static bool TryReadNode(EntityManager em, Entity node, out Junction junction)
        {
            junction = null;
            if (!Supports(em, node)) return false;
            junction = AutoMarkingRules.Read(MarkingEndpointExtractor.Extract(em, node, log: false), ReadGameLanes(em, node));
            if (junction.lanes.Count > 0) return true;
            log.Info($"auto: node #{node.Index}: {junction.traffic.Count} car lane(s), none matched to dots");
            return false;
        }

        public static List<GameLane> ReadGameLanes(EntityManager em, Entity node)
        {
            var result = new List<GameLane>();
            var subLanes = em.GetBuffer<Game.Net.SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!em.HasComponent<Curve>(lane) || !em.HasComponent<CarLane>(lane)) continue;
                // A master lane is the container of a lane group; secondary lanes are markings.
                if (em.HasComponent<MasterLane>(lane) || em.HasComponent<SecondaryLane>(lane)) continue;
                result.Add(new GameLane { curve = em.GetComponentData<Curve>(lane).m_Bezier, flags = em.GetComponentData<CarLane>(lane).m_Flags });
            }
            return result;
        }

        private static void Draw(EntityManager em, Entity node, AutoMarkingLevel level, Junction junction)
        {
            if (!em.HasBuffer<MarkingLine>(node)) em.AddBuffer<MarkingLine>(node);
            if (!em.HasBuffer<MarkingSegment>(node)) em.AddBuffer<MarkingSegment>(node);
            RemoveOwnAreas(em, node);
            List<HeldCorner> held = HoldCorners(em, node);
            int removed = RemoveOwnLines(em, node);

            var existing = new List<MarkingLine>();
            foreach (MarkingLine line in em.GetBuffer<MarkingLine>(node, isReadOnly: true)) existing.Add(line);
            Drawing drawing = AutoMarkingRules.Draw(junction, existing, level, MarkingNodeToolSystem.kMaxLinesPerNode);
            if (drawing.leftOut > 0) log.Warn($"auto: node #{node.Index}: no room for {drawing.leftOut} line(s)");

            var lines = em.GetBuffer<MarkingLine>(node);
            foreach (MarkingLine line in drawing.lines) lines.Add(line);
            var segments = em.GetBuffer<MarkingSegment>(node);
            foreach (MarkingSegment segment in drawing.segments) segments.Add(segment);
            List<int> islands = AddIslands(em, node, drawing.islands);
            RestoreCorners(em, node, held);
            Remember(em, node, level, existing.Count, drawing.lines, islands, HashLanes(junction));
            em.MarkUpdated(node);

            int main = 0, yielding = 0;
            foreach (AutoLane lane in junction.lanes)
            {
                if (lane.priority > 0) main++;
                if (lane.priority < 0) yielding++;
            }
            // The first thing to look at when a junction comes out wrong.
            log.Info($"auto: node #{node.Index}: level {level}, {junction.traffic.Count} car lane(s), {junction.lanes.Count} matched to dots ({main} main, {yielding} yielding), {removed} line(s) replaced, {drawing.lines.Count} added, {islands.Count} island(s)");
        }

        /// <summary><paramref name="lines"/> are the node's lines from <paramref name="firstLine"/>
        /// on.</summary>
        private static void Remember(EntityManager em, Entity node, AutoMarkingLevel level, int firstLine, List<MarkingLine> lines, List<int> islands, int lanesHash)
        {
            bool known = em.HasComponent<AutoMarking>(node);
            AutoMarking marking = known ? em.GetComponentData<AutoMarking>(node) : new AutoMarking { keepUpdated = true };
            marking.level = level;
            marking.edited = false;
            marking.lanesHash = lanesHash;
            if (known) em.SetComponentData(node, marking);
            else em.AddComponentData(node, marking);

            EmptyBuffer<AutoMarkingCut>(em, node);
            var ownLines = EmptyBuffer<AutoMarkingLine>(em, node);
            foreach (MarkingLine line in lines) ownLines.Add(new AutoMarkingLine(line, isCut: false));
            // A line has segments at this point only if the marking has cut it.
            var cuts = em.GetBuffer<AutoMarkingCut>(node);
            var segments = em.GetBuffer<MarkingSegment>(node, isReadOnly: true);
            for (int i = 0; i < segments.Length; i++)
            {
                int index = segments[i].lineIndex - firstLine;
                if (index < 0 || index >= ownLines.Length) continue;
                ownLines.ElementAt(index).isCut = true;
                if (segments[i].tStart > 0f) cuts.Add(new AutoMarkingCut { line = index, t = segments[i].tStart });
            }
            var ownAreas = EmptyBuffer<AutoMarkingArea>(em, node);
            foreach (int hash in islands) ownAreas.Add(new AutoMarkingArea { cornersHash = hash });
        }

        private static DynamicBuffer<T> EmptyBuffer<T>(EntityManager em, Entity node) where T : unmanaged, IBufferElementData
        {
            var buffer = em.HasBuffer<T>(node) ? em.GetBuffer<T>(node) : em.AddBuffer<T>(node);
            buffer.Clear();
            return buffer;
        }

        /// <summary>Fingerprint of everything the marking depends on, including the numbers of the
        /// dots: turning a road around changes nothing else. The order of the lanes and the
        /// entities behind them do not count, and positions are rounded: a rebuild that
        /// changes nothing, or a load, must give the same value.</summary>
        private static int HashLanes(Junction junction)
        {
            ulong sum = 0;
            foreach (MarkingEndpoint dot in junction.dots) sum += HashOf(1, dot.gapIndex, dot.position);
            foreach (AutoLane lane in junction.lanes)
                sum += HashOf(lane.isMerging ? 4 : 2, lane.priority, lane.fromLeft.position, lane.fromRight.position, lane.toLeft.position, lane.toRight.position);
            foreach (Bezier4x3 lane in junction.traffic) sum += HashOf(3, 0, lane.a, lane.d);
            return (int)(sum ^ (sum >> 32));
        }

        private static ulong HashOf(int kind, int value, params float3[] points)
        {
            var h = Fnv1a.Create();
            h.Add(kind);
            h.Add(value);
            foreach (float3 point in points)
            {
                var rounded = (int2)math.round(point.xz * kAutoHashStepsPerM);
                h.Add(rounded.x);
                h.Add(rounded.y);
            }
            return h.Value;
        }
    }
}
