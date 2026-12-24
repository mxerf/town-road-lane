using System;
using System.Collections.Generic;
using System.Diagnostics;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Tool;
using TownRoadLane.Systems.Topology;

namespace TownRoadLane.Systems.Auto
{
    /// <summary>
    /// Redraws the automatic marking of a node after its lanes have changed: a road was rebuilt,
    /// or lane connections or priorities were edited in the Traffic mod. That mod needs no
    /// special case, since it has the game rebuild the node's lanes as well.
    ///
    /// Lanes are rebuilt late in the frame, and what the marking writes has to go through the
    /// systems of Modification1. So <see cref="AutoMarkingWatchSystem"/> notes the updated nodes
    /// at the end of a frame and this system looks at them at the start of the next. The redraw
    /// tags the node Updated again; its lanes come out the same then and it ends there.
    /// </summary>
    [UpdateBefore(typeof(MarkingTopologySystem))]
    public partial class AutoMarkingSyncSystem : GameSystemBase
    {
        private EntityQuery _markedNodes;
        private bool _wasOn = true;
        // Redrawing a large junction takes tens of milliseconds, so a street of them is spread
        // over several frames.
        private const double kMaxMsPerFrame = 8;
        private readonly Stopwatch _stopwatch = new Stopwatch();
        private readonly List<Entity> _batch = new List<Entity>();
        private MarkingNodeToolSystem _tool;
        private readonly HashSet<Entity> _updated = new HashSet<Entity>();
        // Nodes with roads that are not ready yet, and for how many frames.
        private readonly Dictionary<Entity, int> _waiting = new Dictionary<Entity, int>();
        // Some custom roads never become ready.
        private const int kMaxWaitFrames = 600;

        public void Add(Entity node) => _updated.Add(node);

        protected override void OnCreate()
        {
            base.OnCreate();
            _tool = World.GetOrCreateSystemManaged<MarkingNodeToolSystem>();
            _markedNodes = GetEntityQuery(
                ComponentType.ReadOnly<AutoMarking>(),
                ComponentType.ReadOnly<Node>(),
                ComponentType.Exclude<Temp>(),
                ComponentType.Exclude<Deleted>());
        }

        protected override void OnUpdate()
        {
            bool isOn = Mod.Settings == null || Mod.Settings.AutoMarkingSync;
            if (isOn && !_wasOn)
            {
                // Catch up with what changed while it was off.
                using var nodes = _markedNodes.ToEntityArray(Allocator.Temp);
                foreach (Entity node in nodes) _updated.Add(node);
            }
            _wasOn = isOn;
            if (!isOn)
            {
                _updated.Clear();
                _waiting.Clear();
            }
            foreach (Entity node in _waiting.Keys) _updated.Add(node);
            if (_updated.Count == 0) return;

            _batch.Clear();
            _batch.AddRange(_updated);
            _stopwatch.Restart();
            foreach (Entity node in _batch)
            {
                if (_stopwatch.Elapsed.TotalMilliseconds > kMaxMsPerFrame) break;
                // Taken off first: a node that throws must not come back every frame.
                _updated.Remove(node);
                _waiting.TryGetValue(node, out int waited);
                _waiting.Remove(node);
                if (!EntityManager.Exists(node) || EntityManager.HasComponent<Deleted>(node) || EntityManager.HasComponent<Temp>(node)
                    || !EntityManager.HasComponent<AutoMarking>(node)) continue;
                if (!HasReadyRoads(node))
                {
                    if (waited < kMaxWaitFrames) _waiting[node] = waited + 1;
                    else Mod.log.Warn($"auto: node #{node.Index} has a road without a shape, its marking is not redrawn");
                    continue;
                }
                try
                {
                    if (AutoMarker.Redraw(EntityManager, node) && node == _tool.SelectedNode) _tool.OnLinesReplaced();
                }
                catch (Exception e)
                {
                    Mod.log.Error(e, $"auto: redrawing node #{node.Index} failed");
                }
            }
        }

        // Right after a load the shape of the roads is not there yet; the marking would be drawn
        // for a node with some of its roads missing.
        private bool HasReadyRoads(Entity node)
        {
            if (!EntityManager.HasBuffer<ConnectedEdge>(node)) return true;
            var edges = EntityManager.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
                if (MarkingEndpointExtractor.IsEdgeAliveButUnready(EntityManager, edges[i].m_Edge)) return false;
            return true;
        }
    }

    /// <summary>Tells <see cref="AutoMarkingSyncSystem"/> which nodes were updated this frame.
    /// Runs in ModificationEnd: the tag is set all through the modification phases and removed at
    /// the end of the frame.</summary>
    public partial class AutoMarkingWatchSystem : GameSystemBase
    {
        private AutoMarkingSyncSystem _sync;
        private EntityQuery _updatedNodes;

        protected override void OnCreate()
        {
            base.OnCreate();
            _sync = World.GetOrCreateSystemManaged<AutoMarkingSyncSystem>();
            _updatedNodes = GetEntityQuery(
                ComponentType.ReadOnly<AutoMarking>(),
                ComponentType.ReadOnly<Node>(),
                ComponentType.ReadOnly<Updated>(),
                ComponentType.Exclude<Temp>(),
                ComponentType.Exclude<Deleted>());
            RequireForUpdate(_updatedNodes);
        }

        protected override void OnUpdate()
        {
            using var nodes = _updatedNodes.ToEntityArray(Allocator.Temp);
            foreach (Entity node in nodes) _sync.Add(node);
        }
    }
}
