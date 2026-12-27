using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Net;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.UI;
using static TownRoadLane.Systems.Tool.OverlayPalette;
using MathUtils = Colossal.Mathematics.MathUtils;

namespace TownRoadLane.Systems.Tool
{
    /// <summary>
    /// Overlay of the marking tool: node rings, endpoint and corner dots, crossing markers,
    /// hover and hidden-segment traces, the drag preview, and the area-mode contour. Idle unless
    /// <see cref="MarkingNodeToolSystem"/> is the active tool. Everything is drawn through the
    /// vanilla <see cref="OverlayRenderSystem"/>; colours and sizes live in
    /// <see cref="OverlayPalette"/>.
    ///
    /// Overlay design: the user is here to judge the painted markings, so anything drawn on top
    /// competes with them. Visible committed lines get no overlay curve; hidden segments get a
    /// thin red ghost (otherwise there is no way to see them); hover gets a thin cyan trace.
    /// </summary>
    public partial class MarkingOverlaySystem : GameSystemBase
    {
        // Height above the terrain from which a marker counts as being on an elevated deck.
        private const float kElevatedMinHeight = 0.75f;
        // Minimum squared distance for a preview line to the cursor to be worth drawing.
        private const float kMinPreviewLengthSq = 0.01f;

        private ToolSystem _toolSystem;
        private MarkingNodeToolSystem _tool;
        private OverlayRenderSystem _overlayRenderSystem;
        private TownRoadLaneUISystem _uiSystem;
        private TerrainSystem _terrainSystem;
        private EntityQuery _nodesWithPairsQuery;
        // Refreshed every update; DotStyle uses it to choose projected or absolute drawing.
        private TerrainHeightData _heightData;

        // Per-frame scratch buffers, reused to avoid allocations.
        private readonly List<float3> _areaContourScratch = new List<float3>();
        // (edge, gapIndex) of every dot that anchors a MarkingLine on the selected node.
        private readonly HashSet<(Entity, int)> _connectedScratch = new HashSet<(Entity, int)>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            _tool = World.GetOrCreateSystemManaged<MarkingNodeToolSystem>();
            _overlayRenderSystem = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            _uiSystem = World.GetOrCreateSystemManaged<TownRoadLaneUISystem>();
            _terrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            // Nodes with a MarkingLine buffer, for the "has custom markings" ring. Few nodes
            // carry the buffer, so the query stays cheap.
            _nodesWithPairsQuery = GetEntityQuery(
                ComponentType.ReadOnly<Node>(),
                ComponentType.ReadOnly<MarkingLine>());
        }

        protected override void OnUpdate()
        {
            if (_toolSystem.activeTool != _tool) return;

            _heightData = _terrainSystem.GetHeightData();
            var buf = _overlayRenderSystem.GetBuffer(out JobHandle deps);
            // Drawing happens on the main thread, so jobs still writing to the buffer finish first.
            deps.Complete();
            Draw(buf);
            _overlayRenderSystem.AddBufferWriter(Dependency);
        }

        /// <summary>Style for a dot or ring at the given position. At ground level it is
        /// <see cref="OverlayRenderSystem.StyleFlags.Projected"/>, so the marker follows terrain on
        /// slopes. On elevated decks (bridges, ramps) projection would drop the marker to the
        /// ground below, so those draw at the true 3D position.</summary>
        private OverlayRenderSystem.StyleFlags DotStyle(float3 pos)
        {
            float ground = TerrainUtils.SampleHeight(ref _heightData, pos);
            return pos.y - ground > kElevatedMinHeight
                ? (OverlayRenderSystem.StyleFlags)0
                : OverlayRenderSystem.StyleFlags.Projected;
        }

