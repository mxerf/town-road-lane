using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Common;
using Game.Input;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Emission;
using TownRoadLane.Systems.Topology;
using TownRoadLane.Utilities;

namespace TownRoadLane.Systems.Tool
{
    /// <summary>
    /// The marking tool: per-node line and area editing, toggled by
    /// <see cref="MarkingToolHotkeySystem"/>. The state machine follows Traffic's
    /// LaneConnectorToolSystem:
    ///
    ///   Default: no node selected; click a node to select it.
    ///   NodeSelected: dots shown; click a dot to start a line.
    ///   SourceSelected: click a second dot to create the line, or remove it if it exists.
    ///   AreaSelecting: placing the vertices of an area polygon.
    ///
    /// Cancel (Esc) steps back one state. Every state transition is logged.
    /// Area mode lives in MarkingNodeToolSystem.Area.cs, cursor hit-testing in
    /// MarkingNodeToolSystem.HitTest.cs.
    /// </summary>
    public partial class MarkingNodeToolSystem : ToolBaseSystem
    {
        private static readonly ILog log = Mod.log;

        public override string toolID => "MarkingNodeTool";

        private MarkingToolState _state;
        private Entity _selectedNode;
        private List<MarkingEndpoint> _endpoints = new List<MarkingEndpoint>();
        // Corner anchors where the kerbs of neighbouring edges meet. Used only by area mode.
        private List<MarkingCornerAnchor> _cornerAnchors = new List<MarkingCornerAnchor>();

        // Line-crossing anchors for area mode. Re-extracted whenever the node's line topology
        // hash changes, since adding or deleting a line or editing curvature moves the crossings
        // (see RefreshIntersectionAnchorsIfStale).
        private List<MarkingIntersectionAnchor> _lineIntersections = new List<MarkingIntersectionAnchor>();
        private int _lineIntersectionsHash;

        // Vertices placed so far in AreaSelecting; committed as a MarkingArea on the closing
        // click and cleared on exit, cancel or commit.
        private readonly List<AreaPolygonVertex> _areaPolygon = new List<AreaPolygonVertex>();
        // Candidate under the cursor in AreaSelecting.
        private AreaCandidate _areaHover = AreaCandidate.None;
        private int _sourceIdx = -1;
        private int _hoverIdx = -1;
        private int _lastLoggedHoverIdx = -2; // -2 = "never logged"; -1 = "no hover"
        private float3 _cursorWorldPos;
        private Entity _hoveredNode; // raycast result while tool is active; Entity.Null when no node under cursor

        // Style for the next line drawn. Kept when the tool is closed and reopened within a
        // session, so a style picked once stays picked.
        private MarkingStyle _currentStyle = MarkingStyle.Solid;
        private ProxyAction _cycleStyleAction;

        private ProxyAction _enterAreaAction;
        // Fill style for the next closed area, the area counterpart of _currentStyle.
        private ProxyAction _cycleAreaStyleAction;
        private int _currentAreaStyle;

        // Undo / redo of the selected node's edits (see MarkingHistory).
        private ProxyAction _undoAction;
        private ProxyAction _redoAction;
        // Counts applied undo/redo steps. The panel system watches it to drop its hover
        // indices, since rows shift under a still cursor just as they do after a delete.
        private int _historyTick;

        // A click in NodeSelected that misses every dot is hit-tested against committed lines,
        // and the panel expands the row of the line that was hit. The panel watches the tick,
        // so clicking the same line twice still registers. Line -1 means empty space: collapse
        // all rows.
        private int _lastClickedLine = -1;
        private int _lastClickedTick;
        // Area the same kind of click landed in, when it hit no line; -1 for none. The panel
        // opens that area's row. In area mode it is set by a click inside an area while no
        // point has been placed, and that click also leaves area mode.
        private int _lastClickedArea = -1;

        // Line under the cursor in NodeSelected, for the overlay highlight. Kept apart from the
        // UI hover so hovering the panel doesn't override it; the overlay prefers the UI hover.
        private int _hoveredLineInGame = -1;

        // Area the cursor is inside (NodeSelected only, and only when no dot or line is hovered,
        // since those are more specific). -1 means none. Highlights the panel row and the overlay.
        private int _hoveredAreaInGame = -1;

