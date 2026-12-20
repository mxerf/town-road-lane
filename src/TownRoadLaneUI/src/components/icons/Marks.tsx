import { IconBase, IconProps } from "./Icon";

// Tab icons: a dashed marking line between two endpoints, and a filled-area outline.
export const LineMark = (props: IconProps) => (
  <IconBase {...props}>
    <line x1="2.5" y1="13.5" x2="5" y2="11" />
    <line x1="6.75" y1="9.25" x2="9.25" y2="6.75" />
    <line x1="11" y1="5" x2="13.5" y2="2.5" />
  </IconBase>
);

export const AreaMark = (props: IconProps) => (
  <IconBase {...props}>
    <path d="M3 5 L 9 2.5 L 13.5 7 L 11 13 L 4.5 12 Z" />
  </IconBase>
);
