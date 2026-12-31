// React's KeyboardEvent is aliased so the bare name stays the DOM type, which the
// document-level hotkey handler below uses.
import { ChangeEvent, Component, ErrorInfo, KeyboardEvent as ReactKeyboardEvent, MouseEvent as ReactMouseEvent, ReactNode, WheelEvent as ReactWheelEvent, useEffect, useState } from "react";
import { createPortal } from "react-dom";
import { useValue } from "cs2/api";
import { game } from "cs2/bindings";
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
  cmdResetNode,
  cmdUndo,
  cmdAutoMark,
  cmdSetAutoLevel,
  cmdRemoveAutoMarking,
  cmdToggleAutoUpdates,
  AUTO_LEVELS,
  AutoLevel,
  ToolStateVM,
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
import { registerSegmentAnchor, setAnchorExpanded, segKey, areaKey, NODE_KEY } from "../hooks/positionRegistry";
import { useConfirm, useKeyedConfirm, Confirm } from "../hooks/useConfirm";
import { ChevronRight, Cross, Eye, EyeOff, Trash, Cycle, Undo, Redo, LineMark, AreaMark, AutoMark, Check, Wand } from "../components/icons";
import { LineStylePreview, AreaStylePreview, isG87LineStyle } from "../components/stylePreviews";
import { AutoLevelPreview } from "../components/AutoLevelPreview";
import { Dropdown, DropdownOption } from "../components/Dropdown";
import { TooltipProvider, Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { tokens as T } from "../styles/tokens";
import {
  Panel,
  PanelStickyChrome,
  PanelScroll,
  PanelTitle,
  PanelHeaderRow,
  CloseBtn,
  StatusRow,
  StatusDot,
  AutoButtonRoot,
  AutoButton,
  AutoLevelsWrap,
  AutoLevelsBar,
  AutoLevelsTop,
  AutoLevelsTitle,
  AutoLevelsActions,
  AutoLevelsTiles,
  AutoActionBtn,
  AutoLevelTile,
  AutoLevelTileLabel,
  AutoLevelRow,
  AutoLevelNumber,
  AutoLevelText,
  ToggleRow,
  IconToggleBtn,
  FoldoutHeader,
  NodeIdText,
  PanelHint,
  PanelList,
  PanelDock,
  SideTabs,
  SideTab,
  SideTabStripes,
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
  PopoverBtn,
  PopoverMarker,
  PopoverDropdownWrap,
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
// Keys 1..5 pick the first five, so new styles go after them.
const STYLE_VALUES = [0, 1, 5, 8, 4, 14, 10, 11, 15, 13, 12, 2, 3, 6, 7, 9] as const;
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
  14: "style.dashedShort",
  15: "style.yellowDashedShort",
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

// Mounted into GameTopRight by moduleRegistry.
export const TownRoadLanePanel = () => (
  <PanelErrorBoundary>
    <TooltipProvider>
      <TownRoadLanePanelInner />
    </TooltipProvider>
  </PanelErrorBoundary>
);

// Hover expansion shared by the in-world popovers. Collapsed, a popover is a small marker so
// a line with many segments doesn't fill the view with buttons; hovering shows its buttons.
// `hover` and `unhover` drive the in-world highlight.
const usePopoverHover = (anchorKey: string, hover: () => void, unhover: () => void) => {
  const [expanded, setExpanded] = useState(false);
  // The style menu is portalled to document.body, so while it is open the cursor is outside
  // PopoverRoot. Collapsing then would unmount the dropdown mid-pick.
  const [styleOpen, setStyleOpen] = useState(false);
  const deleteConfirm = useConfirm();
  const showButtons = expanded || styleOpen;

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
      // Moving into the portalled style menu also leaves the root. Keep the buttons
      // while the menu is open; onStyleOpenChange collapses them when it closes.
      if (styleOpen) return;
      setExpanded(false);
      unhover();
    },
    onStyleOpenChange: (open: boolean) => {
      setStyleOpen(open);
      // The cursor may be over the portalled menu, outside the root, so no mouseleave will
      // come. Collapse here; hovering again re-expands.
      if (!open) {
        setExpanded(false);
        unhover();
      }
    },
  };
};