        public MarkingToolState ToolState => _state;
        public Entity SelectedNode => _selectedNode;
        public Entity HoveredNode => _hoveredNode;
        public IReadOnlyList<MarkingEndpoint> Endpoints => _endpoints;
        public IReadOnlyList<MarkingCornerAnchor> CornerAnchors => _cornerAnchors;
        public IReadOnlyList<MarkingIntersectionAnchor> LineIntersections => _lineIntersections;
        public IReadOnlyList<AreaPolygonVertex> AreaPolygon => _areaPolygon;
        public AreaCandidate AreaHover => _areaHover;
        public int SourceEndpointIndex => _sourceIdx;
        public int HoveredEndpointIndex => _hoverIdx;
        public float3 CursorWorldPos => _cursorWorldPos;
        public MarkingStyle CurrentStyle => _currentStyle;
        public int CurrentAreaStyle => _currentAreaStyle;
        public int LastClickedLine => _lastClickedLine;
        public int LastClickedTick => _lastClickedTick;
        public int LastClickedArea => _lastClickedArea;

        // True while the panel shows the Areas tab. Outside area mode the tool then works on
        // areas only: dots and lines are not targets, so a click cannot start a line.
        private bool _areasOnly;
        public bool AreasOnly => _areasOnly;

        /// <summary>Sent by the panel whenever its tab changes.</summary>
        public void SetAreasOnly(bool value)
        {
            _areasOnly = value;
            if (value && _state == MarkingToolState.SourceSelected) DropSource();
        }
        public int HoveredLineInGame => _hoveredLineInGame;
        public int HoveredAreaInGame => _hoveredAreaInGame;
        public int HistoryTick => _historyTick;

        /// <summary>True when <see cref="Undo"/> would do something: a contour vertex to take
        /// back in area mode, or a recorded edit of the selected node.</summary>
        public bool CanUndo
            => _selectedNode != Entity.Null
               && ((_state == MarkingToolState.AreaSelecting && _areaPolygon.Count > 0)
                   || MarkingHistory.CanUndo(EntityManager, _selectedNode));

        public bool CanRedo
            => _selectedNode != Entity.Null && MarkingHistory.CanRedo(EntityManager, _selectedNode);

        /// <summary>Takes back the last action on the selected node (hotkey and panel button).
        /// While an area contour is being drawn, the last action is the last placed vertex, so
        /// that goes first; committed edits follow once the contour is empty.</summary>
        public bool Undo()
        {
            if (_selectedNode == Entity.Null) return false;
            if (_state == MarkingToolState.AreaSelecting && _areaPolygon.Count > 0)
            {
                AreaUndoVertex();
                return true;
            }
            if (!MarkingHistory.Undo(EntityManager, _selectedNode)) return false;
            log.Debug($"tool: undo on node #{_selectedNode.Index}");
            OnHistoryApplied();
            return true;
        }

        /// <summary>Reapplies the action taken back by the last <see cref="Undo"/>.</summary>
        public bool Redo()
        {
            if (_selectedNode == Entity.Null) return false;
            if (!MarkingHistory.Redo(EntityManager, _selectedNode)) return false;
            log.Debug($"tool: redo on node #{_selectedNode.Index}");
            OnHistoryApplied();
            return true;
        }

        private void OnHistoryApplied()
        {
            _historyTick++;
            // Crossing anchors name lines by index, and a restored line list can number them
            // differently. A contour standing on one would silently move to another crossing,
            // so it is dropped; contours on road dots and corners are unaffected and stay.
            if (_state != MarkingToolState.AreaSelecting) return;
            for (int i = 0; i < _areaPolygon.Count; i++)
            {
                if (_areaPolygon[i].kind != AreaAnchorKind.LineIntersection) continue;
                log.Debug($"area: contour dropped after undo/redo (had {_areaPolygon.Count} vertices, one on a line crossing)");
                _areaPolygon.Clear();
                _areaHover = AreaCandidate.None;
                break;
            }
        }

        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;

        // Entry points for the panel controls that mirror the hotkeys (TownRoadLaneUISystem).
        // They are called from TriggerBinding handlers on the main thread, in the same phase as
        // OnUpdate, so no synchronisation is needed. The area-mode ones are in the Area part.

        /// <summary>Sets the style for the next line drawn (the state the style hotkey cycles).</summary>
        public void SetCurrentStyle(MarkingStyle style)
        {
            _currentStyle = style;
            log.Debug($"tool: UI set next-line style → {_currentStyle}");
        }

