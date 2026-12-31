// Quick picker: the panel that opens beside a line or an area in the game view. A top row
// (visibility, favourite, delete) over a grid of style tiles, with the white/yellow swatches
// in a row below.
//
// A style that exists in white and in yellow is one tile; the swatches choose which of the
// two a click applies. A tile with no version in the chosen colour is dimmed.

import { ReactNode, useEffect, useState } from "react";
import { styled } from "../styles/styled";
import { tokens as T } from "../styles/tokens";
import { Tooltip } from "./Tooltip";
import { Eye, EyeOff, Trash } from "./icons";

export type PickerColor = "white" | "yellow";

export interface PickerTile {
  label: string;
  /** Style id of the white version, or of the only version. */
  white?: number;
  /** Style id of the yellow version. Equal to `white` for a style with no colour. */
  yellow?: number;
  preview: (id: number) => ReactNode;
}

const idFor = (tile: PickerTile, color: PickerColor): number | undefined =>
  color === "yellow" ? tile.yellow : tile.white;

const hasBothColors = (tile: PickerTile | undefined): boolean =>
  !!tile && tile.white !== undefined && tile.yellow !== undefined && tile.white !== tile.yellow;

// Anchored to the popover root: sits right above it, centred. The bottom padding is part of
// the element, so the cursor never leaves the root on its way up from the marker.
const Wrap = styled.div`
  position: absolute;
  bottom: 100%;
  left: 50%;
  transform: translateX(-50%);
  padding-bottom: 4rem;
  cursor: default;
`;

const Box = styled.div<{ $width: number }>`
  width: ${(p) => p.$width}rem;
  padding: 6rem;
  background: rgba(16, 21, 30, 0.97);
  border: 1rem solid ${T.colorBorderMid};
  border-radius: 6rem;
  box-shadow: ${T.shadowMd};
`;

const TopRow = styled.div`
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 0 2rem 6rem 2rem;
  margin-bottom: 5rem;
  border-bottom: 1rem solid rgba(255, 255, 255, 0.1);
`;

// The swatches sit at the bottom, next to the marker the cursor came from, so switching
// colour is the shortest move.
const BottomRow = styled.div`
  display: flex;
  align-items: center;
  justify-content: center;
  padding-top: 6rem;
  margin-top: 5rem;
  border-top: 1rem solid rgba(255, 255, 255, 0.1);
`;

// The -4rem cancels the last button's right margin (cohtml has no gap).
const TopGroup = styled.div`
  display: flex;
  align-items: center;
  margin-right: -4rem;
`;

// Each action is its own box, like the tiles, so it reads as a button. Delete is tinted red.
export const PickerIconBtn = styled.button<{ $active?: boolean; $dim?: boolean; $danger?: boolean }>`
  width: 26rem;
  height: 26rem;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 0;
  margin-right: 4rem;
  background: ${(p) => (p.$active ? T.colorAccentDim : p.$danger ? "rgba(233, 95, 74, 0.1)" : "rgba(255, 255, 255, 0.04)")};
  border: 1rem solid ${(p) => (p.$active ? T.colorAccentSoft : p.$danger ? "rgba(233, 95, 74, 0.45)" : "rgba(255, 255, 255, 0.14)")};
  border-radius: 4rem;
  opacity: ${(p) => (p.$dim ? 0.4 : 1)};
  cursor: pointer;
  pointer-events: auto;

  &:hover {
    background: ${(p) => (p.$danger ? "rgba(233, 95, 74, 0.2)" : T.colorRowBgHover)};
  }
`;

const Swatch = styled.button<{ $fill: string; $active?: boolean; $off?: boolean }>`
  width: 28rem;
  height: 16rem;
  padding: 0;
  margin: 0 3rem;
  background-color: ${(p) => p.$fill};
  border: 2rem solid ${(p) => (p.$active ? "#ffffff" : "rgba(10, 14, 20, 0.85)")};
  border-radius: 4rem;
  cursor: ${(p) => (p.$off ? "default" : "pointer")};
  pointer-events: auto;
`;

const Grid = styled.div`
  display: flex;
  flex-wrap: wrap;
`;

const Tile = styled.button<{ $width: number; $active?: boolean; $dim?: boolean }>`
  width: ${(p) => p.$width}rem;
  height: 42rem;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  padding: 0;
  margin: 2rem;
  background: ${(p) => (p.$active ? "rgb(40, 74, 128)" : "rgba(255, 255, 255, 0.04)")};
  border: 1rem solid ${(p) => (p.$active ? T.colorAccentSoft : "rgba(255, 255, 255, 0.14)")};
  border-radius: 4rem;
  color: #ffffff;
  font-size: ${T.fontSizeXs};
  line-height: 1.1;
  opacity: ${(p) => (p.$dim ? 0.3 : 1)};
  cursor: ${(p) => (p.$dim ? "default" : "pointer")};
  pointer-events: auto;

  &:hover {
    background: ${(p) => (p.$dim ? "rgba(255, 255, 255, 0.04)" : p.$active ? "rgb(52, 92, 156)" : T.colorRowBgHover)};
  }
`;

