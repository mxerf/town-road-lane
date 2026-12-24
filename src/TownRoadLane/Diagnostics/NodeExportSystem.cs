using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Auto;
using TownRoadLane.Utilities;

namespace TownRoadLane.Diagnostics
{
    /// <summary>
    /// Saves the junctions of a loaded city for tools/marking-bench, one file per kind of
    /// junction. Runs once after each load, a few milliseconds per frame. Only in builds made
    /// with -p:ExportNodes=true.
    /// </summary>
    public partial class NodeExportSystem : GameSystemBase
    {
        private const double kMaxMsPerFrame = 5;
        // Junctions that differ less than this count as one kind.
        private const float kAngleStepDeg = 15f;

        private EntityQuery _nodes;
        private readonly List<Entity> _left = new List<Entity>();
        private readonly HashSet<string> _saved = new HashSet<string>();
        private string _folder;

        protected override void OnCreate()
        {
            base.OnCreate();
            _folder = Path.Combine(UnityEngine.Application.persistentDataPath, "ModsData", nameof(TownRoadLane), "nodes");
            _nodes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Game.Net.SubLane>(), ComponentType.ReadOnly<ConnectedEdge>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
            });
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            _left.Clear();
            _saved.Clear();
            if (mode != GameMode.Game) return;
            using var nodes = _nodes.ToEntityArray(Allocator.Temp);
            _left.AddRange(nodes.ToArray());
        }

        protected override void OnUpdate()
        {
            if (_left.Count == 0) return;
            var watch = Stopwatch.StartNew();
            while (_left.Count > 0 && watch.Elapsed.TotalMilliseconds < kMaxMsPerFrame)
            {
                Entity node = _left[_left.Count - 1];
                _left.RemoveAt(_left.Count - 1);
                try
                {
                    if (EntityManager.Exists(node)) Save(node);
                }
                catch (Exception e)
                {
                    Mod.log.Warn(e, $"node export: #{node.Index} failed, stopping");
                    _left.Clear();
                    return;
                }
            }
            if (_left.Count == 0) Mod.log.Info($"node export: {_saved.Count} kinds of junctions in {_folder}");
        }

        private void Save(Entity node)
        {
            if (!AutoMarker.Supports(EntityManager, node)) return;
            List<MarkingEndpoint> dots = MarkingEndpointExtractor.Extract(EntityManager, node, log: false);
            List<AutoMarkingRules.GameLane> lanes = AutoMarker.ReadGameLanes(EntityManager, node);
            AutoMarkingRules.Junction junction = AutoMarkingRules.Read(dots, lanes);
            if (junction.lanes.Count == 0) return;
            string kind = Describe(junction);
            if (!_saved.Add(kind)) return;
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, kind + ".json"), ToJson(EntityManager.GetComponentData<Node>(node).m_Position, dots, lanes));
        }

        /// <summary>Name of the kind, like "2+2 1+1 2+2 a1b2c3d4": lanes towards and away from the
        /// node on each road, and a fingerprint of the angles and connections.</summary>
        private static string Describe(AutoMarkingRules.Junction junction)
        {
            var roads = new List<Entity>();
            var tangents = new List<float2>();
            foreach (MarkingEndpoint dot in junction.dots)
            {
                if (roads.Contains(dot.edge)) continue;
                roads.Add(dot.edge);
                tangents.Add(dot.tangent);
            }
            var name = new StringBuilder();
            var h = Fnv1a.Create();
            for (int i = 0; i < roads.Count; i++)
            {
                var towards = new HashSet<int>();
                var away = new HashSet<int>();
                foreach (AutoMarkingRules.AutoLane lane in junction.lanes)
                {
                    if (lane.fromLeft.edge == roads[i]) towards.Add(lane.fromLeft.gapIndex);
                    if (lane.toLeft.edge == roads[i]) away.Add(lane.toLeft.gapIndex);
                }
                name.Append(towards.Count).Append('+').Append(away.Count).Append(' ');
                float angle = math.degrees(math.atan2(tangents[i].y, tangents[i].x) - math.atan2(tangents[0].y, tangents[0].x));
                h.Add((int)math.round((angle + 360f) % 360f / kAngleStepDeg));
            }
            // The order of the lanes does not matter.
            ulong connections = 0;
            foreach (AutoMarkingRules.AutoLane lane in junction.lanes)
            {
                var one = Fnv1a.Create();
                one.Add(roads.IndexOf(lane.fromLeft.edge));
                one.Add(lane.fromLeft.gapIndex);
                one.Add(roads.IndexOf(lane.toLeft.edge));
                one.Add(lane.toLeft.gapIndex);
                one.Add(lane.priority);
                one.Add(lane.isMerging);
                connections += one.Value;
            }
            h.Add((int)(connections ^ (connections >> 32)));
            return name.Append(h.Value32.ToString("x8")).ToString();
        }

        private static string ToJson(float3 centre, List<MarkingEndpoint> dots, List<AutoMarkingRules.GameLane> lanes)
        {
            var json = new StringBuilder();
            json.Append("{\"centre\":");
            AppendNumbers(json, centre.x, centre.y, centre.z);
            json.Append(",\n\"dots\":[");
            var roads = new List<Entity>();
            for (int i = 0; i < dots.Count; i++)
            {
                MarkingEndpoint dot = dots[i];
                if (!roads.Contains(dot.edge)) roads.Add(dot.edge);
                json.Append(i > 0 ? ",\n" : "\n").Append($"{{\"road\":{roads.IndexOf(dot.edge) + 1},\"gap\":{dot.gapIndex},\"at\":");
                AppendNumbers(json, dot.position.x, dot.position.y, dot.position.z, dot.tangent.x, dot.tangent.y);
                json.Append('}');
            }
            json.Append("],\n\"lanes\":[");
            for (int i = 0; i < lanes.Count; i++)
            {
                var c = lanes[i].curve;
                json.Append(i > 0 ? ",\n" : "\n").Append($"{{\"flags\":{(uint)lanes[i].flags},\"curve\":");
                AppendNumbers(json, c.a.x, c.a.y, c.a.z, c.b.x, c.b.y, c.b.z, c.c.x, c.c.y, c.c.z, c.d.x, c.d.y, c.d.z);
                json.Append('}');
            }
            return json.Append("]}\n").ToString();
        }

        private static void AppendNumbers(StringBuilder json, params float[] values)
        {
            json.Append('[');
            for (int i = 0; i < values.Length; i++) json.Append(i > 0 ? "," : "").Append(values[i].ToString("0.####", CultureInfo.InvariantCulture));
            json.Append(']');
        }
    }
}
