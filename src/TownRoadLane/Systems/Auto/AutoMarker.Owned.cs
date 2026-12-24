using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Topology;
using TownRoadLane.Utilities;

namespace TownRoadLane.Systems.Auto
{
    // Which lines and fills of a node are the automatic marking's own.
    internal static partial class AutoMarker
    {
        private static int FindOwn(EntityManager em, Entity node, MarkingLine line)
        {
            if (!em.HasBuffer<AutoMarkingLine>(node)) return -1;
            var own = em.GetBuffer<AutoMarkingLine>(node, isReadOnly: true);
            for (int i = 0; i < own.Length; i++) if (own[i].Matches(line)) return i;
            return -1;
        }

        /// <summary>False unless the marking has drawn this line and cut it itself. Otherwise adds
        /// the cuts to <paramref name="into"/>; there may be none.</summary>
        public static bool TryGetCuts(EntityManager em, Entity node, MarkingLine line, List<float> into)
        {
            int index = FindOwn(em, node, line);
            if (index < 0 || !em.HasBuffer<AutoMarkingCut>(node)
                || !em.GetBuffer<AutoMarkingLine>(node, isReadOnly: true)[index].isCut) return false;
            var cuts = em.GetBuffer<AutoMarkingCut>(node, isReadOnly: true);
            for (int i = 0; i < cuts.Length; i++) if (cuts[i].line == index) into.Add(cuts[i].t);
            return true;
        }

        /// <summary>Call before the user changes or deletes a line. Changing one the marking drew
        /// stops it from being redrawn, which would undo the change.</summary>
        public static void NoteLineEdit(EntityManager em, Entity node, int lineIndex, bool isDeleted = false)
        {
            if (!em.HasComponent<AutoMarking>(node) || !em.HasBuffer<MarkingLine>(node)) return;
            var lines = em.GetBuffer<MarkingLine>(node, isReadOnly: true);
            if (lineIndex < 0 || lineIndex >= lines.Length) return;
            int index = FindOwn(em, node, lines[lineIndex]);
            if (index < 0) return;
            MarkEdited(em, node);
            // A line drawn there later is the user's. The entry stays: cuts refer to it by index.
            if (isDeleted) em.GetBuffer<AutoMarkingLine>(node).ElementAt(index) = default;
        }

        /// <summary>The same for a fill.</summary>
        public static void NoteAreaEdit(EntityManager em, Entity node, int areaIndex, bool isDeleted = false)
        {
            if (!em.HasComponent<AutoMarking>(node) || !em.HasBuffer<AutoMarkingArea>(node)) return;
            if (!TryHashCorners(em, node, areaIndex, out int hash)) return;
            var own = em.GetBuffer<AutoMarkingArea>(node);
            for (int i = 0; i < own.Length; i++)
            {
                if (own[i].cornersHash != hash) continue;
                MarkEdited(em, node);
                if (isDeleted) own.RemoveAt(i);
                return;
            }
        }

        /// <summary>The node has no automatic marking any more. What is still drawn stays as the
        /// user's own.</summary>
        public static void Forget(EntityManager em, Entity node)
        {
            if (em.HasComponent<AutoMarking>(node)) em.RemoveComponent<AutoMarking>(node);
            if (em.HasBuffer<AutoMarkingLine>(node)) em.RemoveComponent<AutoMarkingLine>(node);
            if (em.HasBuffer<AutoMarkingCut>(node)) em.RemoveComponent<AutoMarkingCut>(node);
            if (em.HasBuffer<AutoMarkingArea>(node)) em.RemoveComponent<AutoMarkingArea>(node);
        }

        private static void MarkEdited(EntityManager em, Entity node)
        {
            var marking = em.GetComponentData<AutoMarking>(node);
            if (marking.edited) return;
            marking.edited = true;
            em.SetComponentData(node, marking);
            log.Debug($"auto: node #{node.Index} changed by hand, no longer redrawn");
        }

        private static void RemoveOwnAreas(EntityManager em, Entity node)
        {
            if (!em.HasBuffer<AutoMarkingArea>(node) || !em.HasBuffer<MarkingArea>(node)) return;
            using var own = em.GetBuffer<AutoMarkingArea>(node, isReadOnly: true).ToNativeArray(Allocator.Temp);
            foreach (AutoMarkingArea area in own)
            {
                int index = FindArea(em, node, area.cornersHash);
                if (index >= 0) MarkingAreaTopologySystem.RemoveArea(em, node, index);
            }
        }

        /// <summary>Returns the number of lines removed.</summary>
        private static int RemoveOwnLines(EntityManager em, Entity node)
        {
            if (!em.HasBuffer<AutoMarkingLine>(node) || !em.HasBuffer<MarkingLine>(node)) return 0;
            int removed = 0;
            var lines = em.GetBuffer<MarkingLine>(node);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                if (FindOwn(em, node, lines[i]) < 0) continue;
                lines.RemoveAt(i);
                MarkingTopologySystem.OnLineRemoved(em, node, i);
                removed++;
            }
            return removed;
        }