const ARMED_DELETE_STYLE = {
  background: T.colorDangerSoft,
  borderColor: T.colorDanger,
  color: T.colorDanger,
};

// Two-press delete in a popover: one button, red while armed like the panel's confirm row.
const PopoverDeleteButton = ({
  confirm,
  label,
  onDelete,
}: {
  confirm: Confirm;
  label: string;
  onDelete: () => void;
}) => {
  const t = useT();
  return (
    <Tooltip content={confirm.armed ? t("line.delete.confirm.btn") : label}>
      <PopoverBtn
        $active={confirm.armed}
        style={confirm.armed ? ARMED_DELETE_STYLE : undefined}
        onClick={() => confirm.press(onDelete)}
      >
        <Trash size={14} color={confirm.armed ? T.colorDanger : undefined} />
      </PopoverBtn>
    </Tooltip>
  );
};

// In-world popover at a segment's midpoint. The collapsed marker is white when the segment
// is visible and red when hidden; the buttons are the visibility toggle, style picker and a
// two-press delete of the whole line.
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
      {!popover.showButtons ? (
        <PopoverMarker $hidden={!seg.visible} />
      ) : (
        <>
          <Tooltip
            content={seg.visible ? t("segment.hide.tooltip") : t("segment.show.tooltip")}
          >
            <PopoverBtn
              // Highlighted while the segment is hidden.
              $active={!seg.visible}
              onClick={() => cmdToggleSegment(seg.lineIndex, seg.segmentIndex)}
            >
              {seg.visible ? <Eye size={14} /> : <EyeOff size={14} />}
            </PopoverBtn>
          </Tooltip>
          <PopoverDropdownWrap>
            <Dropdown
              value={seg.style as StyleValue}
              options={makeLineStyleOptions(t, pinned.lineStyles)}
              onChange={(s) => cmdSetSegmentStyle(seg.lineIndex, seg.segmentIndex, s)}
              onTogglePin={cmdTogglePinLineStyle}
              onOpenChange={popover.onStyleOpenChange}
            />
          </PopoverDropdownWrap>
          <PopoverDeleteButton
            confirm={popover.deleteConfirm}
            label={t("line.delete")}
            onDelete={() => cmdDeleteLine(seg.lineIndex)}
          />
        </>
      )}
    </PopoverRoot>,
    document.body,
  );
};

