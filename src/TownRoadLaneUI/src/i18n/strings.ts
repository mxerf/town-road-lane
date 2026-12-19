// Typed i18n dictionary. en-US defines the key set, and LocaleDict makes a key missing from
// another locale a compile error rather than a silent fallback at runtime.
//
// Placeholders are written as {name} and filled from t()'s params:
// t("panel.title", { n: 5 }). A new language is a translated copy of the en-US block added
// to STRINGS.

const enUS = {
  // Toolbar
  "toolbar.toggle.label":     "Town Road Lane",
  "toolbar.toggle.tooltip":   "Toggle TownRoadLane marking tool (Ctrl+M)",

  // Panel chrome
  "panel.appTitle":           "Road Markings",
  "panel.title":              "Node #{n}",
  "panel.close.tooltip":      "Close the marking tool",
  "panel.undo.tooltip":       "Undo (Ctrl+Z)",
  "panel.redo.tooltip":       "Redo (Ctrl+Y)",
  "panel.hint.selectNode":    "Click an intersection on the map to edit its markings.",
  "panel.error.title":        "Panel error",
  "panel.error.retry":        "Retry",

  // Tool status (MarkingNodeToolSystem.State)
  "status.line.first":        "Click the first point of a line",
  "status.line.second":       "Click the second point to finish the line",
  "status.area":              "Area mode — points placed: {n}",

  // Section headers
  "section.drawing":          "Drawing",
  "section.node":             "Intersection",

  // Node block
  "node.vanilla.label":       "Vanilla markings",

  // Mode switch
  "mode.lines":               "Lines",
  "mode.area":                "Area",
  "mode.lines.tooltip":       "Draw marking lines between endpoint dots",
  "mode.area.tooltip":        "Fill a polygon between anchor dots (safety islands, hatched zones)",

  // Area draft (AreaSelecting)
  "area.draft.hint.add":      "LMB — add a point",
  "area.draft.hint.undo":     "RMB — remove the last point",
  "area.draft.hint.close":    "Click the first point again to close (needs 3+)",
  "area.draft.cancel":        "Cancel area",
  "area.draft.start":         "Draw a new area",

  // Next-object style pickers
  "next.lineStyle":           "New line style",
  "next.lineStyle.tooltip":   "Style applied to the NEXT line you draw (hotkey Y cycles it)",
  "next.areaStyle":           "New area fill",
  "next.areaStyle.tooltip":   "Fill applied to the NEXT area you close (hotkey U cycles it). Asphalt needs the separate 'G87 Vanilla Asphalt Pavement' mod (G87 VA); missing fills fall back to concrete. Pin favourites with the star to keep them on top.",

  // Sections
  "section.lines":            "Lines",
  "section.areas":            "Areas",
  "list.lines.empty":         "No lines on this junction yet. Click two endpoint dots to draw one.",
  "list.areas.empty":         "No areas on this junction yet.",

  // Area rows
  "area.title":               "Area #{n}",
  "area.pieces":              "{visible}/{total}",
  "area.meta.vertices":       "{n} pts",
  "area.hide.tooltip":        "Hide area",
  "area.show.tooltip":        "Show area",
  "area.delete":              "Delete area",
  "area.style":               "Fill style",
  "area.pattern.thickness":   "Thickness",
  "area.pattern.thickness.tooltip": "Width of each painted bar. Step 5 · Shift: 20 · Ctrl: 1",
  "area.pattern.spacing":     "Spacing",
  "area.pattern.spacing.tooltip": "Gap between two bars. Step 5 · Shift: 20 · Ctrl: 1",
  "area.pattern.angle":       "Angle",
  "area.pattern.angle.tooltip": "Stripes: angle to the longest edge. Chevrons: how sharp the V is.",
  "area.pattern.opacity":     "Opacity",
  "area.pattern.opacity.tooltip": "How solid the paint is, in steps of 20%. Lower looks worn.",
  "area.pattern.rotation":    "Rotation",
  "area.pattern.rotation.tooltip": "Turns the whole pattern: the way chevrons point, or the direction of stripes. 0 = automatic. Step 15 · Shift: 60 · Ctrl: 1",
  "area.pattern.reset":       "Reset pattern to default",

  // Area fill styles (indexes match the C# kStyleSurfaceNames)
  "areaStyle.0":              "Concrete",
  "areaStyle.1":              "Junction box",
  "areaStyle.2":              "White stripes",
  "areaStyle.3":              "White stripes, sparse",
  "areaStyle.4":              "Yellow stripes",
  "areaStyle.5":              "Green bike lane",
  "areaStyle.6":              "Red bus lane",
  "areaStyle.14":             "Asphalt (G87 VA)",
  "areaStyle.15":             "Grass",
  "areaStyle.17":             "Grass, dark",
  "areaStyle.18":             "Sand",
  "areaStyle.19":             "Pavement",
  "areaStyle.20":             "Tiles 1",
  "areaStyle.21":             "Tiles 2",
  "areaStyle.22":             "Tiles 3",
  "areaStyle.23":             "White chevrons",
  "areaStyle.24":             "Yellow chevrons",
  "areaStyle.25":             "Junction box, adjustable",
  "areaStyle.26":             "White stripes, adjustable",
  "areaStyle.27":             "White stripes, sparse, adjustable",
  "areaStyle.28":             "Yellow stripes, adjustable",

  // Full node reset
  "node.reset":               "Reset all markings",
  "node.reset.short":         "Reset",
  "node.reset.confirm":       "Confirm",
  "node.reset.ask":           "Reset all markings here?",
  "node.reset.tooltip":       "Delete every line and area on this node and bring back the game's own markings.",

  // Hotkey hints footer
  "hotkeys.title":            "Hotkeys",
  "hotkeys.toggle":           "toggle tool",
  "hotkeys.cycleLine":        "next line style",
  "hotkeys.cycleArea":        "next area fill",
  "hotkeys.areaMode":         "area mode",
  "hotkeys.rmb":              "RMB",
  "hotkeys.rmb.desc":         "undo point / cancel",
  "hotkeys.esc":              "Esc",
  "hotkeys.esc.desc":         "step back",

  // Vanilla markings toggle
  "vanilla.hide":             "Hide vanilla markings",
  "vanilla.show":             "Show vanilla markings",
  "vanilla.tooltip":          "Drawing a line automatically hides the game's markings at ordinary junctions. Use this switch to hide them on roundabouts or before drawing any lines.",

  // Line row
  "line.title":               "Line #{n}",
  "line.segCount":            "{visible}/{total}",
  "line.delete":              "Delete line",
  "line.delete.confirm":      "Delete line #{n}? This cannot be undone.",
  "line.delete.cancel":       "Cancel",
  "line.delete.confirm.btn":  "Delete",
  "line.curvature":           "Curvature",
  "line.curvature.tooltip":   "Bend of the line: 0% = straight, 50% = default arc, 100% = maximum roundness",
  "line.curvature.reset":     "Reset to the default 50%",
  "line.curvature.step":      "Step 1 · Shift: 10 · Ctrl: 5",

  // Segment row
  "segment.label":            "Segment {n}",
  "segment.length":           "{m}m",
  "segment.hide.tooltip":     "Hide segment",
  "segment.show.tooltip":     "Show segment",

  // Styles
  "style.solid":              "Solid",
  "style.dashed":             "Dashed",
  "style.g87Solid":           "G87 Solid",
  "style.g87Dashed":          "G87 Dashed",
  "style.doubleSolid":        "Double Solid",
  "style.dashedDense":        "Dashed, short",
  "style.dashedLong":         "Dashed, long",
  "style.g87Yellow":          "G87 Yellow",
  "style.g87YellowDashed":    "G87 Yellow Dashed",
  "style.curb":               "Curb",
  "style.yellowSolid":        "Yellow solid",
  "style.yellowDashed":       "Yellow dashed",
  "style.yellowDoubleSolid":  "Yellow double solid",
  "style.yellowSolidDashed":  "Yellow solid + dashed",
  "style.unknown":            "?",
} as const;