        /// <summary>Sets the fill style for the next closed area (the state the area-style hotkey
        /// cycles). A disabled style falls back to solid concrete.</summary>
        public void SetCurrentAreaStyle(int styleId)
        {
            _currentAreaStyle = math.clamp(styleId, 0, MarkingAreaEmissionSystem.kStyleCount - 1);
            if (!MarkingAreaEmissionSystem.IsStyleEnabled(_currentAreaStyle))
                _currentAreaStyle = MarkingAreaEmissionSystem.kStyleSolidConcrete;
            log.Debug($"tool: UI set next-area style → {_currentAreaStyle}");
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            // The actions stay disabled until OnStartRunning, so their keys aren't intercepted
            // while the tool is inactive.
            if (Mod.Settings != null)
            {
                _cycleStyleAction = Mod.Settings.GetAction(TownRoadLaneSetting.CycleMarkingStyle);
                _enterAreaAction = Mod.Settings.GetAction(TownRoadLaneSetting.EnterAreaMode);
                _cycleAreaStyleAction = Mod.Settings.GetAction(TownRoadLaneSetting.CycleAreaStyle);
                _undoAction = Mod.Settings.GetAction(TownRoadLaneSetting.UndoMarking);
                _redoAction = Mod.Settings.GetAction(TownRoadLaneSetting.RedoMarking);
            }
            log.Info($"MarkingNodeToolSystem: OnCreate — toolID='{toolID}' registered with ToolSystem.tools (count={m_ToolSystem.tools.Count}), cycleStyleAction={(_cycleStyleAction != null ? "OK" : "NULL")}, enterAreaAction={(_enterAreaAction != null ? "OK" : "NULL")}, cycleAreaStyleAction={(_cycleAreaStyleAction != null ? "OK" : "NULL")}");
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            ResetSelection();
            // The base UpdateActions is empty, so applyAction and friends stay disabled from the
            // last ResetActions and clicks do nothing. Enable them the way DefaultToolSystem does,
            // minus its internal DeferStateUpdating batching, which isn't accessible from a mod.
            applyAction.shouldBeEnabled = true;
            secondaryApplyAction.shouldBeEnabled = true;
            cancelAction.shouldBeEnabled = true;
            SetModActionsEnabled(true);
            log.Debug($"MarkingNodeToolSystem: activated, actions enabled (apply={applyAction != null}, cancel={cancelAction != null}, cycleStyle={_cycleStyleAction != null})");
        }

        protected override void OnStopRunning()
        {
            log.Debug($"MarkingNodeToolSystem: deactivated (state was {_state}, selectedNode #{_selectedNode.Index})");
            SetModActionsEnabled(false);
            ResetSelection();
            base.OnStopRunning();
        }

        /// <summary>Enables or disables the mod's own tool hotkeys. Each may be null when the
        /// settings or the binding failed to resolve.</summary>
        private void SetModActionsEnabled(bool enabled)
        {
            if (_cycleStyleAction != null) _cycleStyleAction.shouldBeEnabled = enabled;
            if (_enterAreaAction != null) _enterAreaAction.shouldBeEnabled = enabled;
            if (_cycleAreaStyleAction != null) _cycleAreaStyleAction.shouldBeEnabled = enabled;
            if (_undoAction != null) _undoAction.shouldBeEnabled = enabled;
            if (_redoAction != null) _redoAction.shouldBeEnabled = enabled;
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // Undo history belongs to one session of one loaded city.
            MarkingHistory.Clear();
        }

