using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private static bool areaPreviewFoldout = true;
        private static readonly Dictionary<string, uint> areaPreviewSeeds = new Dictionary<string, uint>(StringComparer.Ordinal);
        private static readonly Dictionary<string, int> areaPreviewFormulaCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private static GUIStyle areaPreviewBadgeStyle;
        private static GUIStyle areaPreviewLegendStyle;
        private static readonly string[] AreaCenterModeLabels =
        {
            "按基准角色或选目标规则",
            "以上游采样位置 / 命中接触点为中心（二次散射）"
        };

        private static readonly string[] AreaRuleMultiTargetLabels =
        {
            "围绕规则选出的每个目标各自采样一套",
            "仅围绕选目标规则选出的第 1 个目标采样"
        };

        private static readonly string[] AreaFacingLabels =
        {
            "施放者 → 基准中心水平方向",
            "沿基准对象自身水平朝向",
            "水平朝向参考对象",
            "固定世界正北 (+Z)"
        };

        private static readonly string[] AreaShapeLabels =
        {
            "圆形 / 圆环（外半径 + 可选内半径）",
            "椭圆 / 椭圆环（横向半轴 + 纵向半轴）",
            "扇形 / 扇环（半径 + 张角）",
            "矩形（宽度 + 长度）"
        };

        private static readonly string[] AreaDistributionLabels =
        {
            "均匀随机（支持最小间距防重叠）",
            "等分分层 + 微抖动（视觉分布均匀不扎堆）"
        };

        private static readonly string[] SamplePointFilterLabels =
        {
            "每个位置",
            "指定第 K 个位置",
            "仅最后一个位置（第 N 个）"
        };

        private static readonly string[] DirectPointConsumerLabels =
        {
            "使用节点自身角色 / 规则位置",
            "使用上游采样位置"
        };

        private static readonly string[] ProjectilePointConsumerLabels =
        {
            "不使用采样位置（按原角色挂点与目标）",
            "以该采样位置作为发射口向外射出",
            "从角色发射挂点射向该采样位置（空地落点弹道）",
            "从该采样位置上方偏移处天降砸落"
        };

        internal static bool IsSampledPointAllowedClass(string className) =>
            className is "AreaWarning" or "OriginalSkillVisual" or "Projectile" or "SelectTarget" or "CountTargets" or "PlaySound" or "SampleAreaPoints";

        internal static bool CanAcceptSampledPointParent(Action child)
        {
            if (child == null || !IsSampledPointAllowedClass(child.ClassName)) return false;
            if (child.ClassName == "OriginalSkillVisual")
            {
                int stage = child.IntValues.ElementAtOrDefault(0);
                return stage == 6 || stage == 3;
            }
            return true;
        }

        internal static bool IsSampledPointOnlyParent(Root root, NodeBase parent)
        {
            if (root == null || parent == null || parent is Root) return false;
            var sources = ExecutionSources(root);
            var visited = new HashSet<NodeBase>();
            var pending = new Stack<NodeBase>();
            pending.Push(parent);
            bool foundAnyOrigin = false;
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (!visited.Add(node)) continue;
                if (node is Branch branch)
                {
                    bool pushed = false;
                    foreach (var src in sources[branch.Uid + "#1"])
                    {
                        pending.Push(src);
                        pushed = true;
                    }
                    if (!pushed) return false;
                    continue;
                }
                foundAnyOrigin = true;
                if (node is not Action { ClassName: "SampleAreaPoints" })
                    return false;
            }
            return foundAnyOrigin;
        }

        internal static bool BranchSubtreeAcceptsSampledPoint(Root root, Branch branch)
        {
            if (root == null || branch == null) return true;
            var actions = root.Actions.ToDictionary(a => a.Uid);
            var branches = root.Branchs.ToDictionary(b => b.Uid);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<Branch>();
            pending.Push(branch);
            while (pending.Count > 0)
            {
                var cur = pending.Pop();
                if (!visited.Add(cur.Uid)) continue;
                foreach (var port in cur.outputPort)
                {
                    if (port.Type != "RootOut" && port.Type != "BranchOutAction") continue;
                    foreach (var link in port.uid)
                    {
                        string childUid = link.Split('#')[0];
                        if (actions.TryGetValue(childUid, out var childAction) && !CanAcceptSampledPointParent(childAction))
                            return false;
                        if (branches.TryGetValue(childUid, out var childBranch))
                            pending.Push(childBranch);
                    }
                }
            }
            return true;
        }

        internal static bool IsExclusivelyUnderSampledPoint(Root root, Action action)
        {
            if (root == null || action == null) return false;
            var parents = ExecutionSources(root)[action.Uid + "#0"].ToArray();
            return parents.Length > 0 && parents.All(p => IsSampledPointOnlyParent(root, p));
        }

        internal static bool UsesEffectiveSampledPoint(GraphObject asset, Action action) =>
            asset != null && action != null &&
            action.sampledPointUsage != SampledPointUsageMode.None &&
            HasUpstreamAction(asset, action, "SampleAreaPoints");

        internal static bool UsesSampledPointDestination(GraphObject asset, Action action) =>
            UsesEffectiveSampledPoint(asset, action) &&
            action.sampledPointUsage is SampledPointUsageMode.FlyToSampledPoint or SampledPointUsageMode.DropFromAboveSampledPoint;

        internal static bool HasUpstreamActionInRoot(Root root, NodeBase contextNode, string className)
        {
            if (root == null || contextNode == null) return false;
            var sources = ExecutionSources(root);
            var visited = new System.Collections.Generic.HashSet<NodeBase>();
            var pending = new System.Collections.Generic.Queue<NodeBase>();
            for (int p = 0; p < contextNode.inputPort.Count; p++)
                foreach (var src in sources[contextNode.Uid + "#" + p]) pending.Enqueue(src);
            while (pending.Count > 0)
            {
                var n = pending.Dequeue();
                if (!visited.Add(n)) continue;
                if (n is Action a && a.ClassName == className) return true;
                for (int p = 0; p < n.inputPort.Count; p++)
                    foreach (var src in sources[n.Uid + "#" + p]) pending.Enqueue(src);
            }
            return false;
        }

        internal static void ApplyDefaultSampledPointBinding(Root root, Action child, NodeBase after)
        {
            if (child == null || after == null) return;
            bool directlyUnderSampler = after is Action { ClassName: "SampleAreaPoints" } ||
                IsSampledPointOnlyParent(root, after) ||
                HasUpstreamActionInRoot(root, child, "SampleAreaPoints") ||
                HasUpstreamActionInRoot(root, after, "SampleAreaPoints");

            if (child.ClassName == "SampleAreaPoints" && (directlyUnderSampler || (root != null && AfterProjectileContact(root, child))))
            {
                child.areaPointSample ??= new AreaPointSampleSettings();
                child.areaPointSample.centerMode = AreaPointSampleSettings.CenterMode.UpstreamPoint;
                return;
            }

            if (!directlyUnderSampler) return;

            switch (child.ClassName)
            {
                case "AreaWarning":
                case "OriginalSkillVisual":
                    if (child.sampledPointUsage == SampledPointUsageMode.None)
                        child.sampledPointUsage = SampledPointUsageMode.AtSampledPoint;
                    break;
                case "PlaySound":
                    Fill(child.BoolValues, 0, true);
                    child.BoolValues[0] = true;
                    if (child.sampledPointUsage == SampledPointUsageMode.None)
                        child.sampledPointUsage = SampledPointUsageMode.AtSampledPoint;
                    break;
                case "Projectile":
                    if (child.sampledPointUsage == SampledPointUsageMode.None)
                    {
                        child.sampledPointUsage = SampledPointUsageMode.DropFromAboveSampledPoint;
                        if (child.sampledPointSpawnOffset == Vector3.zero)
                            child.sampledPointSpawnOffset = new Vector3(0f, 10f, 0f);
                        child.triggerOnPointArrival = true;
                    }
                    break;
                case "SelectTarget":
                case "CountTargets":
                    child.selectionRules ??= new SkillTargetSelection();
                    if (child.selectionRules.centerReference == SkillTargetSelection.CenterReference.Default &&
                        child.selectionRules.centerMaxDistance <= 0f)
                    {
                        child.selectionRules.SetPool(SkillTargetSelection.CandidatePool.SceneEnemies);
                        child.selectionRules.centerReference = SkillTargetSelection.CenterReference.SampledPoint;
                        child.selectionRules.centerMaxDistance = 2.5f;
                    }
                    else if (child.selectionRules.centerReference != SkillTargetSelection.CenterReference.SampledPoint)
                    {
                        child.selectionRules.centerReference = SkillTargetSelection.CenterReference.SampledPoint;
                        if (child.selectionRules.centerMaxDistance <= 0f)
                            child.selectionRules.centerMaxDistance = 2.5f;
                    }
                    break;
            }
        }

        private void DrawAreaPointSampling(Action action)
        {
            action.areaPointSample ??= new AreaPointSampleSettings();
            var s = action.areaPointSample;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("区域采样取点配置", EditorStyles.boldLabel);

                bool hasUpstreamPoint = HasUpstreamAction(graph, action, "SampleAreaPoints") ||
                    AfterProjectileContact(graph.RootSet, action);
                if (hasUpstreamPoint || s.centerMode == AreaPointSampleSettings.CenterMode.UpstreamPoint)
                {
                    int pickedCenterMode = SkillFieldHelp.Popup("区域中心来源", (int)s.centerMode, AreaCenterModeLabels,
                        "默认围绕上方选定的角色或选目标规则中心采样；处于投射物接触或另一级区域采样下游时，也可直接以上游接触点/采样点为中心做二次散射。");
                    if (pickedCenterMode != (int)s.centerMode)
                        Change(() => s.centerMode = (AreaPointSampleSettings.CenterMode)pickedCenterMode);
                    if (!hasUpstreamPoint && s.centerMode == AreaPointSampleSettings.CenterMode.UpstreamPoint)
                        EditorGUILayout.HelpBox("当前节点不在投射物接触或另一级区域采样的下游，没有上游空间点可用，请切换回「按基准角色或选目标规则」或连入对应事件下游。", MessageType.Warning);
                }

                if (s.centerMode == AreaPointSampleSettings.CenterMode.EntityOrRule && SkillPresentationTargets.UsesRule(action))
                {
                    DrawTargetSelection(action);
                    int multiIdx = s.onlyFirstRuleTarget ? 1 : 0;
                    int nextMulti = SkillFieldHelp.Popup("多目标采样方式", multiIdx, AreaRuleMultiTargetLabels,
                        "当「高级：按规则选目标」选出多个目标时，决定是围绕每个入选目标各采样一套位置，还是只围绕排序第 1 的目标采样。");
                    if (nextMulti != multiIdx)
                        Change(() => s.onlyFirstRuleTarget = nextMulti == 1);
                }

                int nextFacing = SkillFieldHelp.Popup("区域水平朝向", (int)s.facingMode, AreaFacingLabels,
                    "决定扇形张开方向、椭圆长短轴与矩形正前方。");
                if (nextFacing != (int)s.facingMode)
                    Change(() => s.facingMode = (AreaPointSampleSettings.FacingMode)nextFacing);

                float nextYaw = SkillFieldHelp.DelayedFloatField("水平偏角（度）", s.yawOffsetDegrees,
                    "在区域水平朝向上额外顺时针旋转的角度（度）。");
                if (!Mathf.Approximately(nextYaw, s.yawOffsetDegrees))
                    Change(() => s.yawOffsetDegrees = nextYaw);

                Vector3 nextOffset = EditorGUILayout.Vector3Field(new GUIContent("中心局部偏移（米）", "相对于基准中心与区域朝向的局部偏移（X 左右、Y 高度、Z 前后）。"), s.localOffset);
                if (nextOffset != s.localOffset)
                    Change(() => s.localOffset = nextOffset);

                EditorGUILayout.Space(3f);
                int nextShape = SkillFieldHelp.Popup("采样区域形状", (int)s.shape, AreaShapeLabels,
                    "选择空间落点的几何采样形状。面板仅展示当前形状生效的尺寸参数。");
                if (nextShape != (int)s.shape)
                    Change(() => s.shape = (AreaPointSampleSettings.ShapeMode)nextShape);

                switch (s.shape)
                {
                    case AreaPointSampleSettings.ShapeMode.Circle:
                    {
                        float rOut = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("外半径（米）", s.outerRadius, "圆形或圆环的外圈最大半径（米），按面积均匀采样不会扎堆在圆心。"));
                        if (!Mathf.Approximately(rOut, s.outerRadius)) Change(() => s.outerRadius = rOut);
                        float rIn = Mathf.Clamp(SkillFieldHelp.DelayedFloatField("内半径（米，0 为实心圆）", s.innerRadius, "大于 0 时挖空中心区域形成圆环（适合只在目标周围一圈落雷，不砸正脚底）。"), 0f, Mathf.Max(0f, s.outerRadius));
                        if (!Mathf.Approximately(rIn, s.innerRadius)) Change(() => s.innerRadius = rIn);
                        break;
                    }
                    case AreaPointSampleSettings.ShapeMode.Ellipse:
                    {
                        float rx = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("横向半轴 Rx（米）", s.ellipseRadiusX, "椭圆左右方向的半轴半径（米）。"));
                        if (!Mathf.Approximately(rx, s.ellipseRadiusX)) Change(() => s.ellipseRadiusX = rx);
                        float rz = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("纵向半轴 Rz（米）", s.ellipseRadiusZ, "椭圆前后方向的半轴半径（米）。"));
                        if (!Mathf.Approximately(rz, s.ellipseRadiusZ)) Change(() => s.ellipseRadiusZ = rz);
                        float ir = Mathf.Clamp01(SkillFieldHelp.Slider("内圈挖空比例", s.innerRatio, 0f, 1f, "0 为实心椭圆；大于 0 时按比例挖空内圈形成椭圆环。"));
                        if (!Mathf.Approximately(ir, s.innerRatio)) Change(() => s.innerRatio = ir);
                        break;
                    }
                    case AreaPointSampleSettings.ShapeMode.Sector:
                    {
                        float rOut = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("扇形外半径（米）", s.outerRadius, "扇形向外延伸的最大半径（米）。"));
                        if (!Mathf.Approximately(rOut, s.outerRadius)) Change(() => s.outerRadius = rOut);
                        float rIn = Mathf.Clamp(SkillFieldHelp.DelayedFloatField("扇形内半径（米）", s.innerRadius, "扇形近端挖空半径（米，0 为完整扇形）。"), 0f, Mathf.Max(0f, s.outerRadius));
                        if (!Mathf.Approximately(rIn, s.innerRadius)) Change(() => s.innerRadius = rIn);
                        float ang = Mathf.Clamp(SkillFieldHelp.Slider("扇形总张角（度）", s.sectorAngle, 1f, 360f, "以区域正前方为中轴左右对称展开的总角度（度）。"), 1f, 360f);
                        if (!Mathf.Approximately(ang, s.sectorAngle)) Change(() => s.sectorAngle = ang);
                        break;
                    }
                    case AreaPointSampleSettings.ShapeMode.Rectangle:
                    {
                        float rw = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("矩形总宽度（米）", s.rectWidth, "矩形左右总宽度（米）。"));
                        if (!Mathf.Approximately(rw, s.rectWidth)) Change(() => s.rectWidth = rw);
                        float rl = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("矩形总长度（米）", s.rectLength, "矩形前后总长度（米）。"));
                        if (!Mathf.Approximately(rl, s.rectLength)) Change(() => s.rectLength = rl);
                        break;
                    }
                }

                EditorGUILayout.Space(3f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    var pickedFormula = (SkillFormula)SkillFieldHelp.ObjectField("数量公式（SkillFormula，可选）", s.pointCountFormula, typeof(SkillFormula), false,
                        "可选绑定一张数值公式图（SkillFormula）动态计算本次采样位置数量（1~64）。可用于实现随技能等级（skill.level）、目标身上的 Buff 层数或外部传入的动态参数动态增加随机选点数量。未绑定时使用上方「采样位置数量」字段。");
                    if (pickedFormula != s.pointCountFormula)
                        Change(() => s.pointCountFormula = pickedFormula);
                    using (new EditorGUI.DisabledScope(!s.pointCountFormula))
                    {
                        if (GUILayout.Button("打开公式", GUILayout.Width(72)))
                        {
                            formulaActionUid = action.Uid;
                            OpenFormulas(s.pointCountFormula, false);
                        }
                    }
                }
                EditorGUILayout.LabelField("提示：绑定 SkillFormula 可根据技能等级（skill.level）、目标 Buff 状态或动态变量动态增加随机选点数量。", EditorStyles.wordWrappedMiniLabel);

                EditorGUILayout.Space(3f);
                int nextDist = SkillFieldHelp.Popup("随机分布方式", (int)s.distribution, AreaDistributionLabels,
                    "均匀随机适合自然散射并支持最小点间距防重叠；等分分层+微抖动会把区域均匀切分后再做微偏移，保证视觉覆盖面不偏斜。");
                if (nextDist != (int)s.distribution)
                    Change(() => s.distribution = (AreaPointSampleSettings.DistributionMode)nextDist);

                if (s.distribution == AreaPointSampleSettings.DistributionMode.UniformRandom)
                {
                    float spacing = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("最小点间距（米，0 不限）", s.minPointSpacing,
                        "控制任意两个采样落点之间尽量保持的最小水平距离（米），防止多个预警圈或落雷重叠在一起。"));
                    if (!Mathf.Approximately(spacing, s.minPointSpacing))
                        Change(() => s.minPointSpacing = spacing);
                }
                else
                {
                    float jitter = Mathf.Clamp01(SkillFieldHelp.Slider("随机抖动幅度", s.jitterRatio, 0f, 1f,
                        "0 表示严格几何等分排布；增大该值会在每个等分区间内加入确定性随机偏移。"));
                    if (!Mathf.Approximately(jitter, s.jitterRatio))
                        Change(() => s.jitterRatio = jitter);
                }

                bool ground = SkillFieldHelp.Toggle("贴合地面高度", s.projectToGround,
                    "开启时将每个采样点向地面物理层（GroundLayer）垂直投影贴地；未检测到地面碰撞体时保持基准高度。");
                if (ground != s.projectToGround)
                    Change(() => s.projectToGround = ground);

                float interval = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("逐点触发间隔（秒）", s.pointInterval,
                    "填 0 时在同一帧一次性触发全部采样位置；大于 0 时通过无协程调度器（SkillScheduler）每隔该秒数依次触发第 1、2…N 个位置。"));
                if (!Mathf.Approximately(interval, s.pointInterval))
                    Change(() => s.pointInterval = interval);

                if (s.pointInterval > 0.0001f)
                {
                    bool cancelInt = SkillFieldHelp.Toggle("施法打断时停止剩余未出位置", s.cancelRemainingOnInterrupt,
                        "开启时，若施法者在逐点触发中途被打断施法，尚未发出的剩余位置不再触发；关闭则已启动的这轮采样继续落完。");
                    if (cancelInt != s.cancelRemainingOnInterrupt)
                        Change(() => s.cancelRemainingOnInterrupt = cancelInt);
                }

                EditorGUILayout.LabelField("下游分支内置提供动态变量：sample.index（当前第几个位置 1..N）、sample.count（总位置数 N）、sample.distance（距区域中心米数）。", EditorStyles.wordWrappedMiniLabel);

                EditorGUILayout.Space(4f);
                DrawAreaPointSamplingPreview(action, s);
            }
        }

        internal void DrawAreaPointSamplingPreview(Action action, AreaPointSampleSettings s)
        {
            if (action == null || s == null) return;
            string seedKey = (graph ? graph.GetInstanceID().ToString() : "0") + ":" + action.Uid;
            if (!areaPreviewSeeds.TryGetValue(seedKey, out uint previewSeed))
            {
                previewSeed = unchecked((uint)(action.Uid?.GetHashCode() ?? 20261208)) ^ 0x9E3779B9u;
                if (previewSeed == 0u) previewSeed = 20261208u;
                areaPreviewSeeds[seedKey] = previewSeed;
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    areaPreviewFoldout = EditorGUILayout.Foldout(areaPreviewFoldout, "俯视落点分布预演（仅编辑器模拟）", true);
                    if (GUILayout.Button("换一组随机种子", EditorStyles.miniButton, GUILayout.Width(104)))
                    {
                        previewSeed = unchecked(previewSeed + 0x9E3779B9u);
                        if (previewSeed == 0u) previewSeed = 1u;
                        areaPreviewSeeds[seedKey] = previewSeed;
                        Repaint();
                    }
                }

                if (!areaPreviewFoldout) return;

                int previewCount;
                if (s.pointCountFormula != null)
                {
                    if (!areaPreviewFormulaCounts.TryGetValue(seedKey, out previewCount))
                        previewCount = Mathf.Clamp(SampleAreaPointsAction.PreviewConstantCount(action, graph?.RootSet), 1, 32);
                    int nextCount = EditorGUILayout.IntSlider(
                        new GUIContent("预演点数 N（公式模拟）", "当前已绑定数量公式（SkillFormula），拖动此滑条可在编辑器内模拟不同技能等级 / Buff 层数计算出的采样点数量，不会修改技能资产。"),
                        previewCount, 1, SampleAreaPointsAction.MaxSamplePoints);
                    if (nextCount != previewCount)
                    {
                        previewCount = nextCount;
                        areaPreviewFormulaCounts[seedKey] = previewCount;
                    }
                }
                else
                {
                    previewCount = SampleAreaPointsAction.PreviewConstantCount(action, graph?.RootSet);
                }

                var points = SampleAreaPointsAction.PreviewSampleLocalPoints(s, previewCount, previewSeed);

                // Inspect direct downstream children to highlight SpecificIndices and LastPoint triggers visually on the radar.
                bool hasLastPointChild = false;
                var specificHighlightIndices = new HashSet<int>();
                if (graph?.RootSet != null && action.outputPort != null && action.outputPort.Count > 0)
                {
                    foreach (var link in action.outputPort[0].uid)
                    {
                        string childUid = link.Split('#')[0];
                        var child = graph.RootSet.Actions.Find(a => a != null && a.Uid == childUid);
                        if (child == null) continue;
                        if (child.samplePointFilterMode == SamplePointFilterMode.LastPoint)
                            hasLastPointChild = true;
                        else if (child.samplePointFilterMode == SamplePointFilterMode.SpecificIndices)
                        {
                            for (int idx = 1; idx <= previewCount; idx++)
                                if (SampleAreaPointsAction.MatchesIndexSpec(child.samplePointIndicesSpec, idx))
                                    specificHighlightIndices.Add(idx);
                        }
                    }
                }

                Rect canvasRect = GUILayoutUtility.GetRect(180f, 196f, GUILayout.ExpandWidth(true));
                if (Event.current.type == EventType.Repaint)
                    PaintAreaSamplingCanvas(canvasRect, s, points, hasLastPointChild, specificHighlightIndices);

                float totalSpan = s.pointInterval > 0.0001f ? Mathf.Max(0, previewCount - 1) * s.pointInterval : 0f;
                string legend = $"预演 {points.Length} 个位置（+Z 朝上）";
                if (totalSpan > 0f) legend += $" · 逐点总跨度 {totalSpan:0.##}s";
                if (specificHighlightIndices.Count > 0) legend += " · 金色=指定序号触发";
                if (hasLastPointChild) legend += " · 橙红=最后一点触发";
                EditorGUILayout.LabelField(legend, EditorStyles.wordWrappedMiniLabel);
            }
        }

        private static void PaintAreaSamplingCanvas(
            Rect canvasRect,
            AreaPointSampleSettings s,
            SampledPointContext[] points,
            bool highlightLast,
            HashSet<int> highlightSpecific)
        {
            EditorGUI.DrawRect(canvasRect, new Color(0.11f, 0.13f, 0.16f, 1f));
            // Subtle 1px border
            EditorGUI.DrawRect(new Rect(canvasRect.x, canvasRect.y, canvasRect.width, 1f), new Color(0.24f, 0.28f, 0.34f, 1f));
            EditorGUI.DrawRect(new Rect(canvasRect.x, canvasRect.yMax - 1f, canvasRect.width, 1f), new Color(0.24f, 0.28f, 0.34f, 1f));
            EditorGUI.DrawRect(new Rect(canvasRect.x, canvasRect.y, 1f, canvasRect.height), new Color(0.24f, 0.28f, 0.34f, 1f));
            EditorGUI.DrawRect(new Rect(canvasRect.xMax - 1f, canvasRect.y, 1f, canvasRect.height), new Color(0.24f, 0.28f, 0.34f, 1f));

            float shapeExtent = s.shape switch
            {
                AreaPointSampleSettings.ShapeMode.Circle => Mathf.Max(0.5f, s.outerRadius),
                AreaPointSampleSettings.ShapeMode.Sector => Mathf.Max(0.5f, s.outerRadius),
                AreaPointSampleSettings.ShapeMode.Ellipse => Mathf.Max(0.5f, Mathf.Max(s.ellipseRadiusX, s.ellipseRadiusZ)),
                AreaPointSampleSettings.ShapeMode.Rectangle => Mathf.Max(0.5f, 0.5f * Mathf.Sqrt(s.rectWidth * s.rectWidth + s.rectLength * s.rectLength)),
                _ => 4f
            };
            float offsetExtent = new Vector2(s.localOffset.x, s.localOffset.z).magnitude;
            float worldHalfExtent = Mathf.Max(1f, (shapeExtent + offsetExtent) * 1.24f);
            float halfMinSide = Mathf.Max(24f, Mathf.Min(canvasRect.width, canvasRect.height) * 0.5f - 10f);
            float ppm = halfMinSide / worldHalfExtent; // pixels per meter

            float cx = canvasRect.width * 0.5f;
            float cy = canvasRect.height * 0.5f;
            Vector3 ToScreen(float wx, float wz) => new Vector3(cx + wx * ppm, cy - wz * ppm, 0f);

            float gridStep = worldHalfExtent <= 3f ? 0.5f : worldHalfExtent <= 8f ? 1f : worldHalfExtent <= 20f ? 2f : 5f;

            GUI.BeginClip(canvasRect);
            Handles.BeginGUI();
            Color prevHandlesColor = Handles.color;
            try
            {
                // 1. Coordinate grid & axes
                Handles.color = new Color(1f, 1f, 1f, 0.055f);
                int maxSteps = Mathf.CeilToInt((canvasRect.width * 0.5f) / (gridStep * ppm)) + 1;
                for (int g = -maxSteps; g <= maxSteps; g++)
                {
                    if (g == 0) continue;
                    float x = cx + g * gridStep * ppm;
                    if (x >= 0f && x <= canvasRect.width)
                        Handles.DrawLine(new Vector3(x, 0f, 0f), new Vector3(x, canvasRect.height, 0f));
                    float y = cy - g * gridStep * ppm;
                    if (y >= 0f && y <= canvasRect.height)
                        Handles.DrawLine(new Vector3(0f, y, 0f), new Vector3(canvasRect.width, y, 0f));
                }
                Handles.color = new Color(1f, 1f, 1f, 0.14f);
                Handles.DrawLine(new Vector3(0f, cy, 0f), new Vector3(canvasRect.width, cy, 0f));
                Handles.DrawLine(new Vector3(cx, 0f, 0f), new Vector3(cx, canvasRect.height, 0f));

                // 2. Base reference anchor (0,0) + shifted area center + forward arrow
                Quaternion yawRot = Mathf.Abs(s.yawOffsetDegrees) > 1e-4f
                    ? Quaternion.Euler(0f, s.yawOffsetDegrees, 0f)
                    : Quaternion.identity;
                Vector3 areaOriginWorld = s.localOffset != Vector3.zero
                    ? yawRot * new Vector3(s.localOffset.x, 0f, s.localOffset.z)
                    : Vector3.zero;
                Vector3 baseScreen = ToScreen(0f, 0f);
                Vector3 centerScreen = ToScreen(areaOriginWorld.x, areaOriginWorld.z);

                if ((centerScreen - baseScreen).sqrMagnitude > 4f)
                {
                    Handles.color = new Color(0.85f, 0.78f, 0.45f, 0.55f);
                    Handles.DrawAAPolyLine(2f, baseScreen, centerScreen);
                    Handles.DrawSolidDisc(baseScreen, Vector3.forward, 3f);
                }

                // Forward arrow from shifted area center
                Vector3 fwdWorld = yawRot * Vector3.forward;
                Vector3 rightWorld = yawRot * Vector3.right;
                float arrowLenPx = Mathf.Clamp(shapeExtent * ppm * 0.45f, 18f, halfMinSide * 0.75f);
                Vector3 screenFwdDir = new Vector3(fwdWorld.x, -fwdWorld.z, 0f).normalized;
                Vector3 screenRightDir = new Vector3(rightWorld.x, -rightWorld.z, 0f).normalized;
                Vector3 arrowTip = centerScreen + screenFwdDir * arrowLenPx;
                Handles.color = new Color(0.38f, 0.78f, 0.96f, 0.65f);
                Handles.DrawAAPolyLine(2f, centerScreen, arrowTip);
                Handles.DrawAAPolyLine(2f, arrowTip - screenFwdDir * 6f - screenRightDir * 4f, arrowTip, arrowTip - screenFwdDir * 6f + screenRightDir * 4f);

                // 3. Geometric shape boundary (outer + hollowed inner)
                Color outerColor = new Color(0.32f, 0.83f, 0.78f, 0.85f);
                Color innerColor = new Color(0.95f, 0.68f, 0.28f, 0.75f);
                Vector3 LocalToScreen(float lx, float lz)
                {
                    Vector3 w = areaOriginWorld + yawRot * new Vector3(lx, 0f, lz);
                    return ToScreen(w.x, w.z);
                }

                switch (s.shape)
                {
                    case AreaPointSampleSettings.ShapeMode.Circle:
                    {
                        float rOutPx = Mathf.Max(0f, s.outerRadius) * ppm;
                        float rInPx = Mathf.Clamp(s.innerRadius, 0f, Mathf.Max(0f, s.outerRadius)) * ppm;
                        Handles.color = new Color(0.20f, 0.65f, 0.62f, 0.08f);
                        if (rOutPx > 0.5f) Handles.DrawSolidDisc(centerScreen, Vector3.forward, rOutPx);
                        if (rInPx > 0.5f)
                        {
                            Handles.color = new Color(0.09f, 0.10f, 0.13f, 0.85f);
                            Handles.DrawSolidDisc(centerScreen, Vector3.forward, rInPx);
                            Handles.color = innerColor;
                            Handles.DrawWireDisc(centerScreen, Vector3.forward, rInPx);
                        }
                        Handles.color = outerColor;
                        if (rOutPx > 0.5f) Handles.DrawWireDisc(centerScreen, Vector3.forward, rOutPx);
                        break;
                    }
                    case AreaPointSampleSettings.ShapeMode.Ellipse:
                    {
                        const int segs = 64;
                        float rx = Mathf.Max(0f, s.ellipseRadiusX);
                        float rz = Mathf.Max(0f, s.ellipseRadiusZ);
                        var outerLoop = new Vector3[segs + 1];
                        for (int i = 0; i <= segs; i++)
                        {
                            float a = (float)i / segs * Mathf.PI * 2f;
                            outerLoop[i] = LocalToScreen(rx * Mathf.Sin(a), rz * Mathf.Cos(a));
                        }
                        Handles.color = outerColor;
                        Handles.DrawAAPolyLine(2f, outerLoop);

                        float rho0 = Mathf.Clamp01(s.innerRatio);
                        if (rho0 > 0.001f)
                        {
                            var innerLoop = new Vector3[segs + 1];
                            for (int i = 0; i <= segs; i++)
                            {
                                float a = (float)i / segs * Mathf.PI * 2f;
                                innerLoop[i] = LocalToScreen(rx * rho0 * Mathf.Sin(a), rz * rho0 * Mathf.Cos(a));
                            }
                            Handles.color = innerColor;
                            Handles.DrawAAPolyLine(1.6f, innerLoop);
                        }
                        break;
                    }
                    case AreaPointSampleSettings.ShapeMode.Sector:
                    {
                        const int segs = 48;
                        float rOut = Mathf.Max(0f, s.outerRadius);
                        float rIn = Mathf.Clamp(s.innerRadius, 0f, rOut);
                        float halfRad = Mathf.Clamp(s.sectorAngle, 1f, 360f) * 0.5f * Mathf.Deg2Rad;
                        var outerArc = new Vector3[segs + 1];
                        for (int i = 0; i <= segs; i++)
                        {
                            float t = Mathf.Lerp(-halfRad, halfRad, (float)i / segs);
                            outerArc[i] = LocalToScreen(rOut * Mathf.Sin(t), rOut * Mathf.Cos(t));
                        }
                        Handles.color = outerColor;
                        Handles.DrawAAPolyLine(2f, outerArc);

                        if (rIn > 0.001f)
                        {
                            var innerArc = new Vector3[segs + 1];
                            for (int i = 0; i <= segs; i++)
                            {
                                float t = Mathf.Lerp(-halfRad, halfRad, (float)i / segs);
                                innerArc[i] = LocalToScreen(rIn * Mathf.Sin(t), rIn * Mathf.Cos(t));
                            }
                            Handles.color = innerColor;
                            Handles.DrawAAPolyLine(1.6f, innerArc);
                            if (s.sectorAngle < 359.9f)
                            {
                                Handles.color = outerColor;
                                Handles.DrawAAPolyLine(1.8f, innerArc[0], outerArc[0]);
                                Handles.DrawAAPolyLine(1.8f, innerArc[segs], outerArc[segs]);
                            }
                        }
                        else if (s.sectorAngle < 359.9f)
                        {
                            Handles.DrawAAPolyLine(1.8f, centerScreen, outerArc[0]);
                            Handles.DrawAAPolyLine(1.8f, centerScreen, outerArc[segs]);
                        }
                        break;
                    }
                    case AreaPointSampleSettings.ShapeMode.Rectangle:
                    {
                        float hw = Mathf.Max(0f, s.rectWidth) * 0.5f;
                        float hl = Mathf.Max(0f, s.rectLength) * 0.5f;
                        var box = new[]
                        {
                            LocalToScreen(-hw, -hl),
                            LocalToScreen(-hw, +hl),
                            LocalToScreen(+hw, +hl),
                            LocalToScreen(+hw, -hl),
                            LocalToScreen(-hw, -hl)
                        };
                        Handles.color = outerColor;
                        Handles.DrawAAPolyLine(2f, box);
                        break;
                    }
                }

                // Center anchor crosshair
                Handles.color = new Color(1f, 1f, 1f, 0.85f);
                Handles.DrawLine(centerScreen + Vector3.left * 4f, centerScreen + Vector3.right * 4f);
                Handles.DrawLine(centerScreen + Vector3.up * 4f, centerScreen + Vector3.down * 4f);

                // 4. Optional sequential order polyline (when pointInterval > 0) & anti-overlap spacing rings
                if (points != null && points.Length > 0)
                {
                    var screenPts = new Vector3[points.Length];
                    for (int i = 0; i < points.Length; i++)
                        screenPts[i] = ToScreen(points[i].position.x, points[i].position.z);

                    if (s.distribution == AreaPointSampleSettings.DistributionMode.UniformRandom && s.minPointSpacing > 0.001f)
                    {
                        float spacingRadiusPx = s.minPointSpacing * 0.5f * ppm;
                        if (spacingRadiusPx >= 2f)
                        {
                            Handles.color = new Color(0.45f, 0.85f, 0.95f, 0.16f);
                            for (int i = 0; i < screenPts.Length; i++)
                                Handles.DrawWireDisc(screenPts[i], Vector3.forward, spacingRadiusPx);
                        }
                    }

                    if (s.pointInterval > 0.0001f && screenPts.Length > 1)
                    {
                        Handles.color = new Color(1f, 1f, 1f, 0.24f);
                        Handles.DrawAAPolyLine(1.5f, screenPts);
                    }

                    areaPreviewBadgeStyle ??= new GUIStyle(EditorStyles.miniBoldLabel)
                    {
                        fontSize = 10,
                        normal = { textColor = new Color(0.95f, 0.97f, 1f, 0.95f) }
                    };

                    for (int i = 0; i < points.Length; i++)
                    {
                        int idx1 = points[i].index;
                        bool isLast = highlightLast && idx1 == points.Length;
                        bool isSpec = highlightSpecific != null && highlightSpecific.Contains(idx1);
                        Color dotColor = isLast
                            ? new Color(1.00f, 0.44f, 0.34f, 1f)
                            : isSpec
                                ? new Color(1.00f, 0.82f, 0.26f, 1f)
                                : new Color(0.30f, 0.92f, 0.68f, 1f);
                        float dotRadius = (isLast || isSpec) ? 5.2f : 4.2f;

                        Handles.color = new Color(0.05f, 0.07f, 0.09f, 0.9f);
                        Handles.DrawSolidDisc(screenPts[i], Vector3.forward, dotRadius + 1.4f);
                        Handles.color = dotColor;
                        Handles.DrawSolidDisc(screenPts[i], Vector3.forward, dotRadius);

                        if (points.Length <= 24)
                        {
                            Rect labelRect = new Rect(screenPts[i].x + 5f, screenPts[i].y - 9f, 24f, 16f);
                            GUI.Label(labelRect, idx1.ToString(), areaPreviewBadgeStyle);
                        }
                    }
                }

                // 5. Scale legend in bottom-left corner
                areaPreviewLegendStyle ??= new GUIStyle(EditorStyles.miniLabel)
                {
                    fontSize = 10,
                    normal = { textColor = new Color(0.75f, 0.80f, 0.86f, 0.85f) }
                };
                GUI.Label(new Rect(6f, canvasRect.height - 18f, canvasRect.width - 12f, 16f),
                    $"视野 ±{worldHalfExtent:0.#}m · 网格 {gridStep:0.#}m", areaPreviewLegendStyle);
            }
            finally
            {
                Handles.color = prevHandlesColor;
                Handles.EndGUI();
                GUI.EndClip();
            }
        }

        internal void DrawSampledPointFilterInline(Action child, bool disabled)
        {
            using (new EditorGUI.DisabledScope(disabled))
            {
                int current = (int)child.samplePointFilterMode;
                int picked = EditorGUILayout.Popup(current, SamplePointFilterLabels, GUILayout.Width(142));
                if (picked != current)
                {
                    Change(() =>
                    {
                        child.samplePointFilterMode = (SamplePointFilterMode)picked;
                        if (child.samplePointFilterMode == SamplePointFilterMode.SpecificIndices &&
                            string.IsNullOrWhiteSpace(child.samplePointIndicesSpec))
                            child.samplePointIndicesSpec = "1";
                    });
                }
                if (child.samplePointFilterMode == SamplePointFilterMode.SpecificIndices)
                {
                    string curSpec = string.IsNullOrWhiteSpace(child.samplePointIndicesSpec) ? "1" : child.samplePointIndicesSpec;
                    string nextSpec = EditorGUILayout.DelayedTextField(curSpec, GUILayout.Width(58));
                    if (nextSpec != curSpec)
                        Change(() => child.samplePointIndicesSpec = string.IsNullOrWhiteSpace(nextSpec) ? "1" : nextSpec.Trim());
                }
            }
        }

        private void DrawChildSampledPointControls(Action action)
        {
            bool hasUpstreamSampler = HasUpstreamAction(graph, action, "SampleAreaPoints");
            bool hasSavedFilter = action.samplePointFilterMode != SamplePointFilterMode.EveryPoint;
            bool hasSavedUsage = action.sampledPointUsage != SampledPointUsageMode.None;

            if (!hasUpstreamSampler && !hasSavedFilter && !hasSavedUsage)
                return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("上游采样位置联动", EditorStyles.boldLabel);
                if (!hasUpstreamSampler)
                {
                    EditorGUILayout.HelpBox("当前动作已不在「区域采样取点」下游，以下采样位置筛选与落点绑定暂不生效（原有配置已保留，重新连回区域采样下游即可恢复生效）。", MessageType.Warning);
                }
                else if (graph?.RootSet != null && IsExclusivelyUnderSampledPoint(graph.RootSet, action) && !CanAcceptSampledPointParent(action))
                {
                    EditorGUILayout.HelpBox("当前动作不消费采样空间坐标，直接挂在「区域采样取点」下只会对固定角色重复执行。若需对落点周围角色结算伤害、施加状态或播放角色表现，请先挂「选择目标」「产生投射物」或开启命中盒的「挂点特效」。", MessageType.Warning);
                }
                else if (action.ClassName == "PlaySound" && !action.BoolValues.ElementAtOrDefault(0))
                {
                    EditorGUILayout.HelpBox("当前未开启「3D 音效」，将以全局 2D 播放；勾选下方「3D 音效」后可在每个采样坐标播放空间音效。", MessageType.Info);
                }

                using (new EditorGUI.DisabledScope(!hasUpstreamSampler))
                {
                    int curFilter = (int)action.samplePointFilterMode;
                    int nextFilter = SkillFieldHelp.Popup("触发位置筛选", curFilter, SamplePointFilterLabels,
                        "决定本动作是对上游生成的每个采样位置都执行，还是仅在指定序号（如 1,3 或 1-3）或最后一个位置（第 N 个，自动适配随公式变动的点数）执行。");
                    if (nextFilter != curFilter)
                    {
                        Change(() =>
                        {
                            action.samplePointFilterMode = (SamplePointFilterMode)nextFilter;
                            if (action.samplePointFilterMode == SamplePointFilterMode.SpecificIndices &&
                                string.IsNullOrWhiteSpace(action.samplePointIndicesSpec))
                                action.samplePointIndicesSpec = "1";
                        });
                    }
                    if (action.samplePointFilterMode == SamplePointFilterMode.SpecificIndices)
                    {
                        string curSpec = string.IsNullOrWhiteSpace(action.samplePointIndicesSpec) ? "1" : action.samplePointIndicesSpec;
                        string nextSpec = SkillFieldHelp.DelayedTextField("指定位置序号（如 1,3 或 1-3）", curSpec,
                            "支持单个序号（如 2）、逗号分隔多个序号（如 1,3,5）或连字符区间（如 1-3）。序号从 1 开始。");
                        if (nextSpec != curSpec)
                            Change(() => action.samplePointIndicesSpec = string.IsNullOrWhiteSpace(nextSpec) ? "1" : nextSpec.Trim());
                    }

                    bool isProjectileConsumer = (SkillProjectile.IsLaunch(action) || SkillProjectile.IsImpactLaunch(action)) &&
                        !(action.projectileSnap?.settings != null && action.projectileSnap.settings.WithOverrides(action).IsOrbit);
                    bool isDirectConsumer = action.ClassName is "AreaWarning" or "OriginalSkillVisual" ||
                        (action.ClassName == "PlaySound" && action.BoolValues.ElementAtOrDefault(0));

                    if (isProjectileConsumer)
                    {
                        int curUsage = Mathf.Clamp((int)action.sampledPointUsage, 0, ProjectilePointConsumerLabels.Length - 1);
                        int nextUsage = SkillFieldHelp.Popup("采样位置弹道用法", curUsage, ProjectilePointConsumerLabels,
                            "可将上游采样点作为空地落点目标（从角色射过去，或从该点高空天降砸下），也可直接将该点作为投射物生成发射口。");
                        if (nextUsage != curUsage)
                            Change(() => action.sampledPointUsage = (SampledPointUsageMode)nextUsage);

                        if (action.sampledPointUsage == SampledPointUsageMode.DropFromAboveSampledPoint)
                        {
                            Vector3 nextDropOffset = EditorGUILayout.Vector3Field(
                                new GUIContent("天降生成偏移（米）", "相对于采样落点朝向的生成起点偏移，例如 (0, 10, 0) 为正上方 10 米垂直落下，(-3, 10, -2) 为斜向剑雨落下。"),
                                action.sampledPointSpawnOffset);
                            if (nextDropOffset != action.sampledPointSpawnOffset)
                                Change(() => action.sampledPointSpawnOffset = nextDropOffset);
                        }

                        if (action.sampledPointUsage is SampledPointUsageMode.FlyToSampledPoint or SampledPointUsageMode.DropFromAboveSampledPoint &&
                            action.ClassName == "Projectile")
                        {
                            bool arrive = SkillFieldHelp.Toggle("抵达落点地面时触发下游事件", action.triggerOnPointArrival,
                                "开启后，即使投射物飞行途中没有直接撞到角色身体，抵达该空地采样落点时也会触发本投射物的下游命中分支（适合落地产生范围爆炸、预警或二次范围选敌扣血）。");
                            if (arrive != action.triggerOnPointArrival)
                                Change(() => action.triggerOnPointArrival = arrive);
                        }
                    }
                    else if (isDirectConsumer)
                    {
                        int curDirect = action.sampledPointUsage == SampledPointUsageMode.AtSampledPoint ? 1 : 0;
                        int nextDirect = SkillFieldHelp.Popup("空间落点来源", curDirect, DirectPointConsumerLabels,
                            "选择「使用上游采样位置」时，该表现/预警/延迟伤害盒/3D音效将直接生成在本次触发的采样空间坐标上。");
                        if (nextDirect != curDirect)
                            Change(() => action.sampledPointUsage = nextDirect == 1 ? SampledPointUsageMode.AtSampledPoint : SampledPointUsageMode.None);
                    }
                }
            }
        }
    }
}
