// React's KeyboardEvent is aliased so the bare name stays the DOM type, which the
// document-level hotkey handler below uses.
import { ChangeEvent, Component, ErrorInfo, KeyboardEvent as ReactKeyboardEvent, MouseEvent as ReactMouseEvent, ReactNode, WheelEvent as ReactWheelEvent, useEffect, useState } from "react";
import { createPortal } from "react-dom";
import {
  useToolState,
  cmdToggleSegment,
  cmdSetLineStyle,
  cmdSetSegmentStyle,
  cmdDeleteLine,
  cmdSetHoveredLine,
  cmdSetHoveredSegment,
  cmdSetHoveredArea,
  cmdClearHoveredArea,
  cmdSetLineCurvature,
  cmdToggleVanillaMarkings,
  cmdActivateTool,
  cmdSetCurrentStyle,
  cmdSetCurrentAreaStyle,
  cmdToggleAreaMode,
  cmdSetAreaStyle,
  cmdSetAreaPattern,
  cmdResetAreaPattern,
  cmdSetAreaOpacity,
  cmdSetAreaRotation,
  cmdToggleAreaVisible,
  cmdDeleteArea,
  cmdCopyArea,
  cmdPasteArea,
  cmdResetNode,
  cmdUndo,
  cmdRedo,
  TOOL_STATE,
  LineVM,
  SegmentVM,
  AreaVM,
} from "../hooks/useToolState";
import {
  usePinnedStyles,
  cmdTogglePinLineStyle,
  cmdTogglePinAreaStyle,
} from "../hooks/usePinnedStyles";
import { registerSegmentAnchor, setAnchorExpanded, segKey, areaKey } from "../hooks/positionRegistry";
import { useConfirm, useKeyedConfirm } from "../hooks/useConfirm";
import { ChevronRight, Cross, Eye, EyeOff, Trash, Cycle, Undo, Redo, LineMark, AreaMark, Copy, Paste, Check } from "../components/icons";
import { LineStylePreview, AreaStylePreview, isG87LineStyle } from "../components/stylePreviews";
import { Dropdown, DropdownOption } from "../components/Dropdown";
import { QuickPicker, PickerTile, PickerIconBtn } from "../components/QuickPicker";
import { TooltipProvider, Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { tokens as T } from "../styles/tokens";
import {
  Panel,
  PanelStickyChrome,
  PanelScroll,
  PanelTitle,
  PasteConfirmBtn,
  PanelHeaderRow,
  CloseBtn,
  StatusRow,
  StatusDot,
  ToggleRow,
  IconToggleBtn,
  FoldoutHeader,
  NodeIdText,
  PanelHint,
  PanelList,
  PanelDock,
  SideTabs,
  SideTab,
  SideTabCount,
  SideTabAsk,
  DraftBox,
  DraftHint,
  FieldRow,
  FieldLabel,
  SectionTitle,
  HintsBox,
  HintRow,
  HintKey,
  LineRowOuter,
  LineHeader,
  LineChevron,
  LineTitle,
  SwatchWrap,
  G87Mark,
  LineSegCount,
  LineBody,
  StyleRow,
  CurvRow,
  CurvLabel,
  CurvInput,
  CurvUnit,
  CurvResetBtn,
  CurvStepBtn,
  PopoverRoot,
  PopoverMarker,
  SegmentRow,
  SegmentInfo,
  SegmentLen,
  SegmentIndicator,
  Btn,
  ConfirmRow,
} from "./panel.styles";

// An exception inside the panel must not reach the game's React root, where it would take
// down the whole HUD. The error is logged and a small error panel with a retry button is
// shown instead.
class PanelErrorBoundary extends Component<{ children: ReactNode }, { error: Error | null }> {
  state = { error: null as Error | null };
  static getDerivedStateFromError(error: Error) { return { error }; }
  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error("TownRoadLane panel crashed:", error, info);
  }
  render() {
    if (this.state.error) {
      return <PanelErrorFallback error={this.state.error} onRetry={() => this.setState({ error: null })} />;
    }
    return this.props.children;
  }
}

const PanelErrorFallback = ({ error, onRetry }: { error: Error; onRetry: () => void }) => {
  const t = useT();
  return (
    <Panel style={{ borderColor: T.colorDanger }}>
      <PanelTitle>{t("panel.error.title")}</PanelTitle>
      <PanelHint>{error.message}</PanelHint>
      <Btn onClick={onRetry}>{t("panel.error.retry")}</Btn>
    </Panel>
  );
};

// MarkingStyle values from C#, in dropdown order.
const STYLE_VALUES = [0, 1, 5, 8, 4, 10, 11, 13, 12, 2, 3, 6, 7, 9] as const;
type StyleValue = typeof STYLE_VALUES[number];

// STYLE_VALUES groups related looks for the dropdown (vanilla white, vanilla yellow, G87,
// curb). The enum values themselves only ever get appended, so their numeric order means
// nothing for display.
const STYLE_KEYS: Record<number, StringKey> = {
  0: "style.solid",
  1: "style.dashed",
  2: "style.g87Solid",
  3: "style.g87Dashed",
  4: "style.doubleSolid",
  5: "style.dashedDense",
  6: "style.g87Yellow",
  7: "style.g87YellowDashed",
  8: "style.dashedLong",
  9: "style.curb",
  10: "style.yellowSolid",
  11: "style.yellowDashed",
  12: "style.yellowDoubleSolid",
  13: "style.yellowSolidDashed",
};

const styleLabel = (t: ReturnType<typeof useT>, style: number): string =>
  t(STYLE_KEYS[style] ?? "style.unknown");

// Area fill styles; ids match kStyleSurfaceNames in MarkingAreaEmissionSystem. Ids are
// saved with each area, so they only get appended and their order means nothing for
// display. 7-13 and 16 are unused slots and stay hidden; 15 and 17+ are the vanilla surfaces
// built by VanillaSurfaceLateClone.
const AREA_STYLE_VALUES = [0, 14, 1, 2, 3, 4, 25, 26, 27, 28, 23, 24, 5, 6, 15, 17, 18, 19, 20, 21, 22] as const;
const AREA_STYLE_ID_SET: ReadonlySet<number> = new Set(AREA_STYLE_VALUES);

const areaStyleLabel = (t: ReturnType<typeof useT>, styleId: number): string => {
  const key = `areaStyle.${styleId}` as StringKey;
  return AREA_STYLE_ID_SET.has(styleId) ? t(key) : t("style.unknown");
};

// Option lists for every style picker (panel rows and popovers). Pinned favourites
// (usePinnedStyles) come first, both groups in catalogue order.
const sortPinnedFirst = <V,>(opts: DropdownOption<V>[]): DropdownOption<V>[] =>
  [...opts.filter((o) => o.pinned), ...opts.filter((o) => !o.pinned)];

