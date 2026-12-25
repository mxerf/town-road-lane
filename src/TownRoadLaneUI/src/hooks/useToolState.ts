import { useMemo } from "react";
import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";

// Mirrors PanelStateVM published by the C# `TownRoadLaneUISystem`. The binding is typed
// through GenericUIWriter, so field names are the contract. C# pushes a new object only when
// a hash of the marking buffers changes. Screen-space popover anchors travel on a separate
// per-frame binding (positionRegistry.ts).

export interface SegmentVM {
  lineIndex: number;
  segmentIndex: number;   // dense per-line index in buffer order, hidden segments included
  tStart: number;
  tEnd: number;
  visible: boolean;
  // Starts as the line's style; the user can override single segments in the popover.
  style: number;
  lengthM: number;        // arc length in metres along the segment's Bezier
}

export interface LineVM {
  lineIndex: number;
  style: number;          // MarkingStyle enum value
  // Curvature in integer percent: 0 is a straight chord, 50 the default arc (pull factor
  // 0.4), 100 the roundest (pull factor 0.8).
  curv: number;
  segments: SegmentVM[];
}

// A closed polygon area on the selected node. Lines crossing the area cut it into pieces;
// pieceCount and visiblePieces count those.
export interface AreaVM {
  areaIndex: number;
  styleId: number;        // index into the C# kStyleSurfaceNames catalogue
  visible: boolean;
  vertexCount: number;
  patternKind: number;    // 0 plain, 1 stripes, 2 crossed, 3 chevrons
  thicknessCm: number;
  spacingCm: number;
  angleDeg: number;
  maxAngleDeg: number;
  opacityPct: number;     // 20..100 in steps of 20
  rotationDeg: number;    // 0..359, 0 = automatic direction
  patternCustom: boolean; // any value differs from the style default
  pieceCount: number;
  visiblePieces: number;
}

// Mirrors MarkingNodeToolSystem.State.
export const TOOL_STATE = {
  Default: 0,
  NodeSelected: 1,
  SourceSelected: 2,
  AreaSelecting: 3,
} as const;

export interface ToolStateVM {
  isActive: boolean;
  // TOOL_STATE value. In AreaSelecting the panel shows the contour progress and a cancel
  // button.
  toolState: number;
  // Vertices collected so far in the area contour being drawn (AreaSelecting only).
  areaVertexCount: number;
  // Fill style for the next area the user closes (cycled by U or set in the panel).
  currentAreaStyle: number;
  selectedNodeIndex: number; // -1 when no node is selected
  currentStyle: number;    // style for the next line drawn
  // Line the user clicked in the world (near its Bezier, not on a dot). lastClickedTick is
  // bumped on every click, even on the same line, and the panel expands the matching row
  // when it changes.
  lastClickedLine: number;
  lastClickedTick: number;
  // Area that click landed in when it hit no line, -1 for none.
  lastClickedArea: number;
  // Line under the cursor in the world, -1 for none. The panel highlights its row, the
  // counterpart of cmdSetHoveredLine.
  hoveredLineInGame: number;
  // Area whose piece is under the cursor in the world. Lines and dots win when both match.
  hoveredAreaInGame: number;
  // The selected node carries MarkingOverride{All}: its vanilla markings are hidden
  // regardless of user lines.
  vanillaHidden: boolean;
  lines: LineVM[];
  areas: AreaVM[];
  // Whether Undo / Redo have anything to act on. Optional: a C# build without the undo
  // stack does not send them, so read them as `!!state.canUndo`.
  canUndo?: boolean;
  canRedo?: boolean;
}

const EMPTY: ToolStateVM = {
  isActive: false,
  toolState: 0,
  areaVertexCount: 0,
  currentAreaStyle: 0,
  selectedNodeIndex: -1,
  currentStyle: 0,
  lastClickedLine: -1,
  lastClickedTick: 0,
  lastClickedArea: -1,
  hoveredLineInGame: -1,
  hoveredAreaInGame: -1,
  vanillaHidden: false,
  lines: [],
  areas: [],
  canUndo: false,
  canRedo: false,
};

const STATE_BINDING = bindValue<ToolStateVM>(BINDING_GROUP, "GetPanelState", EMPTY);

// GenericUIWriter always writes every field and C# initialises the arrays, so only a null or
// undefined push needs guarding.
const normalizeToolState = (state: ToolStateVM | null | undefined): ToolStateVM =>
  state
    ? {
        ...state,
        lines: Array.isArray(state.lines) ? state.lines : [],
        areas: Array.isArray(state.areas) ? state.areas : [],
      }
    : EMPTY;

// useValue returns the same object until C# pushes a new one, so memoizing on it keeps the
// result stable between pushes.
export const useToolState = (): ToolStateVM => {
  const state = useValue(STATE_BINDING);
  return useMemo(() => normalizeToolState(state), [state]);
};

// Commands to C#.

export const cmdToggleSegment = (lineIndex: number, segmentIndex: number) => {
  trigger(BINDING_GROUP, "ToggleSegment", lineIndex, segmentIndex);
};

export const cmdSetLineStyle = (lineIndex: number, style: number) => {
  trigger(BINDING_GROUP, "SetLineStyle", lineIndex, style);
};