        private void Draw(OverlayRenderSystem.Buffer buf)
        {
            DrawHasPairsRings(buf, _tool.SelectedNode);

            // Only before a node is selected; after that the dots show where the user is.
            if (_tool.ToolState == MarkingToolState.Default && _tool.HoveredNode != Entity.Null)
            {
                DrawNodeRing(buf, _tool.HoveredNode, kColNodeHoverRing, kNodeHoverDiameter, kNodeHoverOutlineWidth);
            }

            // Drawn first, so the dots and lines stay on top of the bands.
            if (_tool.LaneViewer && _tool.SelectedNode != Entity.Null)
                DrawLaneViewer(buf, _tool.SelectedNode);

            // Area mode replaces the line overlay. Checked before the early return on empty
            // endpoints so an area built only from corner anchors still draws.
            if (_tool.ToolState == MarkingToolState.AreaSelecting)
            {
                DrawAreaModeOverlay(buf);
                return;
            }

            var endpoints = _tool.Endpoints;
            if (endpoints == null || endpoints.Count == 0)
                return;

            var node = _tool.SelectedNode;

            // Hovered area: UI hover wins over the cursor inside an area, as for lines.
            int hoveredArea = _uiSystem.UIHoveredAreaIndex;
            if (hoveredArea < 0) hoveredArea = _tool.HoveredAreaInGame;
            if (hoveredArea >= 0 && node != Entity.Null)
                DrawHoveredAreaOutline(buf, node, hoveredArea);

            DrawCommittedLines(buf, node, endpoints);
            DrawDragPreview(buf, endpoints);
            DrawEndpointDots(buf, node, endpoints);

            // Corner anchors. Not clickable in line mode (only area mode uses them), so they are
            // drawn smaller and with less contrast than lane endpoints.
            var corners = _tool.CornerAnchors;
            if (corners != null)
            {
                for (int i = 0; i < corners.Count; i++)
                    DrawDot(buf, corners[i].position, kCornerDotDiameter, kColCornerFill, kColCornerOutline, kCornerDotOutlineWidth);
            }
        }

        /// <summary>
        /// Committed lines and crossing markers (bottom layer). Per segment:
        ///   visible, not hovered: nothing (the road paint shows it)
        ///   visible, hovered:     thin cyan trace
        ///   hidden, not hovered:  thin red ghost
        ///   hidden, hovered:      brighter red ghost
        /// Crossing markers are drawn at inner segment boundaries regardless of hover.
        ///
        /// Hover sources: a segment hovered in the UI popover lights only that segment; a line
        /// hovered in the UI panel (or, failing that, under the cursor in the world) lights all of
        /// its segments.
        /// </summary>
        // Lane viewer. Faint enough to read the road through it.
        private const float kLaneViewerAlpha = 0.1f;
        // Monochrome mode: where the lanes run, without telling them apart.
        private static readonly Color kColLaneViewerMono = new Color(0.92f, 0.94f, 0.97f, kLaneViewerAlpha);
        // A band covers this share of its lane, centred. The strips left clear between
        // neighbouring bands are where lane lines run, so markings are never covered.
        private const float kLaneViewerWidthShare = 0.8f;
        // How far the bands run back along each road: to the setback row of kerb anchors
        // (kSetbackDistanceM in MarkingEndpointExtractor).
        private const float kLaneViewerTailM = 8f;
        // On a roundabout a ring lane is cut into pieces between the roads. A piece follows the
        // ring when its distance from the centre stays within this (the same test as
        // RingGeometry), and pieces at the same distance are one ring lane.
        private const float kLaneViewerRingToleranceM = 0.75f;
        private const float kLaneViewerRingToleranceFraction = 0.04f;
        private const float kLaneViewerSameRingLaneM = 1f;
        // The bands are worked out once and redrawn from this list; it is rebuilt when another
        // junction is selected and a couple of times a second, to follow lane changes.
        private const int kLaneViewerRefreshFrames = 30;

        private struct LaneViewerBand
        {
            public Bezier4x3 curve;
            public float width;
            public int color;
        }

