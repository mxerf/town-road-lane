// Lane viewer tab icon: the lane paths of a small crossing. Four lanes, each going straight on,
// turning right and turning left, in its own colour with a thin lighter outline. Grey when off,
// white in monochrome mode.
// Not an IconBase icon, because it has more than one colour.

const LANES: { d: string; fill: string; edge: string }[] = [
  { d: "M56 10V150M56 10V32Q56 56 32 56H10M56 10V32Q56 104 128 104H150", fill: "#5aa9f5", edge: "#d6ebff" },
  { d: "M104 150V10M104 150V128Q104 104 128 104H150M104 150V128Q104 56 32 56H10", fill: "#52d68f", edge: "#d3f8e3" },
  { d: "M10 104H150M10 104H32Q56 104 56 128V150M10 104H32Q104 104 104 32V10", fill: "#f5c53f", edge: "#fff3c9" },
  { d: "M150 56H10M150 56H128Q104 56 104 32V10M150 56H128Q56 56 56 128V150", fill: "#f5675c", edge: "#ffd9d5" },
];

const OFF_FILL = "#6b7686";
const OFF_EDGE = "#b9c2ce";
const MONO_FILL = "#e6eaf0";
const MONO_EDGE = "#ffffff";

export const LaneViewerIcon = ({ size = 18, on, mono }: { size?: number; on: boolean; mono?: boolean }) => (
  <svg width={size} height={size} viewBox="0 0 160 160" fill="none" role="presentation">
    {LANES.map((lane) => (
      <g key={lane.d} opacity={on ? 0.78 : 0.85}>
        <path d={lane.d} stroke={!on ? OFF_EDGE : mono ? MONO_EDGE : lane.edge} strokeWidth={23} />
        <path d={lane.d} stroke={!on ? OFF_FILL : mono ? MONO_FILL : lane.fill} strokeWidth={19} />
      </g>
    ))}
  </svg>
);