const makeLineStyleOptions = (t: ReturnType<typeof useT>, pinned: number[]): DropdownOption<StyleValue>[] =>
  sortPinnedFirst(
    STYLE_VALUES.map((s) => ({
      value: s,
      label: styleLabel(t, s),
      preview: <LineStylePreview style={s} width={28} height={8} />,
      pinned: pinned.includes(s),
    })),
  );

const makeAreaStyleOptions = (t: ReturnType<typeof useT>, pinned: number[]): DropdownOption<number>[] =>
  sortPinnedFirst(
    AREA_STYLE_VALUES.map((s) => ({
      value: s,
      label: areaStyleLabel(t, s),
      preview: <AreaStylePreview styleId={s} size={12} />,
      pinned: pinned.includes(s),
    })),
  );

// Line picker tiles: one per look, with its white and its yellow style id where it has one.
// Vanilla has no yellow short or long dash and no white solid + dashed, and a curb has no
// colour.
const lineTiles = (t: ReturnType<typeof useT>): PickerTile[] => {
  const preview = (id: number) => <LineStylePreview style={id} width={44} height={10} />;
  return [
    { label: t("style.solid"), white: 0, yellow: 10, preview },
    { label: t("style.dashed"), white: 1, yellow: 11, preview },
    { label: t("style.dashedDense"), white: 5, preview },
    { label: t("style.dashedLong"), white: 8, preview },
    { label: t("style.doubleSolid"), white: 4, yellow: 12, preview },
    { label: t("picker.solidDashed"), yellow: 13, preview },
    { label: t("style.g87Solid"), white: 2, yellow: 6, preview },
    { label: t("style.g87Dashed"), white: 3, yellow: 7, preview },
    { label: t("style.curb"), white: 9, yellow: 9, preview },
  ];
};

// Area picker tiles, six to a row. Stripes, adjustable stripes and chevrons exist in white and
// in yellow and are one tile each; every other fill has a single version.
const areaTiles = (t: ReturnType<typeof useT>): PickerTile[] => {
  const preview = (id: number) => <AreaStylePreview styleId={id} size={18} />;
  const one = (label: string, id: number): PickerTile => ({ label, white: id, yellow: id, preview });
  return [
    { label: t("picker.area.stripes"), white: 2, yellow: 4, preview },
    { label: t("picker.area.stripesAdj"), white: 26, yellow: 28, preview },
    one(t("picker.area.sparse"), 3),
    one(t("picker.area.sparseAdj"), 27),
    { label: t("picker.area.chevrons"), white: 23, yellow: 24, preview },
    one(t("picker.area.box"), 1),
    one(t("picker.area.boxAdj"), 25),
    one(t("picker.area.bike"), 5),
    one(t("picker.area.bus"), 6),
    one(t("picker.area.concrete"), 0),
    one(t("picker.area.asphalt"), 14),
    one(t("picker.area.pavement"), 19),
    one(t("picker.area.grass"), 15),
    one(t("picker.area.grassDark"), 17),
    one(t("picker.area.sand"), 18),
    one(t("picker.area.tiles1"), 20),
    one(t("picker.area.tiles2"), 21),
    one(t("picker.area.tiles3"), 22),
  ];
};

// Mounted into GameTopRight by moduleRegistry.
export const TownRoadLanePanel = () => (
  <PanelErrorBoundary>
    <TooltipProvider>
      <TownRoadLanePanelInner />
    </TooltipProvider>
  </PanelErrorBoundary>
);

// Hover expansion shared by the in-world popovers. Collapsed, a popover is a small marker so
// a line with many segments doesn't fill the view with buttons; hovering opens its picker.
// `hover` and `unhover` drive the in-world highlight.
const usePopoverHover = (anchorKey: string, hover: () => void, unhover: () => void) => {
  const [expanded, setExpanded] = useState(false);
  const deleteConfirm = useConfirm();
  const showButtons = expanded;

  // Lets the registry keep the popover at full size while the buttons are shown. The
  // flag is cleared on unmount when the ref callback unregisters the anchor.
  useEffect(() => {
    setAnchorExpanded(anchorKey, showButtons);
  }, [anchorKey, showButtons]);

  return {
    showButtons,
    deleteConfirm,
    onMouseEnter: () => {
      setExpanded(true);
      hover();
    },
    onMouseLeave: () => {
      deleteConfirm.disarm();
      setExpanded(false);
      unhover();
    },
  };
};

// In-world popover at a segment's midpoint. The marker is white when the segment is visible
// and red when hidden; hovering it opens the quick picker above it (visibility, colour,
// favourite, two-press delete of the whole line, and the style tiles).
//
// Position is not React state: the root registers with positionRegistry, which writes
// left/top/transform on each GetScreenPoints push, hides the popover while its segment is
// off-screen and scales it with camera distance.
const SegmentPopover = ({ seg }: { seg: SegmentVM }) => {
  const t = useT();
  const pinned = usePinnedStyles();
  const key = segKey(seg.lineIndex, seg.segmentIndex);
  const popover = usePopoverHover(
    key,
    // Highlight just this segment, not the whole line.
    () => cmdSetHoveredSegment(seg.lineIndex, seg.segmentIndex),
    () => cmdSetHoveredSegment(-1, -1),
  );

  // Portalled to document.body: inside GameTopRight, `position: fixed` would be relative to
  // the slot rather than the viewport (the slot probably has a transform), while the screen
  // points from Camera.WorldToScreenPoint are viewport coordinates.
  return createPortal(
    <PopoverRoot
      ref={(el: HTMLElement | null) => registerSegmentAnchor(key, el)}
      onMouseEnter={popover.onMouseEnter}
      onMouseLeave={popover.onMouseLeave}
    >
      <PopoverMarker $hidden={!seg.visible} />
      {popover.showButtons && (
        <QuickPicker
          tiles={lineTiles(t)}
          columns={3}
          tileWidth={72}
          value={seg.style}
          onPick={(s) => cmdSetSegmentStyle(seg.lineIndex, seg.segmentIndex, s)}
          visible={seg.visible}
          onToggleVisible={() => cmdToggleSegment(seg.lineIndex, seg.segmentIndex)}
          pinned={pinned.lineStyles.includes(seg.style)}
          onTogglePin={() => cmdTogglePinLineStyle(seg.style)}
          deleteArmed={popover.deleteConfirm.armed}
          onDelete={() => popover.deleteConfirm.press(() => cmdDeleteLine(seg.lineIndex))}
          labels={{
            show: t("segment.show.tooltip"),
            hide: t("segment.hide.tooltip"),
            white: t("picker.white"),
            yellow: t("picker.yellow"),
            pin: t("picker.pin"),
            remove: t("line.delete"),
            removeConfirm: t("line.delete.confirm.btn"),
          }}
        />
      )}
    </PopoverRoot>,
    document.body,
  );
};

