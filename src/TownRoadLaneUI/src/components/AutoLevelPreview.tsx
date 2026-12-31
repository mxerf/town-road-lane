import { AutoLevel } from "../hooks/useToolState";

const ROAD = "#4a5058";
const PAINT = "#f0fbff";

// Dashes are drawn one by one, as in the AutoMark icon.
const TURNS = "M5 10 Q10 10 10 15 M15 10 Q10 10 10 5";
const GUIDES = "M5 10 L6.6 9.8 M8 9.2 L9.2 8 M9.8 6.6 L10 5 M15 10 L13.4 10.2 M12 10.8 L10.8 12 M10.2 13.4 L10 15";
const BORDERS =
  "M5 7.5 H7 M8.6 7.5 H11.4 M13 7.5 H15 M5 12.5 H7 M8.6 12.5 H11.4 M13 12.5 H15 " +
  "M7.5 5 V7 M7.5 8.6 V11.4 M7.5 13 V15 M12.5 5 V7 M12.5 8.6 V11.4 M12.5 13 V15";
const ISLANDS = "M5 5 H9 L5 9 Z M15 15 H11 L15 11 Z M15 5 V9 L11 5 Z M5 15 V11 L9 15 Z";

/** A small junction with roughly what each level adds. A picture of the level, not a preview
 * of the selected junction. */
export const AutoLevelPreview = ({ level, size = 20 }: { level: AutoLevel; size?: number }) => (
  <svg width={size} height={size} viewBox="0 0 20 20" style={{ flexShrink: 0, display: "block" }}>
    <path d="M0 5 H20 V15 H0 Z M5 0 H15 V20 H5 Z" fill={ROAD} />
    {level >= 4 && <path d={ISLANDS} fill={PAINT} />}
    <path d={TURNS} fill="none" stroke={PAINT} strokeWidth={1.1} />
    {level >= 2 && <path d={GUIDES} fill="none" stroke={PAINT} strokeWidth={1.1} />}
    {(level === 3 || level === 4) && <path d={BORDERS} fill="none" stroke={PAINT} strokeWidth={0.9} />}
  </svg>
);