type LocaleDict = { readonly [K in keyof typeof enUS]: string };

const ruRU: LocaleDict = {
  // Toolbar
  "toolbar.toggle.label":     "Дорожная разметка",
  "toolbar.toggle.tooltip":   "Включить инструмент разметки TownRoadLane (Ctrl+M)",

  // Panel chrome
  "panel.appTitle":           "Дорожная разметка",
  "panel.title":              "Узел #{n}",
  "panel.close.tooltip":      "Закрыть инструмент разметки",
  "panel.undo.tooltip":       "Отменить (Ctrl+Z)",
  "panel.redo.tooltip":       "Повторить (Ctrl+Y)",
  "panel.hint.selectNode":    "Кликните по перекрёстку на карте, чтобы редактировать его разметку.",
  "panel.error.title":        "Ошибка панели",
  "panel.error.retry":        "Повторить",

  // Tool status (MarkingNodeToolSystem.State)
  "status.line.first":        "Кликните первую точку линии",
  "status.line.second":       "Кликните вторую точку — линия завершится",
  "status.area":              "Режим области — точек: {n}",

  // Section headers
  "section.drawing":          "Рисование",
  "section.node":             "Перекрёсток",

  // Node block
  "node.vanilla.label":       "Ванильная разметка",

  // Mode switch
  "mode.lines":               "Линии",
  "mode.area":                "Область",
  "mode.lines.tooltip":       "Рисование линий разметки между точками",
  "mode.area.tooltip":        "Заливка полигона по опорным точкам (островки безопасности, штриховка)",

  // Area draft (AreaSelecting)
  "area.draft.hint.add":      "ЛКМ — добавить точку",
  "area.draft.hint.undo":     "ПКМ — убрать последнюю точку",
  "area.draft.hint.close":    "Клик по первой точке — замкнуть (нужно 3+)",
  "area.draft.cancel":        "Отменить область",
  "area.draft.start":         "Нарисовать новую область",

  // Next-object style pickers
  "next.lineStyle":           "Стиль новой линии",
  "next.lineStyle.tooltip":   "Стиль СЛЕДУЮЩЕЙ линии, которую вы проведёте (хоткей Y листает по кругу)",
  "next.areaStyle":           "Заливка новой области",
  "next.areaStyle.tooltip":   "Заливка СЛЕДУЮЩЕЙ замкнутой области (хоткей U листает по кругу). Асфальту нужен отдельный мод «G87 Vanilla Asphalt Pavement» (G87 VA); недоступные стили откатываются к бетону. Звёздочка закрепляет любимые стили наверху.",

  // Sections
  "section.lines":            "Линии",
  "section.areas":            "Области",
  "list.lines.empty":         "На этом перекрёстке пока нет линий. Кликните по двум точкам, чтобы провести линию.",
  "list.areas.empty":         "На этом перекрёстке пока нет областей.",

  // Area rows
  "area.title":               "Область #{n}",
  "area.pieces":              "{visible}/{total}",
  "area.meta.vertices":       "{n} тчк",
  "area.hide.tooltip":        "Скрыть область",
  "area.show.tooltip":        "Показать область",
  "area.delete":              "Удалить область",
  "area.style":               "Стиль заливки",
  "area.pattern.thickness":   "Толщина",
  "area.pattern.thickness.tooltip": "Ширина каждой полосы. Шаг 5 · Shift: 20 · Ctrl: 1",
  "area.pattern.spacing":     "Интервал",
  "area.pattern.spacing.tooltip": "Промежуток между полосами. Шаг 5 · Shift: 20 · Ctrl: 1",
  "area.pattern.angle":       "Угол",
  "area.pattern.angle.tooltip": "Полосы: угол к самой длинной стороне. Шевроны: острота угла.",
  "area.pattern.opacity":     "Непрозрачность",
  "area.pattern.opacity.tooltip": "Плотность краски, шаг 20%. Меньше — более стёртая.",
  "area.pattern.rotation":    "Поворот",
  "area.pattern.rotation.tooltip": "Поворачивает весь узор: направление шевронов или полос. 0 — автоматически. Шаг 15 · Shift: 60 · Ctrl: 1",
  "area.pattern.reset":       "Сбросить узор",

  // Area fill styles (indexes match the C# kStyleSurfaceNames)
  "areaStyle.0":              "Бетон",
  "areaStyle.1":              "Вафельная разметка",
  "areaStyle.2":              "Белая штриховка",
  "areaStyle.3":              "Белая штриховка, редкая",
  "areaStyle.4":              "Жёлтая штриховка",
  "areaStyle.5":              "Зелёная велополоса",
  "areaStyle.6":              "Красная автобусная полоса",
  "areaStyle.14":             "Асфальт (G87 VA)",
  "areaStyle.15":             "Трава",
  "areaStyle.17":             "Трава тёмная",
  "areaStyle.18":             "Песок",
  "areaStyle.19":             "Тротуарная плитка",
  "areaStyle.20":             "Плитка 1",
  "areaStyle.21":             "Плитка 2",
  "areaStyle.22":             "Плитка 3",
  "areaStyle.23":             "Белые шевроны",
  "areaStyle.24":             "Жёлтые шевроны",
  "areaStyle.25":             "Вафельная разметка, настраиваемая",
  "areaStyle.26":             "Белая штриховка, настраиваемая",
  "areaStyle.27":             "Белая штриховка, редкая, настраиваемая",
  "areaStyle.28":             "Жёлтая штриховка, настраиваемая",

  // Full node reset
  "node.reset":               "Сбросить всю разметку",
  "node.reset.short":         "Сброс",
  "node.reset.confirm":       "Да",
  "node.reset.ask":           "Сбросить всю разметку здесь?",
  "node.reset.tooltip":       "Удаляет все линии и области на этом узле и возвращает штатную разметку игры.",

  // Hotkey hints footer
  "hotkeys.title":            "Горячие клавиши",
  "hotkeys.toggle":           "вкл/выкл инструмент",
  "hotkeys.cycleLine":        "стиль новой линии",
  "hotkeys.cycleArea":        "заливка новой области",
  "hotkeys.areaMode":         "режим области",
  "hotkeys.rmb":              "ПКМ",
  "hotkeys.rmb.desc":         "убрать точку / отмена",
  "hotkeys.esc":              "Esc",
  "hotkeys.esc.desc":         "шаг назад",

  // Vanilla markings toggle
  "vanilla.hide":             "Скрыть ванильную разметку",
  "vanilla.show":             "Показать ванильную разметку",
  "vanilla.tooltip":          "На обычном перекрёстке первая нарисованная линия скрывает штатную разметку. На кольце или до добавления линий её можно скрыть этим переключателем.",

  // Line row
  "line.title":               "Линия #{n}",
  "line.segCount":            "{visible}/{total}",
  "line.delete":              "Удалить линию",
  "line.delete.confirm":      "Удалить линию #{n}? Действие нельзя отменить.",
  "line.delete.cancel":       "Отмена",
  "line.delete.confirm.btn":  "Удалить",
  "line.curvature":           "Кривизна",
  "line.curvature.tooltip":   "Изгиб линии: 0% — прямая, 50% — стандартная дуга, 100% — максимальное скругление",
  "line.curvature.reset":     "Вернуть стандартные 50%",
  "line.curvature.step":      "Шаг 1 · Shift: 10 · Ctrl: 5",

  // Segment row
  "segment.label":            "Сегмент {n}",
  "segment.length":           "{m} м",
  "segment.hide.tooltip":     "Скрыть сегмент",
  "segment.show.tooltip":     "Показать сегмент",

  // Styles
  "style.solid":              "Сплошная",
  "style.dashed":             "Пунктир",
  "style.g87Solid":           "G87 Сплошная",
  "style.g87Dashed":          "G87 Пунктир",
  "style.doubleSolid":        "Двойная сплошная",
  "style.dashedDense":        "Пунктир, короткий",
  "style.dashedLong":         "Пунктир, длинный",
  "style.g87Yellow":          "G87 Жёлтая",
  "style.g87YellowDashed":    "G87 Жёлтый пунктир",
  "style.curb":               "Бордюр",
  "style.yellowSolid":        "Жёлтая сплошная",
  "style.yellowDashed":       "Жёлтый пунктир",
  "style.yellowDoubleSolid":  "Двойная жёлтая",
  "style.yellowSolidDashed":  "Жёлтая сплошная + пунктир",
  "style.unknown":            "?",
};