        private struct LaneViewerLane
        {
            public Bezier4x3 curve;
            public float width;
            public Game.Pathfind.PathNode start, end;
            public int group;
            public bool ringPiece;
            public float ringRadius;
        }

        private readonly List<LaneViewerBand> _laneViewerBands = new List<LaneViewerBand>();
        private readonly List<LaneViewerLane> _laneViewerLanes = new List<LaneViewerLane>();
        private readonly List<Game.Pathfind.PathNode> _laneViewerStarts = new List<Game.Pathfind.PathNode>();
        private readonly List<int> _laneViewerParent = new List<int>();
        private readonly List<int> _laneViewerColor = new List<int>();
        private readonly List<bool> _laneViewerEntryDrawn = new List<bool>();
        private Entity _laneViewerNode;
        private int _laneViewerAge;

        /// <summary>The game's own driving lanes through the node (its sub-lanes, never the
        /// mod's lines), each as a band. All lanes that begin at the same incoming lane share one
        /// colour, so a lane's straight path and its turns match. Each band also runs back along
        /// its road to the setback row, where the kerb anchors start.</summary>
        private void DrawLaneViewer(OverlayRenderSystem.Buffer buf, Entity node)
        {
            if (node != _laneViewerNode || --_laneViewerAge <= 0)
            {
                _laneViewerNode = node;
                _laneViewerAge = kLaneViewerRefreshFrames;
                BuildLaneViewerBands(node);
            }
            for (int i = 0; i < _laneViewerBands.Count; i++)
            {
                var band = _laneViewerBands[i];
                Color color = _tool.LaneViewerMono ? kColLaneViewerMono : LaneViewerPalette.Get(band.color, kLaneViewerAlpha);
                buf.DrawCurve(color, band.curve, band.width);
            }
        }

        private void BuildLaneViewerBands(Entity node)
        {
            _laneViewerBands.Clear();
            _laneViewerLanes.Clear();
            _laneViewerStarts.Clear();
            _laneViewerParent.Clear();
            if (!EntityManager.HasBuffer<SubLane>(node)) return;
            float2 centre = EntityManager.HasComponent<Node>(node) ? EntityManager.GetComponentData<Node>(node).m_Position.xz : default;

            // 1. The lanes, grouped by the point they start at.
            var subLanes = EntityManager.GetBuffer<SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!IsDrivingLane(lane)) continue;
                float width = LaneWidth(lane) * kLaneViewerWidthShare;
                if (width <= 0f) continue;