// In-world popover at an area's centroid (sent on GetScreenPoints under an `area:` key).
// Works like SegmentPopover, but the marker is the area's fill swatch.
const AreaPopover = ({ area, canPaste }: { area: AreaVM; canPaste: boolean }) => {
  const t = useT();
  // Paste takes two presses, like delete. Copy shows a tick for a moment.
  const pasteConfirm = useConfirm();
  const [copied, setCopied] = useState(false);
  useEffect(() => {
    if (!copied) return;
    const id = window.setTimeout(() => setCopied(false), 1200);
    return () => window.clearTimeout(id);
  }, [copied]);
  const pinned = usePinnedStyles();
  const key = areaKey(area.areaIndex);
  const popover = usePopoverHover(
    key,
    () => cmdSetHoveredArea(area.areaIndex),
    () => cmdClearHoveredArea(area.areaIndex),
  );

  return createPortal(
    <PopoverRoot
      ref={(el: HTMLElement | null) => registerSegmentAnchor(key, el)}
      onMouseEnter={popover.onMouseEnter}
      onMouseLeave={popover.onMouseLeave}
    >
      {area.visible ? <AreaStylePreview styleId={area.styleId} size={12} /> : <PopoverMarker $hidden />}
      {popover.showButtons && (
        <QuickPicker
          tiles={areaTiles(t)}
          columns={6}
          tileWidth={66}
          greySwatches
          extra={
            <>
              <Tooltip content={t("area.copy")}>
                <PickerIconBtn
                  onClick={() => {
                    cmdCopyArea(area.areaIndex);
                    setCopied(true);
                  }}
                >
                  {copied ? <Check size={14} color="#7ee0a1" /> : <Copy size={14} />}
                </PickerIconBtn>
              </Tooltip>
              <Tooltip content={pasteConfirm.armed ? t("area.paste.confirm") : t("area.paste")}>
                <PickerIconBtn
                  $dim={!canPaste}
                  style={pasteConfirm.armed ? { background: "rgb(40, 74, 128)", borderColor: T.colorAccentSoft } : undefined}
                  onClick={() => {
                    if (canPaste) pasteConfirm.press(() => cmdPasteArea(area.areaIndex));
                  }}
                >
                  {pasteConfirm.armed ? <Check size={14} color="#ffffff" /> : <Paste size={14} />}
                </PickerIconBtn>
              </Tooltip>
            </>
          }
          value={area.styleId}
          onPick={(s) => cmdSetAreaStyle(area.areaIndex, s)}
          visible={area.visible}
          onToggleVisible={() => cmdToggleAreaVisible(area.areaIndex)}
          pinned={pinned.areaStyles.includes(area.styleId)}
          onTogglePin={() => cmdTogglePinAreaStyle(area.styleId)}
          deleteArmed={popover.deleteConfirm.armed}
          onDelete={() => popover.deleteConfirm.press(() => cmdDeleteArea(area.areaIndex))}
          labels={{
            show: t("area.show.tooltip"),
            hide: t("area.hide.tooltip"),
            white: t("picker.white"),
            yellow: t("picker.yellow"),
            pin: t("picker.pin"),
            remove: t("area.delete"),
            removeConfirm: t("line.delete.confirm.btn"),
          }}
        />
      )}
    </PopoverRoot>,
    document.body,
  );
};

// Hotkey list, collapsed by default so it doesn't take a third of the panel. It starts
// open on the "select a node" card, where the panel is otherwise empty.
const HotkeysFoldout = ({ defaultOpen = false }: { defaultOpen?: boolean }) => {
  const t = useT();
  const [open, setOpen] = useState(defaultOpen);
  return (
    <HintsBox>
      <FoldoutHeader onClick={() => setOpen(!open)}>
        <LineChevron $open={open}>
          <ChevronRight size={10} />
        </LineChevron>
        <span>{t("hotkeys.title")}</span>
      </FoldoutHeader>
      {open && (
        <>
          <HintRow><HintKey>Ctrl+M</HintKey><span>{t("hotkeys.toggle")}</span></HintRow>
          <HintRow><HintKey>Y</HintKey><span>{t("hotkeys.cycleLine")}</span></HintRow>
          <HintRow><HintKey>A</HintKey><span>{t("hotkeys.areaMode")}</span></HintRow>
          <HintRow><HintKey>U</HintKey><span>{t("hotkeys.cycleArea")}</span></HintRow>
          <HintRow><HintKey>{t("hotkeys.rmb")}</HintKey><span>{t("hotkeys.rmb.desc")}</span></HintRow>
          <HintRow><HintKey>{t("hotkeys.esc")}</HintKey><span>{t("hotkeys.esc.desc")}</span></HintRow>
        </>
      )}
    </HintsBox>
  );
};

// Title, undo / redo and close button, the same on both panel states. Undo and redo only
// send the command: the Ctrl+Z / Ctrl+Y keys are handled in C#. A button with nothing to act
// on is dimmed and ignores clicks, but keeps its tooltip.
const PanelHeader = ({ canUndo, canRedo }: { canUndo: boolean; canRedo: boolean }) => {
  const t = useT();
  return (
    <PanelHeaderRow>
      <PanelTitle>
        <span>{t("panel.appTitle")}</span>
      </PanelTitle>
      <Tooltip content={t("panel.undo.tooltip")}>
        <CloseBtn $disabled={!canUndo} onClick={() => { if (canUndo) cmdUndo(); }}>
          <Undo size={12} />
        </CloseBtn>
      </Tooltip>
      <Tooltip content={t("panel.redo.tooltip")}>
        <CloseBtn $disabled={!canRedo} onClick={() => { if (canRedo) cmdRedo(); }}>
          <Redo size={12} />
        </CloseBtn>
      </Tooltip>
      <Tooltip content={t("panel.close.tooltip")}>
        <CloseBtn onClick={() => cmdActivateTool()}>
          <Cross size={10} />
        </CloseBtn>
      </Tooltip>
    </PanelHeaderRow>
  );
};

// The next step for the user in the current tool state.
const toolStatus = (t: ReturnType<typeof useT>, state: { toolState: number; areaVertexCount: number }): string => {
  if (state.toolState === TOOL_STATE.AreaSelecting) {
    return t("status.area", { n: state.areaVertexCount });
  }
  if (state.toolState === TOOL_STATE.SourceSelected) {
    return t("status.line.second");
  }
  return t("status.line.first");
};

type PanelTab = "lines" | "areas";

