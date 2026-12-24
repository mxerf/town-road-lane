using System.Collections.Generic;
using Colossal;
using TownRoadLane.Components;

namespace TownRoadLane.Localization
{
    // Simplified Chinese (zh-HANS) strings, translated from the en-US source.
    public class LocaleZH : IDictionarySource
    {
        private readonly TownRoadLaneSetting _setting;
        public LocaleZH(TownRoadLaneSetting setting) { _setting = setting; }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { _setting.GetSettingsLocaleID(), "Town Road Lane" },
                { _setting.GetOptionTabLocaleID(TownRoadLaneSetting.kSection), "主要" },

                { _setting.GetOptionGroupLocaleID(TownRoadLaneSetting.kEdgeGroup), "路缘侧边线" },
                { _setting.GetOptionGroupLocaleID(TownRoadLaneSetting.kParkingGroup), "路边停车标线" },
                { _setting.GetOptionGroupLocaleID(TownRoadLaneSetting.kAutoGroup), "路口自动标线" },
                { _setting.GetOptionGroupLocaleID(TownRoadLaneSetting.kSegmentGroup), "标线编辑器——线段拆分" },
                { _setting.GetOptionGroupLocaleID(TownRoadLaneSetting.kSegmentDevGroup), "线段拆分——微调" },
                { _setting.GetOptionGroupLocaleID(TownRoadLaneSetting.kKeybindGroup), "快捷键" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.EdgeLineEnabled)), "城市道路边线" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.EdgeLineEnabled)), "像高速公路一样，为普通城市道路（3 米车道）添加路缘侧边线。重启游戏后生效。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.EdgeLineStyle)), "边线样式" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.EdgeLineStyle)), "仅用于自动路缘侧边线的样式，用标线工具画的线保留各自样式。“G87”选项需要 [G87] Road Markings mod，未安装时回退为原版样式。重启游戏后生效。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.YellowLeftLineEnabled)), "左侧黄色边线（美式）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.YellowLeftLineEnabled)), "在北美主题城市中，单行道和分隔道路的左侧（中央分隔带一侧）边缘会画黄色边线，与美国道路标线一致；白色边线仍在路缘一侧。欧洲主题城市不受影响。重启游戏后生效。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.ParkingMarkingsEnabled)), "标出路边停车区" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.ParkingMarkingsEnabled)), "沿路边平行停车区画一条线，并在每段两端画短横线。没有 Parking Lane 2 子车道的道路（单行三车道、非对称变体）不画标线，覆盖范围与 v1.1 相同。重启游戏后生效。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.ParkingLineStyle)), "停车线样式" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.ParkingLineStyle)), "沿停车区绘制的纵向线。“G87”选项需要 [G87] Road Markings mod。重启游戏后生效。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.ParkingEndStyle)), "停车区端线样式" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.ParkingEndStyle)), "停车区起点和终点的垂直短线。“无”表示不画端线。“G87”选项需要 [G87] Road Markings mod。重启游戏后生效。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.AutoMarkingDefaultLevel)), "默认级别" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.AutoMarkingDefaultLevel)),
                    "面板中“标注路口”按钮使用的级别。任何路口都可以在面板中切换到其他级别。城市不会被自动标注。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.AutoMarkingSync)), "车道变化时重新绘制" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.AutoMarkingSync)),
                    "用自动标线按钮标注的路口，在车道发生变化时会重新绘制：例如重建道路，或在 Traffic 模组中修改车道连接和优先级之后。没有 Traffic 也能使用。手动修改过自动标线的路口不会被改动。重新开启后，期间变化过的路口会一并更新。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.SegmentMinLengthM)), "最小线段长度（米）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.SegmentMinLengthM)), "画出的线相交时会被拆分成线段（每段可单独隐藏或改样式）。短于此值的线段会并入相邻线段。数值越低，密集标线拆得越细；越高，擦边线产生的碎段越少。默认 1.0 米。路口下次编辑标线时生效，重新载入存档后全部生效。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.SegmentAnchorDeadZoneM)), "锚点周围死区（米）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.SegmentAnchorDeadZoneM)), "距线端点小于此距离的交点不会拆分线条。从同一锚点出发的线在开头一两米会重叠，没有死区就会产生多余的微小线段。数值越低，越靠近锚点也允许拆分；越高，锚点附近越稳定。默认 2.0 米。路口下次编辑标线时生效，重新载入存档后全部生效。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.SegmentMinCrossingAngleDeg)), "最小相交角度（°）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.SegmentMinCrossingAngleDeg)), "两条线以小于此角度相交时视为擦边而非相交，不拆分。设为 0° 时任何接触都会拆分，近乎平行的线可能产生大量微小线段。默认 8°。路口下次编辑标线时生效，重新载入存档后全部生效。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.SegmentHitClusterM)), "交点合并半径（米）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.SegmentHitClusterM)), "小角度相交会产生多个几乎重合的交点，此半径内的交点会合并为一个拆分点。数值越低，越多近似重复的交点会各自拆分。默认 1.5 米。路口下次编辑标线时生效，重新载入存档后全部生效。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.ActivateMarkingTool)), "启用标线工具" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.ActivateMarkingTool)), "开关逐路口标线自定义工具。与下方快捷键作用相同，但始终有效（按钮不会被其他 mod 拦截）。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.ToggleMarkingToolBinding)), "切换标线工具（快捷键）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.ToggleMarkingToolBinding)), "启用或停用逐路口标线自定义工具。默认 Ctrl+M。如果快捷键无效（被其他 mod 拦截），请使用上方按钮。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.CycleMarkingStyleBinding)), "切换标线样式（快捷键）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.CycleMarkingStyleBinding)), "标线工具启用时，依次切换 实线 → 虚线 → ……所选样式用于你画的下一条线。默认 Y。端点圆点的颜色表示当前样式。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.EnterAreaModeBinding)), "开始绘制区域多边形（快捷键）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.EnterAreaModeBinding)), "选中路口后进入多边形区域模式：点击锚点构成填充区域。再按一次该键或 Esc 取消。默认 A。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.CycleAreaStyleBinding)), "切换区域样式（快捷键）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.CycleAreaStyleBinding)), "标线工具启用时，循环切换下一个闭合区域的填充样式。默认 U。若缺少所需的 G87 资源包，其填充将改用混凝土。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.UndoMarkingBinding)), "撤销标线编辑（快捷键）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.UndoMarkingBinding)), "标线工具启用时，撤销对所选路口的最后一次更改：画出或删除的线条、闭合的区域、样式、曲率或图案的更改、删除或重置。正在绘制区域时，会先移除最后放置的点。每个路口最多可撤销 50 步；撤销历史不随城市存档保存。默认 Ctrl+Z。" },

                { _setting.GetOptionLabelLocaleID(nameof(TownRoadLaneSetting.RedoMarkingBinding)), "重做标线编辑（快捷键）" },
                { _setting.GetOptionDescLocaleID(nameof(TownRoadLaneSetting.RedoMarkingBinding)), "标线工具启用时，重新应用所选路口上最近一次撤销的更改。做出新的更改会清空可重做的步骤。默认 Ctrl+Y。" },

                { _setting.GetEnumValueLocaleID(AutoMarkingLevel.Simple), "简单" },
                { _setting.GetEnumValueLocaleID(AutoMarkingLevel.Guided), "带引导线" },
                { _setting.GetEnumValueLocaleID(AutoMarkingLevel.Detailed), "详细" },
                { _setting.GetEnumValueLocaleID(AutoMarkingLevel.Islands), "带导流岛" },
                { _setting.GetEnumValueLocaleID(AutoMarkingLevel.Auto), "自动（测试）" },

                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.EdgeLineStyleEnum.WhiteSolid), "白色实线" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.EdgeLineStyleEnum.WhiteSolidThick), "白色实线（粗）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.EdgeLineStyleEnum.WhiteDashed), "白色虚线" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.EdgeLineStyleEnum.YellowSolid), "黄色实线" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.EdgeLineStyleEnum.WhiteSolid_G87), "白色实线（G87）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.EdgeLineStyleEnum.WhiteDashed_G87), "白色虚线（G87）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.EdgeLineStyleEnum.YellowSolid_G87), "黄色实线（G87）" },

                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.WhiteDashedDense), "白色虚线（密）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.WhiteDashed), "白色虚线" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.WhiteSolid), "白色实线" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.YellowDashed), "黄色虚线" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.YellowSolid), "黄色实线" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.WhiteSolid_G87), "白色实线（G87）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.WhiteDashed_G87), "白色虚线（G87）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.YellowSolid_G87), "黄色实线（G87）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.YellowDashed_G87), "黄色虚线（G87）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.BlueSolid_G87), "蓝色实线（G87）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.BlueDashed_G87), "蓝色虚线（G87）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.WhiteDashedShort), "白色短虚线" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingLineStyleEnum.YellowDashedShort), "黄色短虚线" },

                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingEndStyleEnum.None), "无" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingEndStyleEnum.WhiteSolid), "白色实线" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingEndStyleEnum.WhiteSolidThick), "白色实线（粗）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingEndStyleEnum.WhiteTerminal_G87), "白色端线（G87）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingEndStyleEnum.YellowTerminal_G87), "黄色端线（G87）" },
                { _setting.GetEnumValueLocaleID(TownRoadLaneSetting.ParkingEndStyleEnum.BlueSolid_G87), "蓝色实线（G87）" },
            };
        }

        public void Unload() { }
    }
}