                var ends = EntityManager.GetComponentData<Game.Net.Lane>(lane);
                var curve = EntityManager.GetComponentData<Curve>(lane).m_Bezier;
                int group = _laneViewerStarts.IndexOf(ends.m_StartNode);
                if (group < 0)
                {
                    group = _laneViewerStarts.Count;
                    _laneViewerStarts.Add(ends.m_StartNode);
                    _laneViewerParent.Add(group);
                }
                // A piece of a roundabout's ring: it keeps its distance from the centre. Entries,
                // exits and moves between ring lanes carry the same flag but do not.
                bool ringPiece = false;
                float ringRadius = 0f;
                if (EntityManager.HasComponent<CarLane>(lane)
                    && (EntityManager.GetComponentData<CarLane>(lane).m_Flags & CarLaneFlags.Roundabout) != 0)
                {
                    float r0 = math.distance(curve.a.xz, centre);
                    float r1 = math.distance(MathUtils.Position(curve, 0.5f).xz, centre);
                    float r2 = math.distance(curve.d.xz, centre);
                    ringRadius = (r0 + r1 + r2) / 3f;
                    float spread = math.max(r0, math.max(r1, r2)) - math.min(r0, math.min(r1, r2));
                    ringPiece = spread <= math.max(kLaneViewerRingToleranceM, ringRadius * kLaneViewerRingToleranceFraction);
                }
                _laneViewerLanes.Add(new LaneViewerLane { curve = curve, width = width, start = ends.m_StartNode, end = ends.m_EndNode, group = group, ringPiece = ringPiece, ringRadius = ringRadius });
            }

            // 2. All pieces of one ring lane share a colour, so the lane has one colour all the
            // way round. What leaves the ring from the start of a piece shares it too, like a
            // turn shares its incoming lane's colour.
            for (int i = 0; i < _laneViewerLanes.Count; i++)
            {
                if (!_laneViewerLanes[i].ringPiece) continue;
                for (int j = i + 1; j < _laneViewerLanes.Count; j++)
                {
                    if (!_laneViewerLanes[j].ringPiece) continue;
                    if (math.abs(_laneViewerLanes[i].ringRadius - _laneViewerLanes[j].ringRadius) >= kLaneViewerSameRingLaneM) continue;
                    int a = LaneViewerRoot(_laneViewerLanes[i].group), b = LaneViewerRoot(_laneViewerLanes[j].group);
                    if (a != b) _laneViewerParent[math.max(a, b)] = math.min(a, b);
                }
            }

            // 3. Colours in order of first use, so the most distinct ones are used first.
            _laneViewerColor.Clear();
            _laneViewerEntryDrawn.Clear();
            for (int g = 0; g < _laneViewerStarts.Count; g++)
            {
                _laneViewerColor.Add(-1);
                _laneViewerEntryDrawn.Add(false);
            }
            int used = 0;
            for (int i = 0; i < _laneViewerLanes.Count; i++)
            {
                var lane = _laneViewerLanes[i];
                int root = LaneViewerRoot(lane.group);
                if (_laneViewerColor[root] < 0) _laneViewerColor[root] = used++;
                int color = _laneViewerColor[root];

                _laneViewerBands.Add(new LaneViewerBand { curve = lane.curve, width = lane.width, color = color });
                // The road lane it comes from, once per incoming lane, and the one it leaves by.
                if (!_laneViewerEntryDrawn[lane.group])
                {
                    _laneViewerEntryDrawn[lane.group] = true;
                    if (TryFindRoadLane(node, lane.start, entering: true, out Bezier4x3 entry))
                        _laneViewerBands.Add(new LaneViewerBand { curve = entry, width = lane.width, color = color });
                }
                if (TryFindRoadLane(node, lane.end, entering: false, out Bezier4x3 exit))
                    _laneViewerBands.Add(new LaneViewerBand { curve = exit, width = lane.width, color = color });
            }
        }

        private int LaneViewerRoot(int group)
        {
            while (_laneViewerParent[group] != group) group = _laneViewerParent[group];
            return group;
        }

        /// <summary>A lane vehicles or bicycles travel on. Markings are secondary lanes, and a
        /// master lane is only the container of a lane group. Bicycle lanes on a road are car
        /// lanes; a bicycle path is a pedestrian lane that allows bicycles. Crosswalks are left
        /// out even where bicycles may use them.</summary>
        private bool IsDrivingLane(Entity lane)
        {
            if (!EntityManager.HasComponent<Curve>(lane)
                || !EntityManager.HasComponent<Game.Net.Lane>(lane)
                || EntityManager.HasComponent<SecondaryLane>(lane)
                || EntityManager.HasComponent<MasterLane>(lane)) return false;
            if (EntityManager.HasComponent<CarLane>(lane)) return true;
            if (!EntityManager.HasComponent<PedestrianLane>(lane)) return false;
            var flags = EntityManager.GetComponentData<PedestrianLane>(lane).m_Flags;
            return (flags & PedestrianLaneFlags.AllowBicycle) != 0 && (flags & PedestrianLaneFlags.Crosswalk) == 0;
        }

        private float LaneWidth(Entity lane)
        {
            if (!EntityManager.HasComponent<Game.Prefabs.PrefabRef>(lane)) return 0f;
            Entity prefab = EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(lane).m_Prefab;
            return EntityManager.HasComponent<Game.Prefabs.NetLaneData>(prefab)
                ? EntityManager.GetComponentData<Game.Prefabs.NetLaneData>(prefab).m_Width
                : 0f;
        }

        /// <summary>The last (entering) or first (leaving) kLaneViewerTailM of the road lane that
        /// meets the node at <paramref name="at"/>.</summary>
        private bool TryFindRoadLane(Entity node, Game.Pathfind.PathNode at, bool entering, out Bezier4x3 piece)
        {
            piece = default;
            if (!EntityManager.HasBuffer<ConnectedEdge>(node)) return false;
            var edges = EntityManager.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int e = 0; e < edges.Length; e++)
            {
                Entity edge = edges[e].m_Edge;
                if (!EntityManager.HasBuffer<SubLane>(edge)) continue;
                var lanes = EntityManager.GetBuffer<SubLane>(edge, isReadOnly: true);
                for (int i = 0; i < lanes.Length; i++)
                {
                    Entity lane = lanes[i].m_SubLane;
                    if (!IsDrivingLane(lane)) continue;
                    var ends = EntityManager.GetComponentData<Game.Net.Lane>(lane);
                    if (!(entering ? ends.m_EndNode : ends.m_StartNode).Equals(at)) continue;

                    var curve = EntityManager.GetComponentData<Curve>(lane);
                    float part = curve.m_Length > 0.01f ? math.saturate(kLaneViewerTailM / curve.m_Length) : 1f;
                    piece = MathUtils.Cut(curve.m_Bezier, entering ? new float2(1f - part, 1f) : new float2(0f, part));
                    return true;
                }
            }
            return false;
        }

        private void DrawCommittedLines(OverlayRenderSystem.Buffer buf, Entity node, IReadOnlyList<MarkingEndpoint> endpoints)
        {
            if (node == Entity.Null || !EntityManager.HasBuffer<MarkingLine>(node) || !EntityManager.HasBuffer<MarkingSegment>(node))
                return;

            int hoveredLine = _uiSystem.UIHoveredLineIndex;
            if (hoveredLine < 0) hoveredLine = _tool.HoveredLineInGame;
            int hoveredSegLine = _uiSystem.UIHoveredSegmentLineIndex;
            int hoveredSegIdx = _uiSystem.UIHoveredSegmentIndex;

            var lines = EntityManager.GetBuffer<MarkingLine>(node, isReadOnly: true);
            var segs = EntityManager.GetBuffer<MarkingSegment>(node, isReadOnly: true);
            for (int l = 0; l < lines.Length; l++)
            {
                if (!MarkingCurveBuilder.TryBuild(endpoints, lines[l], out var full)) continue;
                bool isLineHighlighted = l == hoveredLine;
                // The UI numbers segments 0..K-1 within each line, not by buffer index.
                int perLineCounter = -1;
                for (int s = 0; s < segs.Length; s++)
                {
                    var seg = segs[s];
                    if (seg.lineIndex != l) continue;
                    perLineCounter++;
                    bool isThisSegmentHovered = l == hoveredSegLine && perLineCounter == hoveredSegIdx;

                    if (isLineHighlighted || isThisSegmentHovered)
                    {
                        Color color = seg.visible ? kColHighlightedCurve : kColHighlightedHidden;
                        float width = isThisSegmentHovered ? kHoveredSegmentCurveWidth : kHighlightedPairCurveWidth;
                        DrawSegmentCurve(buf, full, seg, color, width);
                    }
                    else if (!seg.visible)
                    {
                        DrawSegmentCurve(buf, full, seg, kColHiddenSegment, kHiddenSegmentWidth);
                    }

                    if (IsInnerBoundary(seg.tStart))
                        DrawIntersectionMarker(buf, MathUtils.Position(full, seg.tStart));
                    if (IsInnerBoundary(seg.tEnd))
                        DrawIntersectionMarker(buf, MathUtils.Position(full, seg.tEnd));
                }
            }
        }

        private static bool IsInnerBoundary(float t) => t > 0.001f && t < 0.999f;

        private static void DrawSegmentCurve(OverlayRenderSystem.Buffer buf, Bezier4x3 line, MarkingSegment seg, Color color, float width)
            => buf.DrawCurve(color, MathUtils.Cut(line, new float2(seg.tStart, seg.tEnd)), width);

        /// <summary>Drag preview from the source dot to the hovered dot, or to the cursor.</summary>
        private void DrawDragPreview(OverlayRenderSystem.Buffer buf, IReadOnlyList<MarkingEndpoint> endpoints)
        {
            int sourceIdx = _tool.SourceEndpointIndex;
            int hoverIdx = _tool.HoveredEndpointIndex;
            if (sourceIdx < 0 || sourceIdx >= endpoints.Count) return;

            var src = endpoints[sourceIdx];
            if (hoverIdx >= 0 && hoverIdx < endpoints.Count && hoverIdx != sourceIdx)
            {
                var dst = endpoints[hoverIdx];
                var bezier = BuildSmoothCurve(endpoints, src, dst);
                buf.DrawCurve(kColPreviewCurve, bezier, kPreviewCurveWidth);
            }
            else
            {
                // No dot hovered: straight line to the cursor's terrain hit.
                float3 to = _tool.CursorWorldPos;
                if (math.lengthsq(to - src.position) > kMinPreviewLengthSq)
                    buf.DrawLine(kColPreviewCurve, new Line3.Segment(src.position, to), kPreviewCurveWidth);
            }
        }

        /// <summary>Drag-preview curve. Uses <see cref="MarkingCurveBuilder"/> with the same
        /// starting pull factor a new line gets, so the preview matches the committed line.</summary>
        private static Bezier4x3 BuildSmoothCurve(IReadOnlyList<MarkingEndpoint> endpoints, MarkingEndpoint src, MarkingEndpoint dst)
            => MarkingCurveBuilder.Build(endpoints, src, dst, MarkingCurveBuilder.DefaultPullFactor(src, dst));

        /// <summary>Endpoint dots: free ones as hollow rings in the edge colour, connected ones
        /// filled with a white core, the source dot solid white inside a faint halo, the hovered
        /// dot solid and slightly larger.</summary>
        private void DrawEndpointDots(OverlayRenderSystem.Buffer buf, Entity node, IReadOnlyList<MarkingEndpoint> endpoints)
        {
            int sourceIdx = _tool.SourceEndpointIndex;
            int hoverIdx = _tool.HoveredEndpointIndex;

            _connectedScratch.Clear();
            if (node != Entity.Null && EntityManager.HasBuffer<MarkingLine>(node))
            {
                var lines = EntityManager.GetBuffer<MarkingLine>(node, isReadOnly: true);
                for (int l = 0; l < lines.Length; l++)
                {
                    _connectedScratch.Add((lines[l].sourceEdge, lines[l].sourceGapIndex));
                    _connectedScratch.Add((lines[l].targetEdge, lines[l].targetGapIndex));
                }
            }

            for (int i = 0; i < endpoints.Count; i++)
            {
                var ep = endpoints[i];
                Color edgeColor = EdgeDotColor(ep.edge);
                bool connected = _connectedScratch.Contains((ep.edge, ep.gapIndex));
                Color fill;
                Color outline;
                float diameter = kDotDiameter;
                float outlineWidth = kDotOutlineWidth;

                if (i == sourceIdx)
                {
                    fill = kColDotFillSource;
                    outline = kColDotOutlineSrc;
                    // Halo, drawn first so the dot sits on top.
                    DrawDot(buf, ep.position, kSourceHaloDiameter, kColTransparent, kColSourceHalo, kSourceHaloOutlineWidth);
                }
                else if (i == hoverIdx)
                {
                    fill = WithAlpha(edgeColor, 1.00f);
                    outline = kColDotOutline;
                    diameter = kDotDiameterHover;
                    outlineWidth = kDotOutlineWidthHover;
                }
                else if (connected)
                {
                    fill = edgeColor;
                    outline = kColDotOutline;
                }
                else
                {
                    // Hollow ring; the faint fill keeps it readable on dark asphalt.
                    fill = WithAlpha(edgeColor, kDotFreeFillAlpha);
                    outline = WithAlpha(edgeColor, kDotFreeOutlineAlpha);
                }

                DrawDot(buf, ep.position, diameter, fill, outline, outlineWidth);

                if (connected && i != sourceIdx)
                    DrawDot(buf, ep.position, kDotConnectedCoreDiameter, kColDotConnectedCore, kColTransparent, 0f);
            }
        }

        private static Color WithAlpha(Color c, float alpha) => new Color(c.r, c.g, c.b, alpha);

        /// <summary>Outlines every piece of the hovered area, the area counterpart of the line
        /// hover trace: cyan for visible pieces, red for hidden ones.</summary>
        private void DrawHoveredAreaOutline(OverlayRenderSystem.Buffer buf, Entity node, int areaIndex)
        {
            if (!EntityManager.HasBuffer<MarkingAreaPiece>(node)
                || !EntityManager.HasBuffer<MarkingAreaPieceVertex>(node)) return;
            var pieces = EntityManager.GetBuffer<MarkingAreaPiece>(node, isReadOnly: true);
            var verts = EntityManager.GetBuffer<MarkingAreaPieceVertex>(node, isReadOnly: true);
            for (int p = 0; p < pieces.Length; p++)
            {
                var pd = pieces[p];
                if (pd.areaIndex != areaIndex || pd.vertexCount < 3) continue;
                var color = pd.visible ? kColHighlightedCurve : kColHighlightedHidden;
                for (int v = 0; v < pd.vertexCount; v++)
                {
                    int i0 = pd.firstVertex + v;
                    int i1 = pd.firstVertex + (v + 1) % pd.vertexCount;
                    if (i0 < 0 || i1 < 0 || i0 >= verts.Length || i1 >= verts.Length) return;
                    buf.DrawLine(color, new Line3.Segment(verts[i0].position, verts[i1].position), kHighlightedPairCurveWidth);
                }
            }
        }

        /// <summary>Overlay while the user places the vertices of an area polygon. Layers are
        /// drawn back to front, as numbered below.</summary>
        private void DrawAreaModeOverlay(OverlayRenderSystem.Buffer buf)
        {
            var endpoints = _tool.Endpoints;
            var corners = _tool.CornerAnchors;
            var crossings = _tool.LineIntersections;
            var polygon = _tool.AreaPolygon;
            var hover = _tool.AreaHover;
            float3 cursor = _tool.CursorWorldPos;

            // 1. Candidates: lane endpoints, corner anchors and line crossings, all as hollow
            //    rings so the junction doesn't drown in solid dots.
            for (int i = 0; i < endpoints.Count; i++)
                DrawAreaCandidate(buf, endpoints[i].position);
            for (int i = 0; i < corners.Count; i++)
                DrawAreaCandidate(buf, corners[i].position);
            for (int i = 0; i < crossings.Count; i++)
                DrawAreaCandidate(buf, crossings[i].position);

            // 2. Contour through the placed vertices. Edges that follow a line come back sampled
            //    along it, so the preview shows the arc the committed area will follow.
            _tool.BuildAreaContourPath(_areaContourScratch);
            for (int i = 1; i < _areaContourScratch.Count; i++)
            {
                buf.DrawLine(kColAreaContour,
                    new Line3.Segment(_areaContourScratch[i - 1], _areaContourScratch[i]),
                    kAreaContourWidth);
            }

            // 3. Preview edge from the last placed vertex to the hovered candidate or the cursor,
            //    green when it would close the polygon.
            if (polygon.Count > 0)
            {
                var lastPos = polygon[polygon.Count - 1].position;
                float3 targetPos;
                bool closingImminent = false;
                if (hover.IsValid && _tool.TryGetAreaAnchorPos(hover, out var hovPos))
                {
                    targetPos = hovPos;
                    closingImminent = polygon.Count >= 3
                        && hover.kind == polygon[0].kind
                        && hover.refIndex == polygon[0].refIndex;
                }
                else
                {
                    targetPos = cursor;
                }
                if (math.lengthsq(targetPos - lastPos) > kMinPreviewLengthSq)
                {
                    buf.DrawLine(
                        closingImminent ? kColAreaPreviewClose : kColAreaPreview,
                        new Line3.Segment(lastPos, targetPos),
                        kAreaPreviewWidth);
                }
            }

            // 4. Placed vertices, on top of the contour.
            for (int i = 0; i < polygon.Count; i++)
                DrawDot(buf, polygon[i].position, kAreaPlacedDotDiameter, kColAreaPlacedFill, kColAreaCandOutline, kAreaCandDotOutlineWidth);

            // 5. Ring around the start vertex once clicking it would close the polygon.
            if (polygon.Count >= 3)
                DrawDot(buf, polygon[0].position, kAreaStartRingDiameter, kColTransparent, kColAreaPreviewClose, kAreaStartRingWidth);

            // 6. Hovered candidate, on top of everything.
            if (hover.IsValid && _tool.TryGetAreaAnchorPos(hover, out var hp))
                DrawDot(buf, hp, kAreaHoverDotDiameter, kColAreaHoverFill, kColAreaCandOutline, kAreaCandDotOutlineWidth);
        }

        private void DrawAreaCandidate(OverlayRenderSystem.Buffer buf, float3 position)
            => DrawDot(buf, position, kAreaCandDotDiameter, kColAreaCandFill, kColAreaCandRing, kAreaCandDotOutlineWidth);

        private void DrawIntersectionMarker(OverlayRenderSystem.Buffer buf, float3 p)
            => DrawDot(buf, p, kIntersectionDotDiameter, kColIntersection, kColIntersectionOutline, kIntersectionDotOutlineWidth);

        /// <summary>Faint ring around every node with at least one MarkingLine, so customised
        /// junctions are easy to spot. Skips the selected node, whose dots already mark it.</summary>
        private void DrawHasPairsRings(OverlayRenderSystem.Buffer buf, Entity excludeNode)
        {
            using var nodes = _nodesWithPairsQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++)
            {
                var n = nodes[i];
                if (n == excludeNode) continue;
                if (!EntityManager.HasBuffer<MarkingLine>(n)) continue;
                if (EntityManager.GetBuffer<MarkingLine>(n, isReadOnly: true).Length == 0) continue;
                DrawNodeRing(buf, n, kColNodeHasPairsRing, kNodeHasPairsDiameter, kNodeHasPairsOutlineWidth);
            }
        }

        private void DrawNodeRing(OverlayRenderSystem.Buffer buf, Entity node, Color ringColor, float diameter, float outlineWidth)
        {
            if (!EntityManager.HasComponent<Node>(node)) return;
            float3 pos = EntityManager.GetComponentData<Node>(node).m_Position;
            DrawDot(buf, pos, diameter, kColTransparent, ringColor, outlineWidth);
        }

        /// <summary>Flat circle at <paramref name="position"/>, projected onto the terrain unless
        /// it sits on an elevated deck (see <see cref="DotStyle"/>).</summary>
        private void DrawDot(OverlayRenderSystem.Buffer buf, float3 position, float diameter, Color fill, Color outline, float outlineWidth)
        {
            buf.DrawCircle(
                outlineColor: outline,
                fillColor: fill,
                outlineWidth: outlineWidth,
                styleFlags: DotStyle(position),
                direction: new float2(0f, 1f),
                position: position,
                diameter: diameter);
        }
    }
}