const TownRoadLanePanelInner = () => {
  const state = useToolState();
  const t = useT();
  const pinned = usePinnedStyles();
  // Lines / Areas tab. It follows the tool mode (see below) but is its own state, so the
  // Areas list stays readable while the tool is drawing lines.
  const [tab, setTab] = useState<PanelTab>(
    state.toolState === TOOL_STATE.AreaSelecting ? "areas" : "lines",
  );
  // Expanded line row, -1 for none.
  const [expandedLine, setExpandedLine] = useState<number>(-1);
  // Expanded area row, independent of expandedLine.
  const [expandedArea, setExpandedArea] = useState<number>(-1);
  // Line armed for deletion by the Delete key; a second press in time deletes it.
  // DeleteLineButton shows its confirm row while this matches its line.
  const keyDelete = useKeyedConfirm<number>();
  // Folded lists keep only the header (with count) and the row that is expanded or hovered
  // in the world, so a busy junction doesn't turn the panel into a wall. Kept across node
  // switches on purpose.
  const [linesFolded, setLinesFolded] = useState(false);
  const [areasFolded, setAreasFolded] = useState(false);

  // The expanded rows react to changes pushed by C#. They are adjusted while rendering, on
  // the render that first sees the change, instead of in effects that would commit a frame
  // with the stale row first. The seen values start out null so the first render applies
  // them too.
  const lineListKey = `${state.selectedNodeIndex}:${state.lines.length}`;
  const areaListKey = `${state.selectedNodeIndex}:${state.areas.length}`;
  const [seenLineListKey, setSeenLineListKey] = useState<string | null>(null);
  const [seenAreaListKey, setSeenAreaListKey] = useState<string | null>(null);
  const [seenClickTick, setSeenClickTick] = useState<number | null>(null);

  // The tab follows the tool mode whichever way it changed (tab click, A hotkey, Esc, RMB):
  // entering area mode shows Areas, leaving it shows Lines. The exception is leaving because
  // an area was just closed (the list grew in the same push): the tab stays on Areas so the
  // new area is in view. Adjusted while rendering, like the expanded rows below.
  const inAreaMode = state.toolState === TOOL_STATE.AreaSelecting;
  const [seenAreaMode, setSeenAreaMode] = useState(inAreaMode);
  const [seenAreaCount, setSeenAreaCount] = useState(state.areas.length);
  if (inAreaMode !== seenAreaMode || state.areas.length !== seenAreaCount) {
    if (inAreaMode !== seenAreaMode) {
      setSeenAreaMode(inAreaMode);
      const areaAdded = state.areas.length > seenAreaCount;
      const nextTab: PanelTab = inAreaMode || areaAdded ? "areas" : "lines";
      if (nextTab !== tab) setTab(nextTab);
    }
    if (state.areas.length !== seenAreaCount) setSeenAreaCount(state.areas.length);
  }

  if (lineListKey !== seenLineListKey || state.lastClickedTick !== seenClickTick) {
    let next = expandedLine;
    // Another node or line count: a node with a single line opens with that line expanded,
    // and a row past the end of the list is dropped.
    if (lineListKey !== seenLineListKey) {
      setSeenLineListKey(lineListKey);
      if (state.lines.length === 1) next = 0;
      else if (next >= state.lines.length) next = -1;
    }
    // A click on a line in the world expands its row, a click that hit no line collapses.
    // The tick changes on every click, so clicking the same line again still counts.
    if (state.lastClickedTick !== seenClickTick) {
      setSeenClickTick(state.lastClickedTick);
      if (state.lastClickedLine >= 0 && state.lastClickedLine < state.lines.length) {
        next = state.lastClickedLine;
        // The expanded row has to be in view, so a line clicked in the world while the
        // Areas list is showing brings the Lines tab back.
        if (seenClickTick !== null && !inAreaMode && tab !== "lines") setTab("lines");
      } else if (state.lastClickedTick > 0 && state.lastClickedLine === -1) {
        next = -1;
      }
    }
    if (next !== expandedLine) setExpandedLine(next);
  }

  // Drop the expanded area row when the list shrinks below it.
  if (areaListKey !== seenAreaListKey) {
    setSeenAreaListKey(areaListKey);
    if (expandedArea >= state.areas.length) setExpandedArea(-1);
  }

  // Panel shortcuts while a node is selected. Keys typed into text fields and combos with
  // Ctrl/Meta/Alt are left alone; those belong to the input or the game. They all act on
  // the line list, so they are off while the Areas tab hides it (a Delete press must not
  // arm a line the user can't see).
  useEffect(() => {
    if (!state.isActive || state.selectedNodeIndex < 0 || tab !== "lines") return;

    const handler = (e: KeyboardEvent) => {
      if (e.ctrlKey || e.metaKey || e.altKey) return;
      const tag = (e.target as HTMLElement | null)?.tagName?.toUpperCase();
      if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT") return;

      const lineCount = state.lines.length;

      // Tab / Shift+Tab: cycle the expanded line.
      if (e.key === "Tab" && lineCount > 0) {
        e.preventDefault();
        const cur = expandedLine < 0 ? -1 : expandedLine;
        const step = e.shiftKey ? -1 : 1;
        const next = ((cur + step) % lineCount + lineCount) % lineCount;
        setExpandedLine(next);
        keyDelete.disarm();
        return;
      }

      // Esc: cancel a pending delete first, then collapse.
      if (e.key === "Escape") {
        if (keyDelete.armed !== null) {
          keyDelete.disarm();
        } else if (expandedLine >= 0) {
          setExpandedLine(-1);
        }
        return;
      }

      // Enter: expand the first line when nothing is expanded.
      if (e.key === "Enter") {
        if (expandedLine < 0 && lineCount > 0) setExpandedLine(0);
        return;
      }

      // Delete: the first press arms, the second deletes, as with the button.
      if (e.key === "Delete" && expandedLine >= 0) {
        keyDelete.press(expandedLine, () => cmdDeleteLine(expandedLine));
        return;
      }

      // 1..5: pick one of the first five dropdown styles for the expanded line.
      if (expandedLine >= 0 && /^[1-5]$/.test(e.key)) {
        const idx = parseInt(e.key, 10) - 1;
        if (idx >= 0 && idx < STYLE_VALUES.length) {
          cmdSetLineStyle(expandedLine, STYLE_VALUES[idx]);
        }
        return;
      }
    };

    document.addEventListener("keydown", handler);
    return () => document.removeEventListener("keydown", handler);
  }, [state.isActive, state.selectedNodeIndex, state.lines.length, expandedLine, keyDelete, tab]);

  if (!state.isActive) return null;

  // Optional in the view model until the C# undo stack ships.
  const canUndo = !!state.canUndo;
  const canRedo = !!state.canRedo;

  // No node selected yet: a short "how to start" card, so activating the tool gives
  // visible feedback before the first node click.
  if (state.selectedNodeIndex < 0) {
    return (
      <Panel>
        <PanelHeader canUndo={canUndo} canRedo={canRedo} />
        <StatusRow>
          <StatusDot />
          <span>{t("panel.hint.selectNode")}</span>
        </StatusRow>
        <HotkeysFoldout defaultOpen />
      </Panel>
    );
  }

  const popoverLine =
    expandedLine >= 0 && expandedLine < state.lines.length ? state.lines[expandedLine] : null;
  const popoverArea = state.areas.find((a) => a.areaIndex === expandedArea) ?? null;

  const lineStyleOptions = makeLineStyleOptions(t, pinned.lineStyles);
  const areaStyleOptions = makeAreaStyleOptions(t, pinned.areaStyles);

  // A tab click switches the tab and the tool mode together, the same command the A hotkey
  // sends. The tab is set here rather than left to follow the mode: if C# refuses area mode,
  // Areas still opens as a plain list with a "draw" button.
  const selectTab = (next: PanelTab) => {
    setTab(next);
    if ((next === "areas") !== inAreaMode) cmdToggleAreaMode();
  };

  return (
    <>
      <PanelDock>
        <SideTabs>
          <Tooltip content={t("mode.lines.tooltip")}>
            <SideTab $active={tab === "lines"} onClick={() => selectTab("lines")}>
              <LineMark size={18} color={tab === "lines" ? T.colorIcon : T.colorIconMuted} />
              <span>{t("section.lines")}</span>
              <SideTabCount $active={tab === "lines"}>{state.lines.length}</SideTabCount>
            </SideTab>
          </Tooltip>
          <Tooltip content={t("mode.area.tooltip")}>
            <SideTab $active={tab === "areas"} onClick={() => selectTab("areas")}>
              <AreaMark size={18} color={tab === "areas" ? T.colorIcon : T.colorIconMuted} />
              <span>{t("section.areas")}</span>
              <SideTabCount $active={tab === "areas"}>{state.areas.length}</SideTabCount>
            </SideTab>
          </Tooltip>
          {(state.lines.length > 0 || state.areas.length > 0 || state.vanillaHidden) && <ResetNodeSquare />}
        </SideTabs>
      <Panel $fixedHeader $docked>
        <PanelStickyChrome>
          <PanelHeader canUndo={canUndo} canRedo={canRedo} />
          <StatusRow>
            <StatusDot />
            <span>{toolStatus(t, state)}</span>
          </StatusRow>

          {tab === "areas" ? (
            <>
              <FieldRow>
                <Tooltip content={t("next.areaStyle.tooltip")}>
                  <FieldLabel>{t("next.areaStyle")}</FieldLabel>
                </Tooltip>
                <Dropdown
                  value={state.currentAreaStyle}
                  options={areaStyleOptions}
                  onChange={(s) => cmdSetCurrentAreaStyle(s)}
                  onTogglePin={cmdTogglePinAreaStyle}
                />
              </FieldRow>
              {inAreaMode ? (
                <DraftBox>
                  <DraftHint>{t("area.draft.hint.add")}</DraftHint>
                  <DraftHint>{t("area.draft.hint.undo")}</DraftHint>
                  <DraftHint>{t("area.draft.hint.close")}</DraftHint>
                  <Btn $full onClick={() => cmdToggleAreaMode()}>
                    <span>{t("area.draft.cancel")}</span>
                  </Btn>
                </DraftBox>
              ) : (
                // Areas shown as a list while the tool draws lines (an area was just closed,
                // or area mode was left with Esc / RMB): one click goes back to drawing.
                <Tooltip content={t("mode.area.tooltip")}>
                  <Btn $full onClick={() => cmdToggleAreaMode()}>
                    <AreaMark size={12} />
                    <span>{t("area.draft.start")}</span>
                  </Btn>
                </Tooltip>
              )}
            </>
          ) : (
            <FieldRow>
              <Tooltip content={t("next.lineStyle.tooltip")}>
                <FieldLabel>{t("next.lineStyle")}</FieldLabel>
              </Tooltip>
              <Dropdown
                value={state.currentStyle as StyleValue}
                options={lineStyleOptions}
                onChange={(s) => cmdSetCurrentStyle(s)}
                onTogglePin={cmdTogglePinLineStyle}
              />
            </FieldRow>
          )}
        </PanelStickyChrome>

        <PanelScroll>
        {tab === "lines" && state.lines.length === 0 && (
          <PanelHint>{t("list.lines.empty")}</PanelHint>
        )}
        {tab === "areas" && state.areas.length === 0 && (
          <PanelHint>{t("list.areas.empty")}</PanelHint>
        )}

        {tab === "lines" && state.lines.length > 0 && (
          <>
            <FoldoutHeader onClick={() => setLinesFolded(!linesFolded)}>
              <LineChevron $open={!linesFolded}>
                <ChevronRight size={10} />
              </LineChevron>
              <span>{`${t("section.lines")} · ${state.lines.length}`}</span>
            </FoldoutHeader>
            <PanelList>
              {state.lines.map((line) => {
                if (
                  linesFolded &&
                  expandedLine !== line.lineIndex &&
                  state.hoveredLineInGame !== line.lineIndex
                )
                  return null;
                return (
                  <LineRow
                    key={line.lineIndex}
                    line={line}
                    isExpanded={expandedLine === line.lineIndex}
                    isGameHovered={state.hoveredLineInGame === line.lineIndex}
                    isPendingDelete={keyDelete.armed === line.lineIndex}
                    onToggleExpand={() =>
                      setExpandedLine(expandedLine === line.lineIndex ? -1 : line.lineIndex)
                    }
                    onCancelPendingDelete={keyDelete.disarm}
                  />
                );
              })}
            </PanelList>
          </>
        )}

        {tab === "areas" && state.areas.length > 0 && (
          <>
            <FoldoutHeader onClick={() => setAreasFolded(!areasFolded)}>
              <LineChevron $open={!areasFolded}>
                <ChevronRight size={10} />
              </LineChevron>
              <span>{`${t("section.areas")} · ${state.areas.length}`}</span>
            </FoldoutHeader>
            <PanelList>
              {state.areas.map((area) => {
                if (
                  areasFolded &&
                  expandedArea !== area.areaIndex &&
                  state.hoveredAreaInGame !== area.areaIndex
                )
                  return null;
                return (
                  <AreaRow
                    key={area.areaIndex}
                    area={area}
                    isExpanded={expandedArea === area.areaIndex}
                    isGameHovered={state.hoveredAreaInGame === area.areaIndex}
                    canPaste={!!state.hasAreaClipboard}
                    areaStyleOptions={areaStyleOptions}
                    onToggleExpand={() =>
                      setExpandedArea(expandedArea === area.areaIndex ? -1 : area.areaIndex)
                    }
                  />
                );
              })}
            </PanelList>
          </>
        )}

        {/* Node settings sit at the bottom: the vanilla toggle is a setting, not an action,
            and the full reset is rare and destructive. */}
        <SectionTitle>{t("section.node")}</SectionTitle>
        <ToggleRow>
          <FieldLabel>{t("node.vanilla.label")}</FieldLabel>
          <Tooltip content={t("vanilla.tooltip")}>
            <IconToggleBtn
              $active={state.vanillaHidden}
              onClick={cmdToggleVanillaMarkings}
            >
              {state.vanillaHidden ? <EyeOff size={14} /> : <Eye size={14} />}
            </IconToggleBtn>
          </Tooltip>
        </ToggleRow>
        <NodeIdText>{t("panel.title", { n: state.selectedNodeIndex })}</NodeIdText>

        <HotkeysFoldout />
        </PanelScroll>
      </Panel>
      </PanelDock>
      {!inAreaMode && popoverLine?.segments.map((seg) => (
        <SegmentPopover
          key={`pop-${seg.lineIndex}-${seg.segmentIndex}`}
          seg={seg}
        />
      ))}
      {!inAreaMode && popoverArea && (
        <AreaPopover key={`pop-area-${popoverArea.areaIndex}`} area={popoverArea} canPaste={!!state.hasAreaClipboard} />
      )}
    </>
  );
};

