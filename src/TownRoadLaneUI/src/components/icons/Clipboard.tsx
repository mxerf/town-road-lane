import { IconBase, IconProps } from "./Icon";

// Copy: two overlapping sheets. Paste: a clipboard with its clip.
export const Copy = (props: IconProps) => (
  <IconBase {...props}>
    <rect x="5.5" y="5.5" width="8" height="8" rx="1.5" />
    <path d="M10.5 5.5 V 4 A 1.5 1.5 0 0 0 9 2.5 H 4 A 1.5 1.5 0 0 0 2.5 4 V 9 A 1.5 1.5 0 0 0 4 10.5 H 5.5" />
  </IconBase>
);

export const Paste = (props: IconProps) => (
  <IconBase {...props}>
    <rect x="3.5" y="3.5" width="9" height="10" rx="1.5" />
    <rect x="6" y="2" width="4" height="3" rx="1" />
  </IconBase>
);