const TileLabel = styled.span`
  margin-top: 5rem;
  white-space: nowrap;
`;

const WHITE = "rgb(240, 246, 250)";
const YELLOW = "#f2c94c";
const GREY = "rgb(107, 118, 134)";

const StarIcon = ({ active }: { active: boolean }) => (
  <svg width={14} height={14} viewBox="0 0 12 12" fill="none">
    <path
      d="M6 1 L7.4 4.2 L10.9 4.5 L8.2 6.8 L9 10.2 L6 8.4 L3 10.2 L3.8 6.8 L1.1 4.5 L4.6 4.2 Z"
      fill={active ? "#f2c94c" : "none"}
      stroke={active ? "#f2c94c" : "rgba(232, 234, 237, 0.92)"}
      strokeWidth={1}
    />
  </svg>
);

export interface QuickPickerLabels {
  show: string;
  hide: string;
  white: string;
  yellow: string;
  pin: string;
  remove: string;
  removeConfirm: string;
}

export interface QuickPickerProps {
  tiles: PickerTile[];
  columns: number;
  tileWidth: number;
  /** Current style id. */
  value: number;
  onPick: (id: number) => void;
  visible: boolean;
  onToggleVisible: () => void;
  pinned: boolean;
  onTogglePin: () => void;
  deleteArmed: boolean;
  onDelete: () => void;
  labels: QuickPickerLabels;
  /** Areas: while the current style has a single version, both swatches are grey and do
   *  nothing. Lines keep them, since most line styles have a yellow version. */
  greySwatches?: boolean;
  /** Extra icon buttons (PickerIconBtn) shown before the favourite star. */
  extra?: ReactNode;
}

export const QuickPicker = ({
  tiles,
  columns,
  tileWidth,
  value,
  onPick,
  visible,
  onToggleVisible,
  pinned,
  onTogglePin,
  deleteArmed,
  onDelete,
  labels,
  greySwatches,
  extra,
}: QuickPickerProps) => {
  const current = tiles.find((tile) => tile.white === value || tile.yellow === value);
  const twoColors = hasBothColors(current);
  const valueColor: PickerColor = current && current.white !== value && current.yellow === value ? "yellow" : "white";
  // The colour the tiles apply. It follows the current style whenever that style has a
  // colour of its own, and otherwise keeps the last choice.
  const [color, setColor] = useState<PickerColor>(valueColor);
  useEffect(() => {
    if (current && current.white !== current.yellow) setColor(valueColor);
  }, [value]);

  const swatchesOff = !!greySwatches && !twoColors;

  const chooseColor = (next: PickerColor) => {
    if (swatchesOff) return;
    setColor(next);
    if (!current || !twoColors) return;
    const id = idFor(current, next);
    if (id !== undefined && id !== value) onPick(id);
  };

  return (
    <Wrap>
      <Box $width={columns * (tileWidth + 4) + 14}>
        <TopRow>
          <TopGroup>
            <Tooltip content={visible ? labels.hide : labels.show}>
              <PickerIconBtn $active={!visible} onClick={onToggleVisible}>
                {visible ? <Eye size={14} /> : <EyeOff size={14} />}
              </PickerIconBtn>
            </Tooltip>
          </TopGroup>
          <TopGroup>
            {extra}
            <Tooltip content={labels.pin}>
              <PickerIconBtn onClick={onTogglePin}>
                <StarIcon active={pinned} />
              </PickerIconBtn>
            </Tooltip>
            <Tooltip content={deleteArmed ? labels.removeConfirm : labels.remove}>
              <PickerIconBtn
                $danger
                style={deleteArmed ? { background: T.colorDangerSoft, borderColor: T.colorDanger } : undefined}
                onClick={onDelete}
              >
                <Trash size={14} color={T.colorDanger} />
              </PickerIconBtn>
            </Tooltip>
          </TopGroup>
        </TopRow>
        <Grid>
          {tiles.map((tile) => {
            const id = idFor(tile, color);
            const shown = id ?? tile.white ?? tile.yellow ?? 0;
            return (
              <Tile
                key={tile.label}
                $width={tileWidth}
                $active={tile === current}
                $dim={id === undefined}
                onClick={() => {
                  if (id !== undefined && id !== value) onPick(id);
                }}
              >
                {tile.preview(shown)}
                <TileLabel>{tile.label}</TileLabel>
              </Tile>
            );
          })}
        </Grid>
        <BottomRow>
            <Tooltip content={labels.white}>
              <Swatch $fill={swatchesOff ? GREY : WHITE} $active={!swatchesOff && color === "white"} $off={swatchesOff} onClick={() => chooseColor("white")} />
            </Tooltip>
            <Tooltip content={labels.yellow}>
              <Swatch $fill={swatchesOff ? GREY : YELLOW} $active={!swatchesOff && color === "yellow"} $off={swatchesOff} onClick={() => chooseColor("yellow")} />
            </Tooltip>
        </BottomRow>
      </Box>
    </Wrap>
  );
};