const LineRow = ({
  line,
  isExpanded,
  isGameHovered,
  isPendingDelete,
  onToggleExpand,
  onCancelPendingDelete,
}: {
  line: LineVM;
  isExpanded: boolean;
  isGameHovered: boolean;
  isPendingDelete: boolean;
  onToggleExpand: () => void;
  onCancelPendingDelete: () => void;
}) => {
  const t = useT();
  const visibleCount = line.segments.filter((s) => s.visible).length;
  return (
    <LineRowOuter
      $expanded={isExpanded}
      $gameHovered={isGameHovered}
      onMouseEnter={() => cmdSetHoveredLine(line.lineIndex)}
      onMouseLeave={() => cmdSetHoveredLine(-1)}
    >
      <LineHeader onClick={onToggleExpand}>
        <LineChevron $open={isExpanded}>
          <ChevronRight size={10} />
        </LineChevron>
        {/* 1-based for humans; commands keep the raw index. */}
        <LineTitle>{t("line.title", { n: line.lineIndex + 1 })}</LineTitle>
        <Tooltip content={styleLabel(t, line.style)}>
          <SwatchWrap>
            <LineStylePreview style={line.style} width={28} height={8} />
            {isG87LineStyle(line.style) && <G87Mark>G87</G87Mark>}
          </SwatchWrap>
        </Tooltip>
        <LineSegCount>
          {t("line.segCount", { visible: visibleCount, total: line.segments.length })}
        </LineSegCount>
      </LineHeader>
      <LineBody $open={isExpanded}>
        <StyleSelector line={line} />
        <CurvatureInput line={line} />
        {line.segments.map((seg) => (
          <SegmentRowComponent key={`${seg.lineIndex}-${seg.segmentIndex}`} seg={seg} />
        ))}
        <DeleteLineButton
          lineIndex={line.lineIndex}
          keyboardConfirming={isPendingDelete}
          onKeyboardCancel={onCancelPendingDelete}
        />
      </LineBody>
    </LineRowOuter>
  );
};

