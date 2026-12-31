import { AutoLevel } from "../hooks/useToolState";
import { Wand } from "./icons";

const ROAD = "#4a5058";
const PAINT = "#f0fbff";

const TURNS = "M5 12 Q12 12 12 19 M19 12 Q12 12 12 5";
// Dashes are drawn one by one, as in the AutoMark icon.
const GUIDE = "M6 9 L8.2 8.2 M9.2 7.2 L10 5";
const BORDERS = "M5 9.5 H8 M10.5 9.5 H13.5 M16 9.5 H19 M5 14.5 H8 M10.5 14.5 H13.5 M16 14.5 H19";
const ISLANDS = "M5 5 H12 L5 12 Z M19 19 H12 L19 12 Z M19 5 V12 L12 5 Z M5 19 V12 L12 19 Z";

/** One clear feature per level, so the pictures stay apart at this size. Not a preview of the
 * selected junction. Auto decides for itself and gets the wand. */
export const AutoLevelPreview = ({ level, size = 24 }: { level: AutoLevel; size?: number }) => {
  if (level === 5) return <Wand size={size} color={PAINT} />;
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" style={{ flexShrink: 0, display: "block" }}>
      <path d="M0 5 H24 V19 H0 Z M5 0 H19 V24 H5 Z" fill={ROAD} />
      {level < 3 && <path d={TURNS} fill="none" stroke={PAINT} strokeWidth={2} />}
      {level === 2 && <path d={GUIDE} fill="none" stroke={PAINT} strokeWidth={2} />}
      {level === 3 && <path d={BORDERS} fill="none" stroke={PAINT} strokeWidth={1.8} />}
      {level === 4 && <path d={ISLANDS} fill={PAINT} />}
    </svg>
  );
};
