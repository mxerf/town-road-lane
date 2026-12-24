using Unity.Collections;
using Unity.Entities;
using TownRoadLane.Components;
using TownRoadLane.Systems.Topology;
using TownRoadLane.Utilities;

namespace TownRoadLane.Systems.Auto
{
    // Which lines and fills of a node are the automatic marking's own.
    internal static partial class AutoMarker
    {
        public static bool IsOwn(EntityManager em, Entity node, MarkingLine line)
        {
            if (!em.HasBuffer<AutoMarkingLine>(node)) return false;
            var own = em.GetBuffer<AutoMarkingLine>(node, isReadOnly: true);
            for (int i = 0; i < own.Length; i++) if (own[i].Matches(line)) return true;
            return false;
        }

        /// <summary>Call before the user changes or deletes a line. Changing one the marking drew
        /// stops it from being redrawn, which would undo the change.</summary>
        public static void NoteLineEdit(EntityManager em, Entity node, int lineIndex)
        {
            if (!em.HasComponent<AutoMarking>(node) || !em.HasBuffer<MarkingLine>(node)) return;
            var lines = em.GetBuffer<MarkingLine>(node, isReadOnly: true);
            if (lineIndex >= 0 && lineIndex < lines.Length && IsOwn(em, node, lines[lineIndex])) MarkEdited(em, node);
        }

        /// <summary>The same for a fill.</summary>
        public static void NoteAreaEdit(EntityManager em, Entity node, int areaIndex)
        {
            if (!em.HasComponent<AutoMarking>(node) || !em.HasBuffer<AutoMarkingArea>(node)) return;
            if (!TryHashCorners(em, node, areaIndex, out int hash)) return;
            var own = em.GetBuffer<AutoMarkingArea>(node, isReadOnly: true);
            for (int i = 0; i < own.Length; i++)
            {
                if (own[i].cornersHash != hash) continue;
                MarkEdited(em, node);
                return;
            }
        }

        /// <summary>The node has no automatic marking any more. What is still drawn stays as the
        /// user's own.</summary>
        public static void Forget(EntityManager em, Entity node)
        {
            if (em.HasComponent<AutoMarking>(node)) em.RemoveComponent<AutoMarking>(node);
            if (em.HasBuffer<AutoMarkingLine>(node)) em.RemoveComponent<AutoMarkingLine>(node);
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

        /// <summary>Removes what the marking drew, as far as it is still there. Returns the number
        /// of lines removed.</summary>
        private static int RemoveOwn(EntityManager em, Entity node)
        {
            // Fills go first, while the lines their corners refer to are still there.
            if (em.HasBuffer<AutoMarkingArea>(node) && em.HasBuffer<MarkingArea>(node))
            {
                using var own = em.GetBuffer<AutoMarkingArea>(node, isReadOnly: true).ToNativeArray(Allocator.Temp);
                foreach (AutoMarkingArea area in own)
                {
                    int index = FindArea(em, node, area.cornersHash);
                    if (index >= 0) MarkingAreaTopologySystem.RemoveArea(em, node, index);
                }
            }

            if (!em.HasBuffer<AutoMarkingLine>(node)) return 0;
            int removed = 0;
            var lines = em.GetBuffer<MarkingLine>(node);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                if (!IsOwn(em, node, lines[i])) continue;
                lines.RemoveAt(i);
                MarkingTopologySystem.OnLineRemoved(em, node, i);
                removed++;
            }
            return removed;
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