// Same layout as LineRow. The body has the fill style, a visibility toggle and a two-step
// delete.
const AreaRow = ({
  area,
  isExpanded,
  isGameHovered,
  areaStyleOptions,
  canPaste,
  onToggleExpand,
}: {
  area: AreaVM;
  canPaste: boolean;
  isExpanded: boolean;
  isGameHovered: boolean;
  areaStyleOptions: DropdownOption<number>[];
  onToggleExpand: () => void;
}) => {
  const t = useT();
  const deleteConfirm = useConfirm();
  const pasteConfirm = useConfirm();

  return (
    <LineRowOuter
      $expanded={isExpanded}
      $gameHovered={isGameHovered}
      onMouseEnter={() => cmdSetHoveredArea(area.areaIndex)}
      onMouseLeave={() => cmdClearHoveredArea(area.areaIndex)}
    >
      <LineHeader onClick={onToggleExpand}>
        <LineChevron $open={isExpanded}>
          <ChevronRight size={10} />
        </LineChevron>
        {/* 1-based for humans; commands keep the raw index. */}
        <LineTitle>{t("area.title", { n: area.areaIndex + 1 })}</LineTitle>
        <Tooltip content={areaStyleLabel(t, area.styleId)}>
          <SwatchWrap>
            <AreaStylePreview styleId={area.styleId} size={12} />
          </SwatchWrap>
        </Tooltip>
        <LineSegCount>
          {area.pieceCount > 1
            ? t("area.pieces", { visible: area.visiblePieces, total: area.pieceCount })
            : t("area.meta.vertices", { n: area.vertexCount })}
        </LineSegCount>
      </LineHeader>
      <LineBody $open={isExpanded}>
        <FieldRow style={{ marginTop: 0 }}>
          <FieldLabel>{t("area.style")}</FieldLabel>
          <Dropdown
            value={area.styleId}
            options={areaStyleOptions}
            onChange={(s) => cmdSetAreaStyle(area.areaIndex, s)}
            onTogglePin={cmdTogglePinAreaStyle}
          />
        </FieldRow>
        <PatternInputs area={area} />
        <Tooltip content={area.visible ? t("area.hide.tooltip") : t("area.show.tooltip")}>
          <Btn $full onClick={() => cmdToggleAreaVisible(area.areaIndex)}>
            {area.visible ? <Eye size={12} /> : <EyeOff size={12} />}
            <span>{area.visible ? t("area.hide.tooltip") : t("area.show.tooltip")}</span>
          </Btn>
        </Tooltip>
        {/* Copy keeps this area's fill and settings; Paste gives the copied ones to this area.
            Paste overwrites, so it takes a second click, like Delete below. */}
        {!pasteConfirm.armed ? (
          <Tooltip content={t("area.paste.tooltip")}>
            {/* Full width, like the Cancel / Paste row that replaces it, so the two buttons
                keep their size and place when Paste is clicked. The Tooltip's wrapper would
                otherwise shrink the row to its content. */}
            <ConfirmRow style={{ width: "100%" }}>
              <Btn onClick={() => cmdCopyArea(area.areaIndex)}>
                <Copy size={12} />
                <span>{t("area.copy")}</span>
              </Btn>
              <Btn
                style={canPaste ? undefined : { opacity: 0.45, cursor: "default" }}
                onClick={() => { if (canPaste) pasteConfirm.arm(); }}
              >
                <Paste size={12} />
                <span>{t("area.paste")}</span>
              </Btn>
            </ConfirmRow>
          </Tooltip>
        ) : (
          <ConfirmRow>
            <Btn onClick={pasteConfirm.disarm}>
              <span>{t("line.delete.cancel")}</span>
            </Btn>
            <PasteConfirmBtn onClick={() => pasteConfirm.confirm(() => cmdPasteArea(area.areaIndex))}>
              <Check size={12} color="#ffffff" />
              <span>{t("area.paste.confirm")}</span>
            </PasteConfirmBtn>
          </ConfirmRow>
        )}
        {!deleteConfirm.armed ? (
          <Btn $danger $full onClick={deleteConfirm.arm}>
            <Trash size={12} color={T.colorDanger} />
            <span>{t("area.delete")}</span>
          </Btn>
        ) : (
          <ConfirmDeleteRow
            onCancel={deleteConfirm.disarm}
            onConfirm={() => deleteConfirm.confirm(() => cmdDeleteArea(area.areaIndex))}
          />
        )}
      </LineBody>
    </LineRowOuter>
  );
};