        private void ResetSelection()
        {
            _state = MarkingToolState.Default;
            _selectedNode = Entity.Null;
            _endpoints.Clear();
            _cornerAnchors.Clear();
            _areaPolygon.Clear();
            _areaHover = AreaCandidate.None;
            _sourceIdx = -1;
            _hoverIdx = -1;
            _lastLoggedHoverIdx = -2;
            _hoveredNode = Entity.Null;
            _lastClickedLine = -1; // so a new selection doesn't expand a stale panel row
            _lastClickedArea = -1;
            _lastClickedTick++;
            _hoveredLineInGame = -1;
        }

        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = TypeMask.Net | TypeMask.Terrain;
            m_ToolRaycastSystem.netLayerMask = Layer.Road | Layer.PublicTransportRoad | Layer.SubwayTrack | Layer.TrainTrack | Layer.TramTrack;
            m_ToolRaycastSystem.raycastFlags |= RaycastFlags.SubElements;
            m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround | CollisionMask.Overground;
        }

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            bool hitSomething = GetRaycastResult(out Entity hitEntity, out RaycastHit hit);
            bool hitNode = hitSomething && EntityManager.HasComponent<Node>(hitEntity);
            _cursorWorldPos = hitSomething ? hit.m_HitPosition : float3.zero;
            _hoveredNode = hitNode ? hitEntity : Entity.Null;
            _hoverIdx = (_state != MarkingToolState.Default && _state != MarkingToolState.AreaSelecting && !_areasOnly && hitSomething) ? FindHoveredEndpoint(_cursorWorldPos) : -1;
            // Lines can change from the panel while an area is being drawn.
            if (_state == MarkingToolState.AreaSelecting) RefreshIntersectionAnchorsIfStale();
            _areaHover = (_state == MarkingToolState.AreaSelecting && hitSomething) ? FindHoveredAreaCandidate(_cursorWorldPos) : AreaCandidate.None;

            // Skipped in SourceSelected, where the cursor is aiming at a target dot and line
            // highlights would be noise.
            _hoveredLineInGame = (_state == MarkingToolState.NodeSelected && !_areasOnly && _hoverIdx < 0 && hitSomething)
                ? HitTestLines(_cursorWorldPos)
                : -1;

            // Dots and lines are more specific targets, so they take priority over areas.
            // In area mode an area is a target only before the first point, and never under a dot.
            bool areaIsTarget = _state == MarkingToolState.NodeSelected
                ? _hoverIdx < 0 && _hoveredLineInGame < 0
                : _state == MarkingToolState.AreaSelecting && _areaPolygon.Count == 0 && !_areaHover.IsValid;
            _hoveredAreaInGame = (areaIsTarget && hitSomething)
                ? HitTestAreas(_cursorWorldPos)
                : -1;

            LogHoverChange();

            bool undoPressed = _undoAction != null && _undoAction.WasPerformedThisFrame();
            bool redoPressed = _redoAction != null && _redoAction.WasPerformedThisFrame();
            if (undoPressed) Undo();
            else if (redoPressed) Redo();

            // Works in any state; affects only lines created afterwards. Skipped on a redo
            // press: by default redo is Ctrl+Y and this is plain Y, and one key press must not
            // do both if the game reports the plain binding with a modifier held.
            if (!redoPressed && _cycleStyleAction != null && _cycleStyleAction.WasPerformedThisFrame())
            {
                _currentStyle = NextStyle(_currentStyle);
                log.Debug($"tool: cycled style → {_currentStyle}");
            }

            if (_cycleAreaStyleAction != null && _cycleAreaStyleAction.WasPerformedThisFrame())
            {
                _currentAreaStyle = MarkingAreaEmissionSystem.NextEnabledStyle(_currentAreaStyle);
                log.Debug($"tool: cycled area style → {_currentAreaStyle}");
            }

            // The area hotkey enters area mode, and pressing it again leaves without committing.
            if (_enterAreaAction != null && _enterAreaAction.WasPerformedThisFrame())
            {
                if (_state == MarkingToolState.NodeSelected)
                {
                    EnterAreaSelecting();
                    log.Debug($"area: entered AreaSelecting on node #{_selectedNode.Index}");
                }
                else if (_state == MarkingToolState.AreaSelecting)
                {
                    log.Debug($"area: cancelled AreaSelecting via hotkey (had {_areaPolygon.Count} vertices)");
                    LeaveAreaSelecting();
                }
            }

            // Cancel steps back one state; from Default it closes the tool.
            if (cancelAction.WasPressedThisFrame())
            {
                HandleCancel();
                return inputDeps;
            }

            // Right-click in area mode undoes the last vertex, as in IMT.
            if (_state == MarkingToolState.AreaSelecting && secondaryApplyAction.WasPressedThisFrame())
            {
                AreaUndoVertex();
                return inputDeps;
            }

            // Outside area mode right-click does nothing: lines are removed by repeating the
            // create gesture (see TogglePair).

            if (applyAction.WasPressedThisFrame())
                HandleApply(hitSomething, hitNode, hitEntity);

