import { IconProps } from "./Icon";

// Magic wand for automatic marking. Filled, not outlined, so it reads on top of the road.
export const Wand = ({ size = 16, color = "#ffffff" }: IconProps) => (
  <svg width={size} height={size} viewBox="0 0 16 16" style={{ flexShrink: 0, display: "block" }}>
    <path d="M1.4 12.8 L9.3 4.9 L11.1 6.7 L3.2 14.6 Z" fill={color} />
    <path d="M12.6 0.8 L13.3 2.7 L15.2 3.4 L13.3 4.1 L12.6 6 L11.9 4.1 L10 3.4 L11.9 2.7 Z" fill={color} />
    <path d="M5.6 0.9 L6.1 2.3 L7.5 2.8 L6.1 3.3 L5.6 4.7 L5.1 3.3 L3.7 2.8 L5.1 2.3 Z" fill={color} />
    <path d="M13 8.7 L13.5 10.1 L14.9 10.6 L13.5 11.1 L13 12.5 L12.5 11.1 L11.1 10.6 L12.5 10.1 Z" fill={color} />
  </svg>
);