// Removes every line and area on the node and the vanilla-hide override. Node-wide and
// destructive, so it needs the same two-step confirm as deletes.
const ResetNodeSquare = () => {
  const t = useT();
  const resetConfirm = useConfirm();

  // First click arms it (bright red, asks), the second resets; it goes back by itself after
  // CONFIRM_TIMEOUT_MS or when the pointer leaves.
  if (!resetConfirm.armed) {
    return (
      <Tooltip content={t("node.reset.tooltip")}>
        <SideTab $tone="danger" onClick={resetConfirm.arm}>
          <Trash size={18} color="#ff6a55" />
          <span>{t("node.reset.short")}</span>
        </SideTab>
      </Tooltip>
    );
  }
  return (
    <SideTab
      $tone="confirm"
      onClick={() => resetConfirm.confirm(cmdResetNode)}
      onMouseLeave={resetConfirm.disarm}
    >
      <Trash size={18} color="#ffffff" />
      <span>{t("node.reset.confirm")}</span>
      <SideTabAsk>{t("node.reset.ask")}</SideTabAsk>
    </SideTab>
  );
};

// Second step of a panel delete: the first click swaps the button for this row, which goes
// back after CONFIRM_TIMEOUT_MS. Inline rather than a modal, because overlay positioning in
// cohtml is fragile and the item stays visible above while confirming.
const ConfirmDeleteRow = ({ onCancel, onConfirm }: { onCancel: () => void; onConfirm: () => void }) => {
  const t = useT();
  return (
    <ConfirmRow>
      <Btn onClick={onCancel}>
        <span>{t("line.delete.cancel")}</span>
      </Btn>
      <Btn $danger onClick={onConfirm}>
        <Trash size={12} color={T.colorDanger} />
        <span>{t("line.delete.confirm.btn")}</span>
      </Btn>
    </ConfirmRow>
  );
};

const DeleteLineButton = ({
  lineIndex,
  keyboardConfirming,
  onKeyboardCancel,
}: {
  lineIndex: number;
  keyboardConfirming: boolean;
  onKeyboardCancel: () => void;
}) => {
  const t = useT();
  // Armed either by a click here or by the Delete key through keyboardConfirming. Only the
  // click arm lives here; the parent owns and times out the keyboard one.
  const clickConfirm = useConfirm();

  // Clears both arms. After a delete the next line takes over this row's index, and must
  // not inherit the armed state.
  const disarm = () => {
    clickConfirm.disarm();
    if (keyboardConfirming) onKeyboardCancel();
  };

  if (!clickConfirm.armed && !keyboardConfirming) {
    return (
      <Btn $danger $full onClick={clickConfirm.arm}>
        <Trash size={12} color={T.colorDanger} />
        <span>{t("line.delete")}</span>
      </Btn>
    );
  }

  return (
    <ConfirmDeleteRow
      onCancel={disarm}
      onConfirm={() => {
        disarm();
        cmdDeleteLine(lineIndex);
      }}
    />
  );
};

// Bar thickness, gap and angle of a patterned fill (stripes, junction box, chevrons). Plain
// fills have nothing to set, so nothing is shown for them. Same text-field-and-steppers
// control as the line curvature, for the same reason: no range sliders in cohtml.
const PATTERN_FIELDS = [
  { key: "thicknessCm", label: "area.pattern.thickness", tip: "area.pattern.thickness.tooltip", unit: "cm", min: 5, max: 300, step: 5 },
  { key: "spacingCm", label: "area.pattern.spacing", tip: "area.pattern.spacing.tooltip", unit: "cm", min: 5, max: 500, step: 5 },
  { key: "angleDeg", label: "area.pattern.angle", tip: "area.pattern.angle.tooltip", unit: "°", min: 1, step: 5 },
  { key: "opacityPct", label: "area.pattern.opacity", tip: "area.pattern.opacity.tooltip", unit: "%", min: 20, max: 100, step: 20 },
  // Wraps round instead of stopping at the ends.
  { key: "rotationDeg", label: "area.pattern.rotation", tip: "area.pattern.rotation.tooltip", unit: "°", min: 0, max: 359, step: 15 },
] as const;

