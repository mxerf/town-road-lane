import { IconBase, IconProps } from "./Icon";

// Two dashed turn lines side by side: what the automatic marking draws.
export const AutoMark = (props: IconProps) => (
  <IconBase {...props}>
    <path d="M4 14 V 12" />
    <path d="M4.4 9 Q 5.2 6 8 4.8" />
    <path d="M11 4 H 13" />
    <path d="M9 14 V 12.5" />
    <path d="M9.8 10.4 Q 10.6 9.2 13 9" />
  </IconBase>
);
