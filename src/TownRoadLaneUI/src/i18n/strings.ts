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
  "vanilla.tooltip":          "Em cruzamentos comuns, desenhar uma linha oculta automaticamente as marcações do jogo. Use esta opção para ocultá-las em rotatórias ou antes de desenhar qualquer linha.",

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

const zhHANS: LocaleDict = {
  // Toolbar
  "toolbar.toggle.label":     "Town Road Lane",
  "toolbar.toggle.tooltip":   "切换 TownRoadLane 标线工具（Ctrl+M）",

  // Panel chrome
  "panel.appTitle":           "道路标线",
  "panel.title":              "路口 #{n}",
  "panel.close.tooltip":      "关闭标线工具",
  "panel.undo.tooltip":       "撤销（Ctrl+Z）",
  "panel.redo.tooltip":       "重做（Ctrl+Y）",
  "panel.hint.selectNode":    "点击地图上的路口以编辑其标线。",
  "panel.error.title":        "面板出错",
  "panel.error.retry":        "重试",

  // Tool status (MarkingNodeToolSystem.State)
  "status.line.first":        "点击线条的第一个点",
  "status.line.second":       "点击第二个点完成线条",
  "status.area":              "区域模式——已放置点数：{n}",

  // Section headers
  "section.drawing":          "绘制",
  "section.node":             "路口",

  // Node block
  "node.vanilla.label":       "原版标线",

  // Mode switch
  "mode.lines":               "线条",
  "mode.area":                "区域",
  "mode.lines.tooltip":       "在端点圆点之间绘制标线",
  "mode.area.tooltip":        "在锚点之间填充多边形（安全岛、斜纹区）",

  // Area draft (AreaSelecting)
  "area.draft.hint.add":      "左键——添加点",
  "area.draft.hint.undo":     "右键——移除最后一个点",
  "area.draft.hint.close":    "再次点击第一个点闭合（至少 3 个点）",
  "area.draft.cancel":        "取消区域",
  "area.draft.start":         "绘制新区域",

  // Next-object style pickers
  "next.lineStyle":           "新线条样式",
  "next.lineStyle.tooltip":   "应用于你画的下一条线的样式（按 Y 切换）",
  "next.areaStyle":           "新区域填充",
  "next.areaStyle.tooltip":   "应用于你闭合的下一个区域的填充（按 U 切换）。沥青需要单独的“G87 Vanilla Asphalt Pavement”mod（G87 VA），缺少的填充会回退为混凝土。用星标置顶常用样式。",

  // Sections
  "section.lines":            "线条",
  "section.areas":            "区域",
  "list.lines.empty":         "此路口还没有线条。点击两个端点圆点即可画线。",
  "list.areas.empty":         "此路口还没有区域。",

  // Area rows
  "area.title":               "区域 #{n}",
  "area.pieces":              "{visible}/{total}",
  "area.meta.vertices":       "{n} 个点",
  "area.hide.tooltip":        "隐藏区域",
  "area.show.tooltip":        "显示区域",
  "area.delete":              "删除区域",
  "area.style":               "填充样式",
  "area.pattern.thickness":   "粗细",
  "area.pattern.thickness.tooltip": "每道条纹的宽度。步长 5 · Shift：20 · Ctrl：1",
  "area.pattern.spacing":     "间距",
  "area.pattern.spacing.tooltip": "两道条纹之间的间隙。步长 5 · Shift：20 · Ctrl：1",
  "area.pattern.angle":       "角度",
  "area.pattern.angle.tooltip": "斜纹：与最长边的夹角。人字纹：V 形的尖锐程度。",
  "area.pattern.opacity":     "不透明度",
  "area.pattern.opacity.tooltip": "油漆的浓淡，每档 20%。数值越低越显磨损。",
  "area.pattern.rotation":    "旋转",
  "area.pattern.rotation.tooltip": "旋转整个图案：人字纹的朝向或斜纹的方向。0 = 自动。步长 15 · Shift：60 · Ctrl：1",
  "area.pattern.reset":       "将图案恢复默认",

  // Area fill styles (indexes match the C# kStyleSurfaceNames)
  "areaStyle.0":              "混凝土",
  "areaStyle.1":              "网状线",
  "areaStyle.2":              "白色斜纹",
  "areaStyle.3":              "白色斜纹（疏）",
  "areaStyle.4":              "黄色斜纹",
  "areaStyle.5":              "绿色自行车道",
  "areaStyle.6":              "红色公交道",
  "areaStyle.14":             "沥青（G87 VA）",
  "areaStyle.15":             "草地",
  "areaStyle.17":             "草地（深色）",
  "areaStyle.18":             "沙地",
  "areaStyle.19":             "铺装",
  "areaStyle.20":             "地砖 1",
  "areaStyle.21":             "地砖 2",
  "areaStyle.22":             "地砖 3",
  "areaStyle.23":             "白色人字纹",
  "areaStyle.24":             "黄色人字纹",
  "areaStyle.25":             "网状线（可调）",
  "areaStyle.26":             "白色斜纹（可调）",
  "areaStyle.27":             "白色斜纹（疏，可调）",
  "areaStyle.28":             "黄色斜纹（可调）",

  // Full node reset
  "node.reset":               "重置所有标线",
  "node.reset.short":         "重置",
  "node.reset.confirm":       "确认",
  "node.reset.ask":           "重置此处的所有标线？",
  "node.reset.tooltip":       "删除此路口上的所有线条和区域，恢复游戏原版标线。",

  // Hotkey hints footer
  "hotkeys.title":            "快捷键",
  "hotkeys.toggle":           "切换工具",
  "hotkeys.cycleLine":        "下一种线条样式",
  "hotkeys.cycleArea":        "下一种区域填充",
  "hotkeys.areaMode":         "区域模式",
  "hotkeys.rmb":              "右键",
  "hotkeys.rmb.desc":         "撤销点 / 取消",
  "hotkeys.esc":              "Esc",
  "hotkeys.esc.desc":         "返回上一步",

  // Vanilla markings toggle
  "vanilla.hide":             "隐藏原版标线",
  "vanilla.show":             "显示原版标线",
  "vanilla.tooltip":          "在普通路口，绘制第一条线会自动隐藏游戏自带标线。在环岛上或绘制任何线之前，可用此开关隐藏它们。",

  // Line row
  "line.title":               "线条 #{n}",
  "line.segCount":            "{visible}/{total}",
  "line.delete":              "删除线条",
  "line.delete.confirm":      "删除线条 #{n}？此操作无法撤销。",
  "line.delete.cancel":       "取消",
  "line.delete.confirm.btn":  "删除",
  "line.curvature":           "曲率",
  "line.curvature.tooltip":   "线条弯曲程度：0% = 直线，50% = 默认弧线，100% = 最圆",
  "line.curvature.reset":     "恢复默认 50%",
  "line.curvature.step":      "步长 1 · Shift：10 · Ctrl：5",

  // Segment row
  "segment.label":            "线段 {n}",
  "segment.length":           "{m} 米",
  "segment.hide.tooltip":     "隐藏线段",
  "segment.show.tooltip":     "显示线段",

  // Styles
  "style.solid":              "实线",
  "style.dashed":             "虚线",
  "style.g87Solid":           "G87 实线",
  "style.g87Dashed":          "G87 虚线",
  "style.doubleSolid":        "双实线",
  "style.dashedDense":        "短虚线",
  "style.dashedLong":         "长虚线",
  "style.g87Yellow":          "G87 黄线",
  "style.g87YellowDashed":    "G87 黄色虚线",
  "style.curb":               "路缘",
  "style.yellowSolid":        "黄色实线",
  "style.yellowDashed":       "黄色虚线",
  "style.yellowDoubleSolid":  "黄色双实线",
  "style.yellowSolidDashed":  "黄色虚实线",
  "style.unknown":            "?",
};

export const STRINGS = {
  "en-US": enUS,
  "ru-RU": ruRU,
  "pt-BR": ptBR,
  "zh-HANS": zhHANS,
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