        private const float kSamePlaceM = 0.3f;

        /// <summary>A corner of a user's fill that lies where two lines cross.</summary>
        private struct HeldCorner
        {
            public int vertex;
            public AutoMarkingLine lineA, lineB;
        }

        /// <summary>Corners refer to crossings by the index of the lines, which does not survive
        /// replacing them. This notes which lines they are; <see cref="RestoreCorners"/> finds the
        /// new ones. Call when the marking's own fills are gone.</summary>
        private static List<HeldCorner> HoldCorners(EntityManager em, Entity node)
        {
            var held = new List<HeldCorner>();
            if (!em.HasBuffer<MarkingAreaVertex>(node) || !em.HasBuffer<MarkingLine>(node)) return held;
            var vertices = em.GetBuffer<MarkingAreaVertex>(node, isReadOnly: true);
            var lines = em.GetBuffer<MarkingLine>(node, isReadOnly: true);
            for (int i = 0; i < vertices.Length; i++)
            {
                if (vertices[i].kind != AreaAnchorKind.LineIntersection) continue;
                MarkingIntersectionExtractor.Unpack(vertices[i].refIndex, out int a, out int b, out int _);
                var corner = new HeldCorner { vertex = i };
                if (a < lines.Length && b < lines.Length)
                {
                    corner.lineA = new AutoMarkingLine(lines[a], false);
                    corner.lineB = new AutoMarkingLine(lines[b], false);
                }
                held.Add(corner);
            }
            return held;
        }

        /// <summary>Points the corners at the crossing of the same two lines, or else at one in
        /// the place where the corner was put: the lines come back with new dots after a road is
        /// replaced. Without either the fill keeps its last shape.</summary>
        private static void RestoreCorners(EntityManager em, Entity node, List<HeldCorner> held)
        {
            if (held.Count == 0) return;
            List<MarkingIntersectionAnchor> crossings = MarkingIntersectionExtractor.ExtractAll(em, node);
            var vertices = em.GetBuffer<MarkingAreaVertex>(node);
            var lines = em.GetBuffer<MarkingLine>(node, isReadOnly: true);
            foreach (HeldCorner corner in held)
            {
                MarkingAreaVertex vertex = vertices[corner.vertex];
                vertex.refIndex = MarkingIntersectionExtractor.kNoCrossing;
                // Two lines can cross more than once: the nearest crossing counts.
                float nearest = float.MaxValue;
                bool foundLines = false;
                foreach (MarkingIntersectionAnchor crossing in crossings)
                {
                    MarkingLine a = lines[crossing.lineA], b = lines[crossing.lineB];
                    bool sameLines = (corner.lineA.Joins(a) && corner.lineB.Joins(b)) || (corner.lineA.Joins(b) && corner.lineB.Joins(a));
                    if (foundLines && !sameLines) continue;
                    float distance = PolygonUtils.DistSqXZ(crossing.position, vertex.refPos);
                    if (!sameLines && distance > kSamePlaceM * kSamePlaceM) continue;
                    if (sameLines == foundLines && distance >= nearest) continue;
                    foundLines = sameLines;
                    nearest = distance;
                    vertex.refIndex = crossing.PackedRef;
                }
                vertices[corner.vertex] = vertex;
            }
            if (em.HasComponent<MarkingAreaTopologyState>(node))
                em.SetComponentData(node, new MarkingAreaTopologyState { combinedHash = 0 });
        }

        /// <summary>Index of the area with these corners, or -1.</summary>
        private static int FindArea(EntityManager em, Entity node, int cornersHash)
        {
            int count = em.GetBuffer<MarkingArea>(node, isReadOnly: true).Length;
            for (int i = 0; i < count; i++)
                if (TryHashCorners(em, node, i, out int hash) && hash == cornersHash) return i;
            return -1;
        }

        private static bool TryHashCorners(EntityManager em, Entity node, int areaIndex, out int hash)
        {
            hash = 0;
            if (!em.HasBuffer<MarkingArea>(node) || !em.HasBuffer<MarkingAreaVertex>(node)) return false;
            var areas = em.GetBuffer<MarkingArea>(node, isReadOnly: true);
            var vertices = em.GetBuffer<MarkingAreaVertex>(node, isReadOnly: true);
            if (areaIndex < 0 || areaIndex >= areas.Length) return false;
            MarkingArea area = areas[areaIndex];
            if (area.firstVertex < 0 || area.firstVertex + area.vertexCount > vertices.Length) return false;

            var h = Fnv1a.Create();
            for (int i = 0; i < area.vertexCount; i++)
            {
                var position = vertices[area.firstVertex + i].refPos;
                h.Add(position.x);
                h.Add(position.z);
            }
            hash = h.Value32;
            return true;
        }
    }
}