// Per-segment style override; the line's own style stays unchanged.
export const cmdSetSegmentStyle = (lineIndex: number, segmentIndex: number, style: number) => {
  trigger(BINDING_GROUP, "SetSegmentStyle", lineIndex, segmentIndex, style);
};

export const cmdDeleteLine = (lineIndex: number) => {
  trigger(BINDING_GROUP, "DeleteLine", lineIndex);
};

// percent is 0..100; C# maps it onto the Bezier pull factor range 0..0.8.
export const cmdSetLineCurvature = (lineIndex: number, percent: number) => {
  trigger(BINDING_GROUP, "SetLineCurvature", lineIndex, percent);
};

// Toggles the "hide vanilla markings" override on the selected node. Works with no lines
// drawn.
export const cmdToggleVanillaMarkings = () => {
  trigger(BINDING_GROUP, "ToggleVanillaMarkings");
};

// Toggles the marking tool, same as Ctrl+M. Used by the toolbar button in GameTopLeft.
export const cmdActivateTool = () => {
  trigger(BINDING_GROUP, "ActivateTool");
};

// Style for the next line drawn; the panel counterpart of the Y hotkey.
export const cmdSetCurrentStyle = (style: number) => {
  trigger(BINDING_GROUP, "SetCurrentStyle", style);
};

// Fill style for the next area closed; the panel counterpart of the U hotkey.
export const cmdSetCurrentAreaStyle = (styleId: number) => {
  trigger(BINDING_GROUP, "SetCurrentAreaStyle", styleId);
};

// Switches between line drawing (NodeSelected) and area drawing (AreaSelecting), like the
// A hotkey. Leaving area mode drops an unfinished contour.
export const cmdToggleAreaMode = () => {
  trigger(BINDING_GROUP, "ToggleAreaMode");
};

// Tells the tool which tab the panel shows. On Areas, outside area mode, dots and lines are
// not targets, so a click cannot start a line.
export const cmdSetAreasTab = (areasTab: boolean) => {
  trigger(BINDING_GROUP, "SetAreasTab", areasTab);
};

// Leaves area mode; a no-op when the tool is not in it.
export const cmdExitAreaMode = () => {
  trigger(BINDING_GROUP, "ExitAreaMode");
};

export const cmdSetAreaPattern = (areaIndex: number, field: "thicknessCm" | "spacingCm" | "angleDeg", value: number) => {
  trigger(BINDING_GROUP, "SetAreaPattern", areaIndex, field, value);
};

export const cmdResetAreaPattern = (areaIndex: number) => {
  trigger(BINDING_GROUP, "ResetAreaPattern", areaIndex);
};

export const cmdSetAreaOpacity = (areaIndex: number, percent: number) => {
  trigger(BINDING_GROUP, "SetAreaOpacity", areaIndex, percent);
};

export const cmdSetAreaRotation = (areaIndex: number, degrees: number) => {
  trigger(BINDING_GROUP, "SetAreaRotation", areaIndex, degrees);
};

export const cmdSetAreaStyle = (areaIndex: number, styleId: number) => {
  trigger(BINDING_GROUP, "SetAreaStyle", areaIndex, styleId);
};

export const cmdToggleAreaVisible = (areaIndex: number) => {
  trigger(BINDING_GROUP, "ToggleAreaVisible", areaIndex);
};

// The area's pieces and vanilla Area entities go away on the next tick.
export const cmdDeleteArea = (areaIndex: number) => {
  trigger(BINDING_GROUP, "DeleteArea", areaIndex);
};

// Removes all lines and areas from the selected node and clears the vanilla-hide override.
export const cmdResetNode = () => {
  trigger(BINDING_GROUP, "ResetNode");
};

// Undo / redo of the last marking edit; the panel counterparts of Ctrl+Z and Ctrl+Y, which
// C# handles itself.
export const cmdUndo = () => {
  trigger(BINDING_GROUP, "Undo");
};

export const cmdRedo = () => {
  trigger(BINDING_GROUP, "Redo");
};

// Line row hovered in the panel; MarkingOverlaySystem draws that line thicker and brighter
// on the road. Pass -1 on leave.
export const cmdSetHoveredLine = (lineIndex: number) => {
  trigger(BINDING_GROUP, "SetHoveredLine", lineIndex);
};

// Like cmdSetHoveredLine, but highlights a single segment. Pass (-1, -1) on leave.
export const cmdSetHoveredSegment = (lineIndex: number, segmentIndex: number) => {
  trigger(BINDING_GROUP, "SetHoveredSegment", lineIndex, segmentIndex);
};

// Area counterpart of cmdSetHoveredLine: the overlay outlines every piece of the area.
export const cmdSetHoveredArea = (areaIndex: number) => {
  trigger(BINDING_GROUP, "SetHoveredArea", areaIndex);
};

// Passes the row's own index, and C# clears the hover only if that index still holds it:
// cohtml can deliver the next row's mouseenter before this row's mouseleave.
export const cmdClearHoveredArea = (areaIndex: number) => {
  trigger(BINDING_GROUP, "ClearHoveredArea", areaIndex);
};
