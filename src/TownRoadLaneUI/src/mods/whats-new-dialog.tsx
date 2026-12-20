// One-time release note, shown after a city loads (WhatsNewSystem.cs decides when).
//
// Our own dialog instead of the game's MessageDialog: that one centres its text, grows with
// it and runs off small screens. Here the card is capped at 80% of the screen height and only
// the body scrolls, so the title and the button stay in view.
//
// The body is plain text with a tiny markup, kept in strings.ts so translators see one
// string: a blank line starts a paragraph, "- " and "  - " start a list item and a nested
// one, **x** is bold.

import { ReactNode } from "react";
import { bindValue, trigger, useValue } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";
import { useT } from "../i18n";
import { Cross } from "../components/icons";
import { styled } from "../styles/styled";
import { tokens as T } from "../styles/tokens";

const VISIBLE_BINDING = bindValue<boolean>(BINDING_GROUP, "WhatsNewVisible", false);
const close = () => trigger(BINDING_GROUP, "WhatsNewClose");

type Block =
  | { kind: "p"; lines: string[] }
  | { kind: "li"; level: number; text: string };

const parseBody = (body: string): Block[] => {
  const blocks: Block[] = [];
  for (const chunk of body.split("\n\n")) {
    let para: string[] = [];
    const flush = () => { if (para.length) blocks.push({ kind: "p", lines: para }); para = []; };
    for (const line of chunk.split("\n")) {
      const item = /^( *)- (.*)$/.exec(line);
      if (item) {
        flush();
        blocks.push({ kind: "li", level: item[1].length >= 2 ? 1 : 0, text: item[2] });
      } else if (line.trim()) {
        para.push(line);
      }
    }
    flush();
  }
  return blocks;
};

const renderInline = (text: string): ReactNode[] =>
  text.split(/(\*\*[^*]+\*\*)/).map((part, i) =>
    part.startsWith("**") && part.endsWith("**") && part.length > 4
      ? <Bold key={i}>{part.slice(2, -2)}</Bold>
      : part);

export const WhatsNewDialog = () => {
  const visible = useValue(VISIBLE_BINDING);
  const t = useT();
  if (!visible) return null;

  const blocks = parseBody(t("whatsNew.body"));
  return (
    <Overlay>
      <Card>
        <Header>
          <Title>{t("whatsNew.title")}</Title>
          <CloseX onClick={close}><Cross /></CloseX>
        </Header>
        <Body>
          {blocks.map((b, i) =>
            b.kind === "p"
              ? <Para key={i}>{b.lines.map((l, j) => <Line key={j}>{renderInline(l)}</Line>)}</Para>
              : (
                <Item key={i} $level={b.level} $last={blocks[i + 1]?.kind !== "li"}>
                  <Bullet>{b.level ? "–" : "•"}</Bullet>
                  <ItemText>{renderInline(b.text)}</ItemText>
                </Item>
              ))}
        </Body>
        <Footer>
          <OkBtn onClick={close}>{t("whatsNew.ok")}</OkBtn>
        </Footer>
      </Card>
    </Overlay>
  );
};

// The Game slot is a full-screen layer; the overlay dims the city and takes the clicks.
const Overlay = styled.div`
  position: absolute;
  top: 0;
  left: 0;
  width: 100%;
  height: 100%;
  display: flex;
  align-items: center;
  justify-content: center;
  background-color: rgba(0, 0, 0, 0.45);
  pointer-events: auto;
`;

const Card = styled.div`
  width: 640rem;
  max-width: 90%;
  max-height: 80%;
  display: flex;
  flex-direction: column;
  overflow: hidden;
  background: ${T.colorPanelBg};
  backdrop-filter: ${T.backdropBlur};
  color: ${T.colorTextPrimary};
  border: 1rem solid ${T.colorBorderSoft};
  border-radius: ${T.radiusXl};
`;

const Header = styled.div`
  flex-shrink: 0;
  display: flex;
  align-items: center;
  padding: ${T.space4} ${T.space4} ${T.space3} ${T.space5};
  border-bottom: 1rem solid ${T.colorBorderSoft};
`;

const Title = styled.div`
  flex: 1 1 auto;
  font-size: 18rem;
  font-weight: ${T.fontWeightBold};
  color: ${T.colorTextPrimary};
`;

const CloseX = styled.button`
  width: 26rem;
  height: 26rem;
  display: flex;
  align-items: center;
  justify-content: center;
  background: transparent;
  color: ${T.colorTextMuted};
  border: 1rem solid transparent;
  border-radius: ${T.radiusSm};
  cursor: pointer;
  pointer-events: auto;
  padding: 0;

  &:hover {
    background: ${T.colorRowBgHover};
    border-color: ${T.colorBorderMid};
    color: ${T.colorTextPrimary};
  }
`;

// min-height: 0 lets the flex child shrink below its content, so it scrolls instead of
// pushing the card past max-height.
const Body = styled.div`
  flex: 1 1 auto;
  min-height: 0;
  overflow-y: auto;
  padding: ${T.space4} ${T.space5};
  font-size: 14rem;
  line-height: 1.45;
  text-align: left;
  color: ${T.colorTextPrimary};
`;

const Para = styled.div`
  margin-bottom: ${T.space3};
`;

const Line = styled.div`
  text-align: left;
`;

const Item = styled.div<{ $level: number; $last: boolean }>`
  display: flex;
  align-items: flex-start;
  margin-left: ${(p) => (p.$level ? "22rem" : "0")};
  margin-bottom: ${(p) => (p.$last ? T.space3 : T.space1)};
`;

const Bullet = styled.div`
  flex-shrink: 0;
  width: 16rem;
  color: ${T.colorTextMuted};
`;

const ItemText = styled.div`
  flex: 1 1 auto;
  text-align: left;
`;

const Bold = styled.span`
  font-weight: ${T.fontWeightBold};
`;

const Footer = styled.div`
  flex-shrink: 0;
  display: flex;
  justify-content: flex-end;
  padding: ${T.space3} ${T.space5} ${T.space4};
  border-top: 1rem solid ${T.colorBorderSoft};
`;

const OkBtn = styled.button`
  min-width: 120rem;
  padding: ${T.space2} ${T.space5};
  font-size: 14rem;
  font-weight: ${T.fontWeightMedium};
  background-color: rgb(40, 74, 128);
  color: #ffffff;
  border: 1rem solid ${T.colorAccentSoft};
  border-radius: ${T.radiusMd};
  cursor: pointer;
  pointer-events: auto;

  &:hover {
    background-color: rgb(52, 92, 156);
  }
`;
