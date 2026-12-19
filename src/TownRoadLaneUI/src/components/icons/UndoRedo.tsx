import { IconBase, IconProps } from "./Icon";

// Arrow head on the left, shaft hooking back round on the right.
export const Undo = (props: IconProps) => (
  <IconBase {...props}>
    <polyline points="6,3 3,6 6,9" />
    <path d="M3 6 H 9.5 a 3.5 3.5 0 0 1 0 7 H 6" />
  </IconBase>
);

export const Redo = (props: IconProps) => (
  <IconBase {...props}>
    <polyline points="10,3 13,6 10,9" />
    <path d="M13 6 H 6.5 a 3.5 3.5 0 0 0 0 7 H 10" />
  </IconBase>
);