const PatternInputs = ({ area }: { area: AreaVM }) => {
  const t = useT();
  const [draft, setDraft] = useState<{ key: string; text: string } | null>(null);
  // The field the mouse wheel changes: armed by a click in its row, disarmed when the
  // pointer leaves the row, so scrolling the list never changes a value by accident.
  const [armed, setArmed] = useState<string | null>(null);
  if (!area.patternKind) return null;

  const send = (key: (typeof PATTERN_FIELDS)[number]["key"], value: number) => {
    if (value === area[key]) return;
    if (key === "rotationDeg") {
      cmdSetAreaRotation(area.areaIndex, ((value % 360) + 360) % 360);
      return;
    }
    if (key === "opacityPct") {
      // Paint exists in 20% steps only.
      cmdSetAreaOpacity(area.areaIndex, Math.round(value / 20) * 20);
      return;
    }
    cmdSetAreaPattern(area.areaIndex, key, value);
  };

  return (
    <>
      {PATTERN_FIELDS.map((f) => {
        const current = area[f.key];
        const max = f.key === "angleDeg" ? area.maxAngleDeg : f.max;
        const clamp = (v: number) => (f.key === "rotationDeg" ? v : Math.max(f.min, Math.min(max, v)));
        const commit = () => {
          if (!draft || draft.key !== f.key) return;
          const v = parseInt(draft.text, 10);
          if (!isNaN(v)) send(f.key, clamp(v));
          setDraft(null);
        };
        const step = (dir: 1 | -1, e: ReactMouseEvent<HTMLButtonElement>) => {
          setDraft(null);
          send(f.key, clamp(current + dir * (e.shiftKey ? f.step * 4 : e.ctrlKey ? 1 : f.step)));
        };
        return (
          <CurvRow
            key={f.key}
            onMouseDown={() => setArmed(f.key)}
            onMouseLeave={() => setArmed(null)}
            onWheel={(e: ReactWheelEvent<HTMLDivElement>) => {
              if (armed !== f.key || e.deltaY === 0) return;
              e.stopPropagation();
              e.preventDefault();
              setDraft(null);
              const dir = e.deltaY < 0 ? 1 : -1;
              send(f.key, clamp(current + dir * (e.shiftKey ? f.step * 4 : e.ctrlKey ? 1 : f.step)));
            }}
          >
            <Tooltip content={t(f.tip)}>
              <CurvLabel>{t(f.label)}</CurvLabel>
            </Tooltip>
            <CurvStepBtn onClick={(e: ReactMouseEvent<HTMLButtonElement>) => step(-1, e)}>−</CurvStepBtn>
            <CurvInput
              type="text"
              value={draft && draft.key === f.key ? draft.text : String(current)}
              onChange={(e: ChangeEvent<HTMLInputElement>) =>
                setDraft({ key: f.key, text: e.target.value.replace(/[^0-9]/g, "").slice(0, 3) })
              }
              onBlur={commit}
              onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
                if (e.key === "Enter") commit();
              }}
            />
            <CurvStepBtn onClick={(e: ReactMouseEvent<HTMLButtonElement>) => step(1, e)}>+</CurvStepBtn>
            <CurvUnit>{f.unit}</CurvUnit>
          </CurvRow>
        );
      })}
      {area.patternCustom && (
        <Btn $full onClick={() => cmdResetAreaPattern(area.areaIndex)}>
          <Cycle size={12} />
          <span>{t("area.pattern.reset")}</span>
        </Btn>
      )}
    </>
  );
};

// Curvature in percent of the C# pull factor range 0..0.8 (50% is the default 0.4 arc).
// A text field, since range sliders don't work in cohtml: digits only, committed on Enter
// or blur and clamped to 0..100. While the user types, the draft owns the field; otherwise
// it shows the C# value.
const CURV_DEFAULT = 50;

const CurvatureInput = ({ line }: { line: LineVM }) => {
  const t = useT();
  const [draft, setDraft] = useState<string | null>(null);
  // Mouse wheel changes the value after a click in the row, until the pointer leaves it.
  const [armed, setArmed] = useState(false);

  const commit = () => {
    if (draft === null) return;
    const v = parseInt(draft, 10);
    if (!isNaN(v)) {
      cmdSetLineCurvature(line.lineIndex, Math.max(0, Math.min(100, v)));
    }
    setDraft(null);
  };

  // −/+: ±1, Shift ±10, Ctrl ±5. Steps from an uncommitted draft when there is one, since
  // that is what the user sees.
  const step = (dir: 1 | -1, e: ReactMouseEvent<HTMLButtonElement>) => {
    const mag = e.shiftKey ? 10 : e.ctrlKey ? 5 : 1;
    const parsed = draft !== null ? parseInt(draft, 10) : NaN;
    const base = !isNaN(parsed) ? parsed : line.curv;
    setDraft(null);
    cmdSetLineCurvature(line.lineIndex, Math.max(0, Math.min(100, base + dir * mag)));
  };

  return (
    <CurvRow
      onMouseDown={() => setArmed(true)}
      onMouseLeave={() => setArmed(false)}
      onWheel={(e: ReactWheelEvent<HTMLDivElement>) => {
        if (!armed || e.deltaY === 0) return;
        e.stopPropagation();
        e.preventDefault();
        setDraft(null);
        const mag = e.shiftKey ? 10 : e.ctrlKey ? 5 : 1;
        cmdSetLineCurvature(line.lineIndex, Math.max(0, Math.min(100, line.curv + (e.deltaY < 0 ? mag : -mag))));
      }}
    >
      <Tooltip content={t("line.curvature.tooltip")}>
        <CurvLabel>{t("line.curvature")}</CurvLabel>
      </Tooltip>
      <Tooltip content={t("line.curvature.step")}>
        <CurvStepBtn onClick={(e: ReactMouseEvent<HTMLButtonElement>) => step(-1, e)}>−</CurvStepBtn>
      </Tooltip>
      <CurvInput
        type="text"
        value={draft ?? String(line.curv)}
        onChange={(e: ChangeEvent<HTMLInputElement>) =>
          setDraft(e.target.value.replace(/[^0-9]/g, "").slice(0, 3))
        }
        onBlur={commit}
        onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
          if (e.key === "Enter") commit();
        }}
      />
      <Tooltip content={t("line.curvature.step")}>
        <CurvStepBtn onClick={(e: ReactMouseEvent<HTMLButtonElement>) => step(1, e)}>+</CurvStepBtn>
      </Tooltip>
      <CurvUnit>%</CurvUnit>
      {line.curv !== CURV_DEFAULT && (
        <Tooltip content={t("line.curvature.reset")}>
          <CurvResetBtn
            onClick={() => cmdSetLineCurvature(line.lineIndex, CURV_DEFAULT)}
          >
            <Cycle size={12} />
          </CurvResetBtn>
        </Tooltip>
      )}
    </CurvRow>
  );
};

// Options are rebuilt on each render so they follow locale changes.
const StyleSelector = ({ line }: { line: LineVM }) => {
  const t = useT();
  const pinned = usePinnedStyles();
  return (
    <StyleRow>
      <Dropdown
        value={line.style as StyleValue}
        options={makeLineStyleOptions(t, pinned.lineStyles)}
        onChange={(s) => cmdSetLineStyle(line.lineIndex, s)}
        onTogglePin={cmdTogglePinLineStyle}
      />
    </StyleRow>
  );
};

const SegmentRowComponent = ({ seg }: { seg: SegmentVM }) => {
  const t = useT();
  return (
    <SegmentRow
      $hidden={!seg.visible}
      onClick={() => cmdToggleSegment(seg.lineIndex, seg.segmentIndex)}
    >
      {/* 1-based for humans; commands keep the raw index. */}
      <SegmentInfo>{t("segment.label", { n: seg.segmentIndex + 1 })}</SegmentInfo>
      <SegmentLen>{t("segment.length", { m: seg.lengthM.toFixed(1) })}</SegmentLen>
      <SegmentIndicator>
        {seg.visible ? <Eye size={12} /> : <EyeOff size={12} />}
      </SegmentIndicator>
    </SegmentRow>
  );
};
