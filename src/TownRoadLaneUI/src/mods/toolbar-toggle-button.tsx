import styled from "styled-components";
import { Tooltip } from "cs2/ui";
import { useToolState, cmdActivateTool } from "../hooks/useToolState";
import { useT } from "../i18n";
import iconSrc from "../assets/marking-tool-purple.svg";
import iconActiveSrc from "../assets/marking-tool-purple-active.svg";

// Toolbar toggle. Not the vanilla FloatingButton: that one paints the game's own blue
// background and tints its icon, so a purple button needs its own element. The two SVGs carry
// the whole look (rounded purple square, border, junction, brush); the button only sizes them.
// kSize is the game's own floating button size.
const kSize = "40rem"; // the game's --floatingToggleSize

const Btn = styled.button`
  width: ${kSize};
  height: ${kSize};
  margin: 0 6rem 0 0;
  padding: 0;
  border: none;
  background: transparent;
  pointer-events: auto;
  cursor: pointer;
  opacity: 0.94;

  &:hover {
    opacity: 1;
  }

  > img {
    display: block;
    width: 100%;
    height: 100%;
  }
`;

export const ToolbarToggleButton = () => {
  const state = useToolState();
  const t = useT();
  return (
    <Tooltip tooltip={t("toolbar.toggle.tooltip")}>
      <Btn onClick={() => cmdActivateTool()}>
        <img src={state.isActive ? iconActiveSrc : iconSrc} />
      </Btn>
    </Tooltip>
  );
};