using System;
using System.Collections.Generic;
using System.Diagnostics;
using Game.Common;
using Unity.Entities;
using TownRoadLane.Components;
using TownRoadLane.Systems.Auto;
using TownRoadLane.Systems.Topology;
using TownRoadLane.Utilities;

namespace TownRoadLane.Systems.Tool
{
    /// <summary>What a recorded edit did. Only used to decide which consecutive edits merge
    /// into one undo step (see <see cref="MarkingHistory.Record"/>).</summary>
    public enum MarkingEditKind
    {
        ToggleLine,
        RouteAroundRing,
        CloseArea,
        ToggleSegment,
        SetSegmentStyle,
        SetLineStyle,
        SetLineCurvature,
        DeleteLine,
        ToggleVanillaMarkings,
        SetAreaStyle,
        SetAreaThickness,
        SetAreaSpacing,
        SetAreaAngle,
        SetAreaOpacity,
        SetAreaRotation,
        ResetAreaPattern,
        ToggleAreaVisible,
        DeleteArea,
        ResetNode,
        AutoMark,
    }

    /// <summary>
    /// Undo and redo for the marking tool, one history per road node. Each step is a full copy
    /// of the node's marking data taken before a user action; undo writes the previous copy back
    /// and lets the topology and emission systems redraw, exactly as they do after a normal edit.
    ///
    /// What a copy holds:
    ///   - <see cref="MarkingLine"/>, <see cref="MarkingArea"/>, <see cref="MarkingAreaVertex"/>
    ///     and the node's <see cref="MarkingOverride"/>: what the user authored.
    ///   - <see cref="MarkingSegment"/>: rebuilt from the lines, but it carries the per-segment
    ///     visibility and style, and the rebuild inherits those from the segments it finds.
    ///   - <see cref="MarkingAreaPiece"/> and <see cref="MarkingAreaPieceVertex"/>: rebuilt from
    ///     the areas, but they carry per-piece visibility and are the fallback outline of an area
    ///     whose anchors no longer resolve.
    ///   - <see cref="AutoMarking"/> and its lists: which of these the automatic marking drew.
    /// The two topology hashes are not copied; a restore resets them so both rebuilds run.
    ///
    /// Kept in memory only and never saved. Everything is dropped on a game load, and a node's
    /// history is dropped as soon as the node or a road it refers to is gone: a copy holding dead
    /// edge entities would bring back lines that can never resolve.
    ///
    /// Called from the tool system and from panel triggers, all on the main thread.
    /// </summary>
    public static class MarkingHistory
    {
        public const int kMaxStepsPerNode = 50;
        // Nodes with a history. Past this the dead ones go first, then the least recently used.
        private const int kMaxNodes = 64;
        // Repeated changes of one numeric field closer together than this are one step.
        private const double kMergeWindowSeconds = 1.0;

        private sealed class Snapshot
        {
            public MarkingLine[] lines;
            public MarkingSegment[] segments;
            public MarkingArea[] areas;
            public MarkingAreaVertex[] areaVertices;
            public MarkingAreaPiece[] pieces;
            public MarkingAreaPieceVertex[] pieceVertices;
            public bool hasOverride;
            public MarkingOverride overrideValue;
            public bool hasAuto;
            public AutoMarking auto;
            public AutoMarkingLine[] autoLines;
            public AutoMarkingCut[] autoCuts;
            public AutoMarkingArea[] autoAreas;
        }

        private sealed class NodeHistory
        {
            public readonly List<Snapshot> undo = new List<Snapshot>();
            public readonly List<Snapshot> redo = new List<Snapshot>();
            // Road edges named by any copy in this history that were alive when it was taken.
            public readonly HashSet<Entity> edges = new HashSet<Entity>();
            // The edit that made the newest undo step, for merging. Cleared by undo and redo.
            public bool canMerge;
            public MarkingEditKind lastKind;
            public int lastKey;
            public long lastTicks;
        }

        private static readonly Dictionary<Entity, NodeHistory> s_Nodes = new Dictionary<Entity, NodeHistory>();

        // The copy taken by the last Record, not yet a step. It becomes one in Settle, and only
        // if the action really changed something, so commands that end up ignoring their input
        // (stale index, same value again) leave no empty step behind.
        private static Snapshot s_Pending;
        private static Entity s_PendingNode;
        private static MarkingEditKind s_PendingKind;
        private static int s_PendingKey;
        private static long s_PendingTicks;

