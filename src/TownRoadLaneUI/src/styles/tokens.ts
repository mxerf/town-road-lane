// Design tokens shared by the React components and the styled templates.
//
// Text and blur tokens point at the game's own CSS custom properties (defined in
// Cities2_Data/Content/Game/UI/index.css), so they follow the player's theme. The accent
// and surfaces are the mod's own fixed purple palette, the same under every game theme.
// Game-defined vars work from styled-components values, as in Traffic, Road
// Builder and TTE; custom props declared in our own SCSS resolve empty.
// cohtml ignores var(--x, fallback) fallbacks, so every var used here must exist in the
// game stylesheet. The remaining literals either have no stable game counterpart (alpha
// overlays) or feed SVG presentation attributes (Icon stroke), where var() does not
// resolve; those copy the game's palette values.

export const tokens = {
  // Colors.
  // The panel background is a near-opaque dark purple literal rather than
  // var(--panelColorDark): the game runs that at ~0.7 opacity, which washes out a dense
  // tool panel over bright terrain (TTE works around the same thing by overriding
  // --panelOpacityDark). Rows are tinted with white overlays so they pick up the
  // background hue.
  colorPanelBg:        "rgba(30, 21, 44, 0.96)",
  // Solid surface for floating layers (dropdown menus, tooltips) that overlap other UI:
  // glass with blur smears the content behind them into unreadable blotches.
  colorSurfaceSolid:   "rgba(36, 26, 52, 0.98)",
  colorRowBg:          "rgba(255, 255, 255, 0.035)",
  colorRowBgHover:     "rgba(255, 255, 255, 0.08)",
  colorRowBgActive:    "rgba(125, 72, 230, 0.26)",
  // Dark inset for fields (dropdown toggles) and the track behind the Lines / Areas tabs.
  colorInset:          "rgba(14, 8, 22, 0.75)",
  colorInsetHover:     "rgba(14, 8, 22, 0.95)",
  colorTabTrack:       "rgba(14, 8, 22, 0.45)",
  colorTabActive:      "rgba(125, 72, 230, 0.42)",

  // Filled rather than outlined buttons, so they read as native CS2 controls.
  colorBtnBg:          "rgba(255, 255, 255, 0.07)",
  colorBtnBgHover:     "rgba(255, 255, 255, 0.14)",
  // Dark text for accent-filled controls.
  colorTextOnAccent:   "#1a1126",

  // The blur the game applies to its own panels; use as `backdrop-filter` wherever
  // colorPanelBg is the surface.
  backdropBlur:        "var(--panelBlur)",

  // Borders: soft for separators, mid for interactive elements, strong for focus.
  colorBorderSoft:     "rgba(255, 255, 255, 0.10)",
  colorBorderMid:      "rgba(255, 255, 255, 0.18)",
  colorBorderStrong:   "rgba(255, 255, 255, 0.35)",

  // Text. Primary/muted follow the game's own text roles (#F0FBFF and its
  // 60%-alpha secondary); dim is a purple-tinted white at 40%. The icon colours are
  // literals because they feed SVG stroke attributes, where var() does not resolve.
  colorTextPrimary:    "var(--normalTextColor)",
  colorTextMuted:      "var(--menuText2Normal)",
  colorTextDim:        "rgba(246, 240, 255, 0.4)",
  colorIcon:           "rgba(246, 240, 255, 0.92)",
  colorIconMuted:      "rgba(246, 240, 255, 0.55)",

  // Accents. A fixed purple, not the game's --accentColorNormal, so the mod looks the same
  // whatever accent the player picked. All literals, so they are safe in shorthands
  // (cohtml rejects var() there) and in Icon stroke attributes.
  colorAccent:         "#a076ec",
  colorAccentHover:    "#b08af2",
  colorAccentSoft:     "rgba(160, 118, 236, 0.6)",
  colorAccentDim:      "rgba(125, 72, 230, 0.20)",
  colorDanger:         "#e95f4a",
  colorDangerSoft:     "rgba(233, 95, 74, 0.22)",
  colorSuccess:        "#8bdb46",
  colorWarning:        "#ffa42d",

  // Spacing.
  // In cohtml 1rem is one game-coordinate pixel, not 1/16 of the root font size. The
  // game scales rem with display DPI and the UI scale setting, so rem everywhere keeps
  // the panel in step with that setting; px stays fixed and is wrong on 4K.
  space1:  "4rem",
  space2:  "8rem",
  space3:  "12rem",
  space4:  "16rem",
  space5:  "20rem",
  space6:  "24rem",

  // Border radii. Literals, because border-radius is a shorthand and cohtml rejects var()
  // there; following --panelRadius would take four corner longhands.
  radiusSm: "3rem",
  radiusMd: "4rem",
  radiusLg: "6rem",
  radiusXl: "8rem",

  // Typography.
  // Never set font-family. cohtml has no Arial, sans-serif, monospace or Roboto; the
  // only font is the game's own SDF font (which covers Cyrillic, CJK and so on), and any
  // family override, even the generic "monospace", renders as empty squares. For aligned
  // digit columns use `font-variant-numeric: tabular-nums` instead of monospace. A custom
  // face would have to be bundled as a .ttf through webpack and @font-face.
  fontSizeXs:  "10rem",
  fontSizeSm:  "11rem",
  fontSizeMd:  "12rem",
  fontSizeLg:  "13rem",
  fontSizeXl:  "15rem",
  fontWeightRegular: "400",
  fontWeightMedium:  "500",
  fontWeightBold:    "600",
  lineHeightTight: "1.2",
  lineHeightBase:  "1.4",

  // Motion. Fast for hover and focus, normal for state changes. cohtml does not support
  // every easing curve, so only ease and ease-out are used.
  transitionFast:   "0.1s ease",
  transitionNormal: "0.18s ease-out",

  // Elevation.
  shadowSm: "0 2rem 8rem rgba(0, 0, 0, 0.5)",
  shadowMd: "0 4rem 20rem rgba(0, 0, 0, 0.5)",
  shadowLg: "0 8rem 32rem rgba(0, 0, 0, 0.6)",

  // Layout. calc() does not work in cohtml, so the panel's max height is a fixed value
  // that leaves the bottom toolbar visible on most screens; the panel scrolls past it.
  panelWidth:     "300rem",
  panelMaxHeight: "680rem", // ends above the Chirper icon

  // Icon sizes.
  iconSizeXs: "10rem",
  iconSizeSm: "12rem",
  iconSizeMd: "14rem",
  iconSizeLg: "18rem",
} as const;

export type Token = keyof typeof tokens;