// In-world popover at an area's centroid (sent on GetScreenPoints under an `area:` key).
// Works like SegmentPopover, but the collapsed face is the area's fill swatch.
const AreaPopover = ({ area }: { area: AreaVM }) => {
  const t = useT();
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
      {!popover.showButtons ? (
        area.visible ? (
          <AreaStylePreview styleId={area.styleId} size={12} />
        ) : (
          <PopoverMarker $hidden />
        )
      ) : (
        <>
          <Tooltip content={area.visible ? t("area.hide.tooltip") : t("area.show.tooltip")}>
            <PopoverBtn
              $active={!area.visible}
              onClick={() => cmdToggleAreaVisible(area.areaIndex)}
            >
              {area.visible ? <Eye size={14} /> : <EyeOff size={14} />}
            </PopoverBtn>
          </Tooltip>
          <PopoverDropdownWrap>
            <Dropdown
              value={area.styleId}
              options={makeAreaStyleOptions(t, pinned.areaStyles)}
              onChange={(s) => cmdSetAreaStyle(area.areaIndex, s)}
              onTogglePin={cmdTogglePinAreaStyle}
              onOpenChange={popover.onStyleOpenChange}
            />
          </PopoverDropdownWrap>
          <PopoverDeleteButton
            confirm={popover.deleteConfirm}
            label={t("area.delete")}
            onDelete={() => cmdDeleteArea(area.areaIndex)}
          />
        </>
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

const AUTO_LEVEL_TOOLTIPS: Record<AutoLevel, StringKey> = {
  1: "auto.level.1.tooltip",
  2: "auto.level.2.tooltip",
  3: "auto.level.3.tooltip",
  4: "auto.level.4.tooltip",
  5: "auto.level.5.tooltip",
};

const AUTO_LEVEL_LABELS: Record<AutoLevel, StringKey> = {
  1: "auto.level.1.short",
  2: "auto.level.2.short",
  3: "auto.level.3.short",
  4: "auto.level.4.short",
  5: "auto.level.5.short",
};

// The Auto tab. Always the five levels; on a marked junction also whether it follows the
// lanes, a way back after manual changes, and removal.
const AutoMarkingBlock = ({ state }: { state: ToolStateVM }) => {
  const t = useT();
  const current = AUTO_LEVELS.find((level) => level === state.autoLevel);

  const removeButton = (
    <Tooltip content={t("auto.remove.tooltip")}>
      <CloseBtn onClick={cmdRemoveAutoMarking}>
        <Trash size={12} />
      </CloseBtn>
    </Tooltip>
  );

  const updates = state.autoUpdates && state.autoUpdatesAllowed;
  return (
    <>
      {current === undefined && (
        <Tooltip content={t("auto.mark.tooltip")}>
          <Btn $full onClick={cmdAutoMark}>
            <AutoMark size={12} />
            <span>{t("auto.mark")}</span>
          </Btn>
        </Tooltip>
      )}
      {AUTO_LEVELS.map((level) => (
        <AutoLevelRow key={level} $active={level === current} onClick={() => cmdSetAutoLevel(level)}>
          <AutoLevelNumber>{level}</AutoLevelNumber>
          <AutoLevelPreview level={level} />
          <AutoLevelText>{t(AUTO_LEVEL_TOOLTIPS[level])}</AutoLevelText>
        </AutoLevelRow>
      ))}
      {current !== undefined && (state.autoEdited ? (
        <>
          <PanelHint>{t("auto.edited")}</PanelHint>
          <Tooltip content={t("auto.restore.tooltip")}>
            <Btn $full onClick={() => cmdSetAutoLevel(current)}>
              <Cycle size={12} />
              <span>{t("auto.restore")}</span>
            </Btn>
          </Tooltip>
        </>
      ) : (
        <ToggleRow>
          <FieldLabel>{t("auto.updates")}</FieldLabel>
          <Tooltip content={t(state.autoUpdatesAllowed ? "auto.updates.tooltip" : "auto.updates.off")}>
            <IconToggleBtn
              $active={updates}
              onClick={() => { if (state.autoUpdatesAllowed) cmdToggleAutoUpdates(); }}
            >
              {updates ? <Check size={12} /> : <Cross size={10} />}
            </IconToggleBtn>
          </Tooltip>
        </ToggleRow>
      ))}
      {current !== undefined && (
        <Tooltip content={t("auto.remove.tooltip")}>
          <Btn $danger $full onClick={cmdRemoveAutoMarking}>
            <Trash size={12} color={T.colorDanger} />
            <span>{t("auto.remove")}</span>
          </Btn>
        </Tooltip>
      )}
    </>
  );
};

// Automatic marking button in the middle of the selected junction. Hovering it opens the five
// levels above it; a click on an unmarked junction marks it at level 1.
const AutoMarkingButton = ({ state, onRemove }: { state: ToolStateVM; onRemove: () => void }) => {
  const t = useT();
  const [open, setOpen] = useState(false);
  const removeConfirm = useConfirm();
  const isMarked = state.autoLevel !== 0;
  // As in the Auto tab: marking changed by hand is not redrawn, so there is nothing to switch.
  const canSwitchUpdates = isMarked && !state.autoEdited && state.autoUpdatesAllowed;
  const updatesTooltip: StringKey = !state.autoUpdatesAllowed
    ? "auto.updates.off"
    : state.autoEdited ? "auto.edited" : "auto.updates.tooltip";

  // Portalled for the same reason as SegmentPopover.
  return createPortal(
    <AutoButtonRoot
      ref={(el: HTMLElement | null) => registerSegmentAnchor(NODE_KEY, el)}
      onMouseEnter={() => setOpen(true)}
      onMouseLeave={() => {
        setOpen(false);
        removeConfirm.disarm();
      }}
    >
      {open && (
        <AutoLevelsWrap>
          <AutoLevelsBar>
            <AutoLevelsTop>
              <AutoLevelsTitle>{t("auto.levels.title")}</AutoLevelsTitle>
              {/* Dimmed until the junction is marked, so the tiles do not shift. */}
              <AutoLevelsActions>
                <Tooltip content={t(updatesTooltip)}>
                  <AutoActionBtn
                    $active={canSwitchUpdates && state.autoUpdates}
                    $dim={!canSwitchUpdates}
                    onClick={() => { if (canSwitchUpdates) cmdToggleAutoUpdates(); }}
                  >
                    <Cycle size={14} color={T.colorIcon} />
                  </AutoActionBtn>
                </Tooltip>
                <Tooltip content={t(removeConfirm.armed ? "line.delete.confirm.btn" : "auto.remove.tooltip")}>
                  <AutoActionBtn
                    $danger
                    $dim={!isMarked}
                    style={removeConfirm.armed ? ARMED_DELETE_STYLE : undefined}
                    onClick={() => { if (isMarked) removeConfirm.press(onRemove); }}
                  >
                    <Trash size={14} color={T.colorDanger} />
                  </AutoActionBtn>
                </Tooltip>
              </AutoLevelsActions>
            </AutoLevelsTop>
            <AutoLevelsTiles>
              {AUTO_LEVELS.map((level) => (
                <Tooltip key={level} content={t(AUTO_LEVEL_TOOLTIPS[level])}>
                  <AutoLevelTile $active={level === state.autoLevel} onClick={() => cmdSetAutoLevel(level)}>
                    <AutoLevelPreview level={level} />
                    <AutoLevelTileLabel>{t(AUTO_LEVEL_LABELS[level])}</AutoLevelTileLabel>
                  </AutoLevelTile>
                </Tooltip>
              ))}
            </AutoLevelsTiles>
          </AutoLevelsBar>
        </AutoLevelsWrap>
      )}
      {/* On a marked junction the click does nothing: going back to level 1 would throw away
          the level picked and any changes made by hand. */}
      <AutoButton $active={isMarked} onClick={() => { if (!isMarked) cmdSetAutoLevel(1); }}>
        <Wand size={16} color="#ffffff" />
      </AutoButton>
    </AutoButtonRoot>,
    document.body,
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

// The game's GameScreen value for the plain city view; menus and photo mode have others.
const GAME_SCREEN_MAIN = 0;

// Stripes at 45 degrees and 40 % over the 48 x 48 tab.
const BlockedStripes = () => (
  <SideTabStripes>
    <svg width="100%" height="100%" viewBox="0 0 48 48">
      <path
        d="M-36 48 L12 0 M-24 48 L24 0 M-12 48 L36 0 M0 48 L48 0 M12 48 L60 0 M24 48 L72 0 M36 48 L84 0"
        fill="none"
        stroke="#e95f4a"
        strokeWidth={4.5}
        strokeOpacity={0.4}
      />
    </svg>
  </SideTabStripes>
);

type PanelTab = "auto" | "lines" | "areas";

const TownRoadLanePanelInner = () => {
  const state = useToolState();
  // The in-world popovers live in document.body, above everything the game draws, so they
  // have to go by themselves when the pause menu or another screen opens.
  const inCityView = useValue(game.activeGameScreen$) === GAME_SCREEN_MAIN;
  const t = useT();
  const pinned = usePinnedStyles();
  // Auto / Lines / Areas tab. It follows the tool mode (see below) but is its own state, so the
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
  // entering area mode shows Areas, leaving it shows Lines. The exceptions are leaving because
  // an area was just closed (the list grew in the same push), where the tab stays on Areas so
  // the new area is in view, and leaving by a click on the Auto tab, which stays there. Adjusted while rendering, like the expanded rows below.
  const inAreaMode = state.toolState === TOOL_STATE.AreaSelecting;
  const [seenAreaMode, setSeenAreaMode] = useState(inAreaMode);
  const [seenAreaCount, setSeenAreaCount] = useState(state.areas.length);
  if (inAreaMode !== seenAreaMode || state.areas.length !== seenAreaCount) {
    if (inAreaMode !== seenAreaMode) {
      setSeenAreaMode(inAreaMode);
      const areaAdded = state.areas.length > seenAreaCount;
      const nextTab: PanelTab = inAreaMode ? "areas" : tab === "auto" ? "auto" : areaAdded ? "areas" : "lines";
      if (nextTab !== tab) setTab(nextTab);
    }
    if (state.areas.length !== seenAreaCount) setSeenAreaCount(state.areas.length);
  }

  // Roundabouts cannot be marked automatically: their Auto tab is blocked, so another one has
  // to show. With no junction selected there is no tab to leave.
  const autoBlocked = state.selectedNodeIndex >= 0 && !state.autoSupported;
  if (autoBlocked && tab === "auto") setTab("lines");

  // The junction button steps aside for marking by hand: starting a line or an area on a
  // junction without automatic marking puts it away there, and so does marking that is already
  // on it. Only the Auto tab brings it back. The choice is kept per junction.
  const isDrawing = inAreaMode || state.toolState === TOOL_STATE.SourceSelected;
  const [seenDrawing, setSeenDrawing] = useState(false);
  const [autoButtonChoice, setAutoButtonChoice] = useState<Record<number, boolean>>({});
  const chooseAutoButton = (shown: boolean) =>
    setAutoButtonChoice((prev) => ({ ...prev, [state.selectedNodeIndex]: shown }));
  if (isDrawing !== seenDrawing) {
    setSeenDrawing(isDrawing);
    if (isDrawing && state.autoLevel === 0) chooseAutoButton(false);
  }
  const showAutoButton =
    state.autoSupported &&
    !isDrawing &&
    (state.autoLevel !== 0 ||
      (autoButtonChoice[state.selectedNodeIndex] ??
        (state.lines.length === 0 && state.areas.length === 0)));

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
    if (next === "auto") chooseAutoButton(true);
    if ((next === "areas") !== inAreaMode) cmdToggleAreaMode();
  };

  return (
    <>
      <PanelDock>
        <SideTabs>
          <Tooltip content={t(autoBlocked ? "auto.unsupported" : "mode.auto.tooltip")}>
            <SideTab
              $active={tab === "auto"}
              $blocked={autoBlocked}
              onClick={() => { if (!autoBlocked) selectTab("auto"); }}
            >
              <Wand size={18} color={tab === "auto" ? T.colorIcon : T.colorIconMuted} />
              <span>{t("auto.title.short")}</span>
              {!autoBlocked && state.autoLevel !== 0 && <SideTabCount $active={tab === "auto"}>{state.autoLevel}</SideTabCount>}
              {autoBlocked && <BlockedStripes />}
            </SideTab>
          </Tooltip>
          <Tooltip content={t("mode.lines.tooltip")}>
            <SideTab $apart $active={tab === "lines"} onClick={() => selectTab("lines")}>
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

          {tab === "auto" && <AutoMarkingBlock state={state} />}

          {tab === "areas" && (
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
          )}
          {tab === "lines" && (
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
      {/* Out of the way while a line or an area is being drawn across the junction. */}
      {inCityView && showAutoButton && (
        <AutoMarkingButton
          key={`auto-${state.selectedNodeIndex}`}
          state={state}
          onRemove={() => {
            // Still under the pointer, so it stays even if there is marking made by hand.
            chooseAutoButton(true);
            cmdRemoveAutoMarking();
          }}
        />
      )}
      {inCityView && !inAreaMode && popoverLine?.segments.map((seg) => (
        <SegmentPopover
          key={`pop-${seg.lineIndex}-${seg.segmentIndex}`}
          seg={seg}
        />
      ))}
      {inCityView && !inAreaMode && popoverArea && (
        <AreaPopover key={`pop-area-${popoverArea.areaIndex}`} area={popoverArea} />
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
  onToggleExpand,
}: {
  area: AreaVM;
  isExpanded: boolean;
  isGameHovered: boolean;
  areaStyleOptions: DropdownOption<number>[];
  onToggleExpand: () => void;
}) => {
  const t = useT();
  const deleteConfirm = useConfirm();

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