        /// <summary>Call at the start of a user action, before it writes anything.
        /// <paramref name="itemKey"/> names the edited line or area. Repeated edits of the same
        /// numeric field within <see cref="kMergeWindowSeconds"/> join the previous step.</summary>
        public static void Record(EntityManager em, Entity node, MarkingEditKind kind, int itemKey = -1)
        {
            Settle(em);
            if (node == Entity.Null || !em.Exists(node)) return;

            long now = Stopwatch.GetTimestamp();
            if (IsNumericStep(kind)
                && s_Nodes.TryGetValue(node, out var history)
                && history.canMerge && history.lastKind == kind && history.lastKey == itemKey
                && (now - history.lastTicks) / (double)Stopwatch.Frequency < kMergeWindowSeconds)
            {
                // Same stepper pressed again: the step already holds the value from before the
                // first press, which is what undo should return to.
                history.lastTicks = now;
                return;
            }

            s_Pending = Capture(em, node);
            s_PendingNode = node;
            s_PendingKind = kind;
            s_PendingKey = itemKey;
            s_PendingTicks = now;
        }

        public static bool CanUndo(EntityManager em, Entity node)
        {
            Settle(em);
            return TryGetUsable(em, node, out var history) && history.undo.Count > 0;
        }

        public static bool CanRedo(EntityManager em, Entity node)
        {
            Settle(em);
            return TryGetUsable(em, node, out var history) && history.redo.Count > 0;
        }

        /// <summary>Puts the node back to how it was before its last recorded action. Returns
        /// false when there is nothing to undo.</summary>
        public static bool Undo(EntityManager em, Entity node)
        {
            Settle(em);
            if (!TryGetUsable(em, node, out var history) || history.undo.Count == 0) return false;
            Step(em, node, history, history.undo, history.redo);
            return true;
        }

        /// <summary>Reapplies the action taken back by the last <see cref="Undo"/>.</summary>
        public static bool Redo(EntityManager em, Entity node)
        {
            Settle(em);
            if (!TryGetUsable(em, node, out var history) || history.redo.Count == 0) return false;
            Step(em, node, history, history.redo, history.undo);
            return true;
        }

        /// <summary>Forgets everything. Called on game load: entity indices are reused between
        /// saves, so an old history could attach itself to an unrelated node.</summary>
        public static void Clear()
        {
            s_Nodes.Clear();
            s_Pending = null;
            s_PendingNode = Entity.Null;
        }

        /// <summary>Swaps the node's current state with the newest copy on <paramref name="from"/>;
        /// the current state goes onto <paramref name="to"/> so the move can be reversed.</summary>
        private static void Step(EntityManager em, Entity node, NodeHistory history, List<Snapshot> from, List<Snapshot> to)
        {
            var current = Capture(em, node);
            var target = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            Push(to, current);
            WatchEdges(em, history, current);
            Apply(em, node, target);
            // A stepper press after this starts a new step instead of joining an older one.
            history.canMerge = false;
        }

        /// <summary>Turns the pending copy into an undo step if the node now differs from it.</summary>
        private static void Settle(EntityManager em)
        {
            if (s_Pending == null) return;
            var before = s_Pending;
            Entity node = s_PendingNode;
            s_Pending = null;
            s_PendingNode = Entity.Null;

            if (!em.Exists(node))
            {
                s_Nodes.Remove(node);
                return;
            }
            Snapshot now = Capture(em, node);
            if (SameUserData(before, now))
            {
                // Same style picked again and the like: the marking was not changed by hand.
                if (now.hasAuto && now.auto.edited && !before.auto.edited)
                {
                    now.auto.edited = false;
                    em.SetComponentData(node, now.auto);
                }
                return;
            }

            if (!s_Nodes.TryGetValue(node, out var history))
            {
                MakeRoom(em);
                history = new NodeHistory();
                s_Nodes.Add(node, history);
            }
            Push(history.undo, before);
            WatchEdges(em, history, before);
            history.redo.Clear();
            history.canMerge = true;
            history.lastKind = s_PendingKind;
            history.lastKey = s_PendingKey;
            history.lastTicks = s_PendingTicks;
        }