            return inputDeps;
        }

        /// <summary>Logs hover changes only, not every frame.</summary>
        private void LogHoverChange()
        {
            if (_hoverIdx == _lastLoggedHoverIdx) return;
            if (_hoverIdx >= 0)
            {
                var ep = _endpoints[_hoverIdx];
                log.Debug($"tool: hover endpoint idx={_hoverIdx} edge=#{ep.edge.Index} gap={ep.gapIndex}");
            }
            else if (_lastLoggedHoverIdx >= 0)
            {
                log.Debug($"tool: hover cleared (was idx={_lastLoggedHoverIdx})");
            }
            _lastLoggedHoverIdx = _hoverIdx;
        }

        private void HandleCancel()
        {
            if (_state == MarkingToolState.AreaSelecting)
            {
                log.Debug($"area: cancelled AreaSelecting via Esc (had {_areaPolygon.Count} vertices)");
                LeaveAreaSelecting();
            }
            else if (_state == MarkingToolState.SourceSelected)
            {
                log.Debug($"tool: cancel — clearing source #{_sourceIdx}");
                DropSource();
            }
            else if (_state == MarkingToolState.NodeSelected)
            {
                log.Debug($"tool: cancel — deselecting node #{_selectedNode.Index}");
                ResetSelection();
            }
            else
            {
                log.Debug("tool: cancel from Default — deactivating tool");
                m_ToolSystem.activeTool = m_DefaultToolSystem;
            }
        }

        private void HandleApply(bool hitSomething, bool hitNode, Entity hitEntity)
        {
            int hitIndex = hitSomething ? hitEntity.Index : -1;
            // Tells apart a missing apply event, a click with no raycast hit, and a hit on
            // something that isn't a node.
            log.Debug($"tool: LMB fired — state={_state}, hitSomething={hitSomething}, hitEntity=#{hitIndex}, hasNode={hitNode}");
            switch (_state)
            {
                case MarkingToolState.Default:
                    if (hitNode)
                        SelectNode(hitEntity);
                    else
                        log.Debug($"tool: click in Default ignored (hit #{hitIndex}, no Node)");
                    break;

                case MarkingToolState.NodeSelected:
                    if (_hoverIdx >= 0)
                    {
                        _sourceIdx = _hoverIdx;
                        _state = MarkingToolState.SourceSelected;
                        log.Debug($"tool: source endpoint chosen — idx={_sourceIdx} edge=#{_endpoints[_sourceIdx].edge.Index} gap={_endpoints[_sourceIdx].gapIndex}");
                    }
                    else if (hitNode && hitEntity != _selectedNode)
                    {
                        SelectNode(hitEntity);
                    }
                    else if (hitSomething)
                    {
                        // Neither a dot nor another node: expand the panel row of the line
                        // under the cursor, if any, else of the area the click is inside.
                        int clickedLine = _areasOnly ? -1 : HitTestLines(_cursorWorldPos);
                        _lastClickedLine = clickedLine;
                        _lastClickedArea = clickedLine < 0 ? HitTestAreas(_cursorWorldPos) : -1;
                        _lastClickedTick++;
                        log.Debug($"tool: click on line #{clickedLine}, area #{_lastClickedArea} (-1 = none)");
                    }
                    else
                    {
                        log.Debug("tool: click in NodeSelected — no dot/raycast, ignored");
                    }
                    break;

                case MarkingToolState.SourceSelected:
                    if (_hoverIdx >= 0 && _hoverIdx != _sourceIdx)
                    {
                        TogglePair(_endpoints[_sourceIdx], _endpoints[_hoverIdx]);
                        DropSource();
                    }
                    else
                    {
                        log.Debug("tool: click in SourceSelected — no different target dot hovered, ignored");
                    }
                    break;

                case MarkingToolState.AreaSelecting:
                    if (!_areaHover.IsValid)
                    {
                        // Before the first point, a click inside an existing area opens its
                        // panel row and ends area mode, so it can be configured.
                        int clickedArea = (_areaPolygon.Count == 0 && hitSomething) ? HitTestAreas(_cursorWorldPos) : -1;
                        if (clickedArea >= 0)
                        {
                            _lastClickedLine = -1;
                            _lastClickedArea = clickedArea;
                            _lastClickedTick++;
                            log.Debug($"area: click on area #{clickedArea} → leave AreaSelecting");
                            LeaveAreaSelecting();
                        }
                        else
                        {
                            log.Debug("area: LMB with no hovered candidate, ignored");
                        }
                    }
                    else if (AreaCanCloseOn(_areaHover))
                        AreaClose();
                    else
                        AreaAddVertex(_areaHover);
                    break;
            }
        }

        private void SelectNode(Entity node)
        {
            _selectedNode = node;
            // Logs a per-edge, per-lane breakdown, to debug missing endpoints from a user's log.
            // Runs only on node click.
            _endpoints = MarkingEndpointExtractor.Extract(EntityManager, node, log: true);
            _cornerAnchors = MarkingEndpointExtractor.ExtractCornerAnchors(EntityManager, node);
            RefreshIntersectionAnchors();
            _sourceIdx = -1;
            _state = MarkingToolState.NodeSelected;
            int existingLines = EntityManager.HasBuffer<MarkingLine>(node)
                ? EntityManager.GetBuffer<MarkingLine>(node, isReadOnly: true).Length
                : 0;
            int existingSegs = EntityManager.HasBuffer<MarkingSegment>(node)
                ? EntityManager.GetBuffer<MarkingSegment>(node, isReadOnly: true).Length
                : 0;
            log.Debug($"tool: selected node #{node.Index} — {_endpoints.Count} endpoint(s), {_cornerAnchors.Count} corner(s), {existingLines} line(s), {existingSegs} segment(s)");
        }

        /// <summary>Forgets the half-picked line and goes back to NodeSelected.</summary>
        private void DropSource()
        {
            _sourceIdx = -1;
            _state = MarkingToolState.NodeSelected;
        }

        /// <summary>Removes the line between the two endpoints (in either direction) if it
        /// exists, otherwise adds it, as in Traffic. On removal,
        /// MarkingTopologySystem.OnLineRemoved reindexes the segment buffer so per-segment
        /// overrides on the other lines survive.</summary>
        private void TogglePair(MarkingEndpoint src, MarkingEndpoint dst)
        {
            // Roundabout: two road dots of different roads become a chain around the island
            // instead of one curve across it (see MarkingNodeToolSystem.Ring.cs).
            if (TryRouteAroundRing(src, dst)) return;

            MarkingHistory.Record(EntityManager, _selectedNode, MarkingEditKind.ToggleLine);
            if (!EntityManager.HasBuffer<MarkingLine>(_selectedNode))
                EntityManager.AddBuffer<MarkingLine>(_selectedNode);
            var buf = EntityManager.GetBuffer<MarkingLine>(_selectedNode);

            for (int i = 0; i < buf.Length; i++)
            {
                var p = buf[i];
                bool sameDirection = LineStartsAt(p, src) && LineEndsAt(p, dst);
                bool swappedSides = LineStartsAt(p, dst) && LineEndsAt(p, src);
                if (sameDirection || swappedSides)
                {
                    log.Debug($"tool: toggled OFF line #{i} on node #{_selectedNode.Index}");
                    buf.RemoveAt(i);
                    MarkingTopologySystem.OnLineRemoved(EntityManager, _selectedNode, i);
                    EntityManager.MarkUpdated(_selectedNode);
                    return;
                }
            }

            buf.Add(new MarkingLine
            {
                sourceEdge = src.edge,
                sourceGapIndex = src.gapIndex,
                targetEdge = dst.edge,
                targetGapIndex = dst.gapIndex,
                style = (int)_currentStyle,
                curvature = MarkingCurveBuilder.DefaultPullFactor(src, dst),
            });
            EntityManager.MarkUpdated(_selectedNode);
            log.Debug($"tool: toggled ON line #{buf.Length - 1} on node #{_selectedNode.Index} style={_currentStyle} — "
                + $"src(edge=#{src.edge.Index} gap={src.gapIndex}) → "
                + $"dst(edge=#{dst.edge.Index} gap={dst.gapIndex})");
        }

        private static bool LineStartsAt(MarkingLine line, MarkingEndpoint ep)
            => line.sourceEdge == ep.edge && line.sourceGapIndex == ep.gapIndex;

        private static bool LineEndsAt(MarkingLine line, MarkingEndpoint ep)
            => line.targetEdge == ep.edge && line.targetGapIndex == ep.gapIndex;

        /// <summary>Next <see cref="MarkingStyle"/> value, wrapping around. New enum values join
        /// the cycle automatically.</summary>
        private static MarkingStyle NextStyle(MarkingStyle current)
        {
            var values = (MarkingStyle[])System.Enum.GetValues(typeof(MarkingStyle));
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] == current) return values[(i + 1) % values.Length];
            }
            return MarkingStyle.Solid;
        }
    }
}