const ptBR: LocaleDict = {
  // Toolbar
  "toolbar.toggle.label":     "Town Road Lane",
  "toolbar.toggle.tooltip":   "Alternar a ferramenta de marcação do Town Road Lane (Ctrl+M)",

  // Panel chrome
  "panel.appTitle":           "Marcações viárias",
  "panel.title":              "Nó #{n}",
  "panel.close.tooltip":      "Fechar a ferramenta de marcação",
  "panel.undo.tooltip":       "Desfazer (Ctrl+Z)",
  "panel.redo.tooltip":       "Refazer (Ctrl+Y)",
  "panel.hint.selectNode":    "Clique em um cruzamento no mapa para editar as marcações.",
  "panel.error.title":        "Erro do painel",
  "panel.error.retry":        "Tentar de novo",

  // Tool status (MarkingNodeToolSystem.State)
  "status.line.first":        "Clique no primeiro ponto da linha",
  "status.line.second":       "Clique no segundo ponto para concluir a linha",
  "status.area":              "Modo de área — pontos colocados: {n}",

  // Section headers
  "section.drawing":          "Desenho",
  "section.node":             "Cruzamento",

  // Node block
  "node.vanilla.label":       "Marcações do jogo",

  // Mode switch
  "mode.lines":               "Linhas",
  "mode.area":                "Área",
  "mode.lines.tooltip":       "Desenhar linhas de marcação entre os pontos",
  "mode.area.tooltip":        "Preencher um polígono entre os pontos-âncora (ilhas de canalização, hachuras)",

  // Area draft (AreaSelecting)
  "area.draft.hint.add":      "Botão esquerdo — adicionar um ponto",
  "area.draft.hint.undo":     "Botão direito — remover o último ponto",
  "area.draft.hint.close":    "Clique de novo no primeiro ponto para fechar (precisa de 3 ou mais)",
  "area.draft.cancel":        "Cancelar área",
  "area.draft.start":         "Desenhar uma nova área",

  // Next-object style pickers
  "next.lineStyle":           "Estilo da nova linha",
  "next.lineStyle.tooltip":   "Estilo da PRÓXIMA linha que você desenhar (a tecla Y percorre a lista)",
  "next.areaStyle":           "Preenchimento da nova área",
  "next.areaStyle.tooltip":   "Preenchimento da PRÓXIMA área fechada (a tecla U percorre a lista). O asfalto precisa do mod separado \"G87 Vanilla Asphalt Pavement\" (G87 VA); preenchimentos ausentes são substituídos por concreto. A estrela fixa os favoritos no topo.",

  // Sections
  "section.lines":            "Linhas",
  "section.areas":            "Áreas",
  "list.lines.empty":         "Ainda não há linhas neste cruzamento. Clique em dois pontos para desenhar uma.",
  "list.areas.empty":         "Ainda não há áreas neste cruzamento.",

  // Area rows
  "area.title":               "Área #{n}",
  "area.pieces":              "{visible}/{total}",
  "area.meta.vertices":       "{n} pts",
  "area.hide.tooltip":        "Ocultar área",
  "area.show.tooltip":        "Mostrar área",
  "area.delete":              "Excluir área",
  "area.style":               "Estilo do preenchimento",
  "area.pattern.thickness":   "Espessura",
  "area.pattern.thickness.tooltip": "Largura de cada barra pintada. Passo 5 · Shift: 20 · Ctrl: 1",
  "area.pattern.spacing":     "Espaçamento",
  "area.pattern.spacing.tooltip": "Distância entre duas barras. Passo 5 · Shift: 20 · Ctrl: 1",
  "area.pattern.angle":       "Ângulo",
  "area.pattern.angle.tooltip": "Hachuras: ângulo em relação à borda mais longa. Chevrons: quão fechado é o V.",
  "area.pattern.opacity":     "Opacidade",
  "area.pattern.opacity.tooltip": "Quão sólida é a tinta, em passos de 20%. Valores menores parecem desgastados.",
  "area.pattern.rotation":    "Rotação",
  "area.pattern.rotation.tooltip": "Gira o padrão inteiro: para onde apontam os chevrons ou a direção das hachuras. 0 = automático. Passo 15 · Shift: 60 · Ctrl: 1",
  "area.pattern.reset":       "Redefinir o padrão do preenchimento",

  // Area fill styles (indexes match the C# kStyleSurfaceNames)
  "areaStyle.0":              "Concreto",
  "areaStyle.1":              "Caixa de cruzamento",
  "areaStyle.2":              "Hachura branca",
  "areaStyle.3":              "Hachura branca, esparsa",
  "areaStyle.4":              "Hachura amarela",
  "areaStyle.5":              "Ciclovia verde",
  "areaStyle.6":              "Faixa de ônibus vermelha",
  "areaStyle.14":             "Asfalto (G87 VA)",
  "areaStyle.15":             "Grama",
  "areaStyle.17":             "Grama escura",
  "areaStyle.18":             "Areia",
  "areaStyle.19":             "Pavimento",
  "areaStyle.20":             "Ladrilho 1",
  "areaStyle.21":             "Ladrilho 2",
  "areaStyle.22":             "Ladrilho 3",
  "areaStyle.23":             "Chevrons brancos",
  "areaStyle.24":             "Chevrons amarelos",
  "areaStyle.25":             "Caixa de cruzamento, ajustável",
  "areaStyle.26":             "Hachura branca, ajustável",
  "areaStyle.27":             "Hachura branca, esparsa, ajustável",
  "areaStyle.28":             "Hachura amarela, ajustável",

  // Full node reset
  "node.reset":               "Redefinir todas as marcações",
  "node.reset.short":         "Redefinir",
  "node.reset.confirm":       "Confirmar",
  "node.reset.ask":           "Redefinir todas as marcações aqui?",
  "node.reset.tooltip":       "Apaga todas as linhas e áreas deste nó e devolve as marcações do jogo.",

  // Hotkey hints footer
  "hotkeys.title":            "Atalhos",
  "hotkeys.toggle":           "alternar ferramenta",
  "hotkeys.cycleLine":        "próximo estilo de linha",
  "hotkeys.cycleArea":        "próximo preenchimento",
  "hotkeys.areaMode":         "modo de área",
  "hotkeys.rmb":              "Direito",
  "hotkeys.rmb.desc":         "desfazer ponto / cancelar",
  "hotkeys.esc":              "Esc",
  "hotkeys.esc.desc":         "voltar um passo",

  // Vanilla markings toggle
  "vanilla.hide":             "Ocultar marcações do jogo",
  "vanilla.show":             "Mostrar marcações do jogo",
  "vanilla.tooltip":          "Suprime as marcações do próprio jogo neste cruzamento. Nós com linhas desenhadas já as ocultam; este interruptor funciona mesmo sem linhas.",

  // Line row
  "line.title":               "Linha #{n}",
  "line.segCount":            "{visible}/{total}",
  "line.delete":              "Excluir linha",
  "line.delete.confirm":      "Excluir a linha #{n}? Isso não pode ser desfeito.",
  "line.delete.cancel":       "Cancelar",
  "line.delete.confirm.btn":  "Excluir",
  "line.curvature":           "Curvatura",
  "line.curvature.tooltip":   "Curva da linha: 0% = reta, 50% = arco padrão, 100% = arredondamento máximo",
  "line.curvature.reset":     "Voltar ao padrão de 50%",
  "line.curvature.step":      "Passo 1 · Shift: 10 · Ctrl: 5",

  // Segment row
  "segment.label":            "Segmento {n}",
  "segment.length":           "{m} m",
  "segment.hide.tooltip":     "Ocultar segmento",
  "segment.show.tooltip":     "Mostrar segmento",

  // Styles
  "style.solid":              "Contínua",
  "style.dashed":             "Tracejada",
  "style.g87Solid":           "G87 contínua",
  "style.g87Dashed":          "G87 tracejada",
  "style.doubleSolid":        "Contínua dupla",
  "style.dashedDense":        "Tracejada, curta",
  "style.dashedLong":         "Tracejada, longa",
  "style.g87Yellow":          "G87 amarela",
  "style.g87YellowDashed":    "G87 amarela tracejada",
  "style.curb":               "Meio-fio",
  "style.yellowSolid":        "Amarela contínua",
  "style.yellowDashed":       "Amarela tracejada",
  "style.yellowDoubleSolid":  "Amarela contínua dupla",
  "style.yellowSolidDashed":  "Amarela contínua + tracejada",
  "style.unknown":            "?",
};

export const STRINGS = {
  "en-US": enUS,
  "ru-RU": ruRU,
  "pt-BR": ptBR,
} as const;

export type Locale = keyof typeof STRINGS;
export type StringKey = keyof typeof enUS;

export const DEFAULT_LOCALE: Locale = "en-US";

// Maps a CS2 locale code (en-US, de-DE, ...) to a shipped locale: exact match first, then
// any locale with the same base language, then en-US.
export const resolveLocale = (raw: string | null | undefined): Locale => {
  if (!raw) return DEFAULT_LOCALE;
  if (raw in STRINGS) return raw as Locale;
  const base = raw.split("-")[0];
  for (const code of Object.keys(STRINGS) as Locale[]) {
    if (code.startsWith(base + "-")) return code;
  }
  return DEFAULT_LOCALE;
};