        /// <summary>The node's history, unless it has none or it is no longer safe to use, in
        /// which case it is dropped.</summary>
        private static bool TryGetUsable(EntityManager em, Entity node, out NodeHistory history)
        {
            history = null;
            if (node == Entity.Null || !s_Nodes.TryGetValue(node, out history)) return false;
            bool usable = IsAlive(em, node);
            if (usable)
            {
                foreach (Entity edge in history.edges)
                {
                    if (IsAlive(em, edge)) continue;
                    usable = false;
                    break;
                }
            }
            if (usable) return true;

            Mod.log.Debug($"history: node #{node.Index} or one of its roads is gone, dropping {history.undo.Count} undo / {history.redo.Count} redo step(s)");
            s_Nodes.Remove(node);
            history = null;
            return false;
        }

        private static bool IsAlive(EntityManager em, Entity entity)
            => em.Exists(entity) && !em.HasComponent<Deleted>(entity);

        private static void MakeRoom(EntityManager em)
        {
            if (s_Nodes.Count < kMaxNodes) return;
            var dead = new List<Entity>();
            Entity oldest = Entity.Null;
            long oldestTicks = long.MaxValue;
            foreach (var pair in s_Nodes)
            {
                if (!IsAlive(em, pair.Key)) dead.Add(pair.Key);
                else if (pair.Value.lastTicks < oldestTicks)
                {
                    oldestTicks = pair.Value.lastTicks;
                    oldest = pair.Key;
                }
            }
            for (int i = 0; i < dead.Count; i++) s_Nodes.Remove(dead[i]);
            if (s_Nodes.Count >= kMaxNodes) s_Nodes.Remove(oldest);
        }

        private static void Push(List<Snapshot> stack, Snapshot snapshot)
        {
            stack.Add(snapshot);
            if (stack.Count > kMaxStepsPerNode) stack.RemoveAt(0);
        }

        /// <summary>Only the stepper-driven commands merge. Toggles and style picks are discrete
        /// choices, and each should be undone on its own.</summary>
        private static bool IsNumericStep(MarkingEditKind kind)
            => kind == MarkingEditKind.SetLineCurvature
               || kind == MarkingEditKind.SetAreaThickness
               || kind == MarkingEditKind.SetAreaSpacing
               || kind == MarkingEditKind.SetAreaAngle
               || kind == MarkingEditKind.SetAreaOpacity
               || kind == MarkingEditKind.SetAreaRotation;

        private static Snapshot Capture(EntityManager em, Entity node)
        {
            var snapshot = new Snapshot
            {
                lines = Copy<MarkingLine>(em, node),
                segments = Copy<MarkingSegment>(em, node),
                areas = Copy<MarkingArea>(em, node),
                areaVertices = Copy<MarkingAreaVertex>(em, node),
                pieces = Copy<MarkingAreaPiece>(em, node),
                pieceVertices = Copy<MarkingAreaPieceVertex>(em, node),
                hasOverride = em.HasComponent<MarkingOverride>(node),
                hasAuto = em.HasComponent<AutoMarking>(node),
                autoLines = Copy<AutoMarkingLine>(em, node),
                autoCuts = Copy<AutoMarkingCut>(em, node),
                autoAreas = Copy<AutoMarkingArea>(em, node),
            };
            if (snapshot.hasAuto) snapshot.auto = em.GetComponentData<AutoMarking>(node);
            if (snapshot.hasOverride) snapshot.overrideValue = em.GetComponentData<MarkingOverride>(node);
            return snapshot;
        }

        private static T[] Copy<T>(EntityManager em, Entity node) where T : unmanaged, IBufferElementData
        {
            if (!em.HasBuffer<T>(node)) return Array.Empty<T>();
            var buffer = em.GetBuffer<T>(node, isReadOnly: true);
            if (buffer.Length == 0) return Array.Empty<T>();
            var items = new T[buffer.Length];
            for (int i = 0; i < items.Length; i++) items[i] = buffer[i];
            return items;
        }

        /// <summary>Writes a copy back and makes the systems redraw the node the way a panel
        /// edit does: both topology hashes are reset and the node is tagged Updated. The line
        /// rebuild then re-splits the restored lines and takes visibility and style from the
        /// restored segments, which cover the same ranges; the area rebuild does the same for
        /// piece visibility and respawns the fills.</summary>
        private static void Apply(EntityManager em, Entity node, Snapshot snapshot)
        {
            // Each call fetches its buffer after any AddBuffer of the calls before it; a
            // structural change invalidates buffer handles taken earlier.
            Write(em, node, snapshot.lines);
            Write(em, node, snapshot.segments);
            Write(em, node, snapshot.areas);
            Write(em, node, snapshot.areaVertices);
            Write(em, node, snapshot.pieces);
            Write(em, node, snapshot.pieceVertices);
            Write(em, node, snapshot.autoLines);
            Write(em, node, snapshot.autoCuts);
            Write(em, node, snapshot.autoAreas);
            if (!snapshot.hasAuto) AutoMarker.Forget(em, node);
            else if (em.HasComponent<AutoMarking>(node)) em.SetComponentData(node, snapshot.auto);
            else em.AddComponentData(node, snapshot.auto);

            bool hasOverride = em.HasComponent<MarkingOverride>(node);
            if (snapshot.hasOverride)
            {
                if (hasOverride) em.SetComponentData(node, snapshot.overrideValue);
                else em.AddComponentData(node, snapshot.overrideValue);
            }
            else if (hasOverride)
            {
                em.RemoveComponent<MarkingOverride>(node);
            }

            if (em.HasComponent<MarkingTopologyState>(node))
                em.SetComponentData(node, new MarkingTopologyState { linesHash = 0 });
            if (em.HasComponent<MarkingAreaTopologyState>(node))
                em.SetComponentData(node, new MarkingAreaTopologyState { combinedHash = 0 });
            em.MarkUpdated(node);
        }

        /// <summary>A buffer the copy has no entries for is emptied rather than removed, like a
        /// node reset does: the systems then see an empty set and despawn what they drew.</summary>
        private static void Write<T>(EntityManager em, Entity node, T[] items) where T : unmanaged, IBufferElementData
        {
            DynamicBuffer<T> buffer;
            if (em.HasBuffer<T>(node)) buffer = em.GetBuffer<T>(node);
            else if (items.Length == 0) return;
            else buffer = em.AddBuffer<T>(node);

            buffer.Clear();
            for (int i = 0; i < items.Length; i++) buffer.Add(items[i]);
        }

        private static void WatchEdges(EntityManager em, NodeHistory history, Snapshot snapshot)
        {
            for (int i = 0; i < snapshot.lines.Length; i++)
            {
                Watch(em, history, snapshot.lines[i].sourceEdge);
                Watch(em, history, snapshot.lines[i].targetEdge);
            }
            for (int i = 0; i < snapshot.areaVertices.Length; i++)
            {
                Watch(em, history, snapshot.areaVertices[i].refEdgeA);
                Watch(em, history, snapshot.areaVertices[i].refEdgeB);
            }
        }

        /// <summary>An edge that is already gone when the copy is taken is not watched: the node
        /// then already has a line that cannot resolve, and that must not block undo for good.</summary>
        private static void Watch(EntityManager em, NodeHistory history, Entity edge)
        {
            if (edge != Entity.Null && IsAlive(em, edge)) history.edges.Add(edge);
        }

        /// <summary>True when an action left the node as it was. Whole elements are compared, so
        /// a field added to one of these components later is covered without a change here.
        /// Pieces are left out: no action changes them without changing an area, and a rebuild
        /// finishing between the two copies must not count as a user change.</summary>
        private static bool SameUserData(Snapshot a, Snapshot b)
        {
            if (a.hasOverride != b.hasOverride) return false;
            if (a.hasOverride && a.overrideValue.hide != b.overrideValue.hide) return false;
            if (a.hasAuto != b.hasAuto) return false;
            if (a.hasAuto && (a.auto.level != b.auto.level || a.auto.look != b.auto.look || a.auto.keepUpdated != b.auto.keepUpdated)) return false;
            if (!SameItems(a.lines, b.lines) || !SameItems(a.segments, b.segments) || !SameItems(a.areas, b.areas)) return false;

            if (a.areaVertices.Length != b.areaVertices.Length) return false;
            for (int i = 0; i < a.areaVertices.Length; i++)
            {
                // Only what the user drew. The edge and position identity can be filled in later
                // by the area rebuild (it upgrades vertices from old saves).
                var x = a.areaVertices[i];
                var y = b.areaVertices[i];
                if (x.kind != y.kind || x.refIndex != y.refIndex || x.edgeToNext != y.edgeToNext) return false;
            }
            return true;
        }

        private static bool SameItems<T>(T[] a, T[] b) where T : struct
        {
            if (a.Length != b.Length) return false;
            var comparer = EqualityComparer<T>.Default;
            for (int i = 0; i < a.Length; i++)
                if (!comparer.Equals(a[i], b[i])) return false;
            return true;
        }
    }
}
