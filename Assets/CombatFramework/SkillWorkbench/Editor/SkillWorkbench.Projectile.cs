using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using ProjectileField = SoftKitty.SkillProjectile.Field;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private readonly HashSet<(int graphId, string nodeUid)> expandedProjectileSettings = new HashSet<(int, string)>();

        private static readonly string[] VisualLabels = { "播放角色动画", "播放施法特效", "挂接武器特效", "产生投射物", "收招标记", "位移标记", "播放轨道特效" };
        private static string VisualLabel(int stage) => stage >= 0 && stage < VisualLabels.Length ? VisualLabels[stage] : "未知表现";

        private void AddActionChoices(GenericMenu menu, System.Action<string, int> choose, bool projectileContact = false, NodeBase parent = null)
        {
            bool sampledPointParent = parent != null && graph?.RootSet != null && IsSampledPointOnlyParent(graph.RootSet, parent);
            string folder = Application.dataPath + "/CombatFramework/MCC/Shared/Scripts/CustomClass/Action";
            foreach (var file in Directory.GetFiles(folder, "*Action_interface.txt").OrderBy(f => f))
            {
                string key = Path.GetFileName(file).Replace("Action_interface.txt", "");
                if (key == "CinemachineTrack" && !CanAddCameraTrack(graph)) continue;
                if (sampledPointParent && !IsSampledPointAllowedClass(key)) continue;
                if (graph is PassiveSkillGraph ? !PassiveSkillGraph.IsAllowedActionClass(key) : key is "ModifySkillCooldown" or "TriggerDerivedSkill") continue;
                if (key is "SelectTarget" or "CountTargets" && !CanCreateTargetCountAction(graph, key)) continue;
                if (key == "TriggerHitReaction" && !CanAddReactionFeedback(graph, parent)) continue;
                if (ReactionOnly(key) && !(graph is HitReactionGraph)) continue;
                if (key == "RedirectProjectile" && !projectileContact) continue;
                if (key == "OriginalSkillVisual")
                {
                    if (!sampledPointParent && graph is HitReactionGraph)
                    {
                        menu.AddItem(new GUIContent("施法特效"), false, () => choose(key, 1));
                        menu.AddItem(new GUIContent("武器挂点特效"), false, () => choose(key, 2));
                    }
                    menu.AddItem(new GUIContent(sampledPointParent ? "挂点特效（落点特效 / 可配置命中盒）" : "挂点特效（可配置命中盒）"), false, () => choose(key, 6));
                }
                else if (key == "SkillSignal")
                {
                    menu.AddItem(new GUIContent("发送施法提示事件"), false, () => choose("CastSignal", 0));
                    menu.AddItem(new GUIContent("显示提示环"), false, () => choose("SignalRing", 0));
                }
                else if (key == "SkillVital")
                {
                    menu.AddItem(new GUIContent("回复生命（限制上限）"), false, () => choose("CappedHeal", 0));
                    menu.AddItem(new GUIContent("限时吸收护盾"), false, () => choose(key, 0));
                }
                else
                {
                    string label = ReactionActionLabel(key) ?? (key == "Animation" ? "播放角色动画" : GraphEditorText.Localize(key));
                    if (graph is HitReactionGraph && key == "Projectile") label = "产生反击投射物";
                    if (sampledPointParent)
                    {
                        switch (key)
                        {
                            case "AreaWarning": label = "显示范围预警（落点地面预警）"; break;
                            case "Projectile": label = "产生投射物（天降 / 射向落点 / 从落点发射）"; break;
                            case "PlaySound": label = "播放音效（落点 3D 音效）"; break;
                            case "SelectTarget": label = "选择目标（按采样位置筛选周围角色）"; break;
                            case "CountTargets": label = "统计目标人数（按采样位置统计周围人数）"; break;
                            case "SampleAreaPoints": label = "区域采样取点（以该位置为中心二次散射）"; break;
                        }
                    }
                    else if (projectileContact)
                    {
                        switch (key)
                        {
                            case "FormulaImpact": label = "结算本次伤害（分段命中与公式结算）"; break;
                            case "RedirectProjectile": label = "改变当前投射物目标（继续飞行）"; break;
                            case "Projectile": label = "产生新的投射物"; break;
                        }
                    }
                    menu.AddItem(new GUIContent(label), false, () => choose(key, 0));
                }
            }
        }

        private static IEnumerable<NodeBase> LayoutNodes(Root root) =>
            new NodeBase[] { root }.Concat(root.Actions).Concat(root.Entities).Concat(root.Variables)
                .Concat(root.Handlers).Concat(root.Triggers).Concat(root.ConditionGroups).Concat(root.Maths).Concat(root.Branchs);

        private const float LayoutCardWidth = 320;
        private const float LayoutColumnStep = LayoutCardWidth + 96;
        private const float LayoutRowGap = 64;

        // The workbench can author nodes while the GraphView is closed. Reserve space for expanded cards.
        private static Rect LayoutRect(NodeBase node)
        {
            float height = node is EntityClass ? 144 : node is VariableClass ? 208 : node is Root ? 256 : 320;
            if (node is Action action)
                height = (action.ClassName == "FormulaImpact" ? 880 : 560) + action.outputPort.Sum(p => p.uid.Count) * 24;
            return new Rect(node.Position, new Vector2(LayoutCardWidth, height));
        }

        private static IEnumerable<Rect> OccupiedNodeRects(Root root) =>
            LayoutNodes(root).Select(LayoutRect).Concat(root.Notes.Select(n => new Rect(n.Position, n.Size)))
                .Concat(root.Groups.Select(g => g.Position));

        internal static Action AddConfiguredAction(Root root, string key, int stage, float time, NodeBase after = null, int output = 0, bool isHitReaction = false)
        {
            bool placeGroup = after != null || key == "CappedHeal";
            var existing = placeGroup ? new HashSet<NodeBase>(LayoutNodes(root)) : null;
            var occupied = placeGroup ? OccupiedNodeRects(root).ToList() : null;
            Action node;
            if (key == "CappedHeal") node = AddCappedHeal(root, time, 25f);
            else if (key == "OverTimeEffect") node = AddBuffAction(root, -1, 0, EntityType.Target, time);
            else if (key == "CastSignal")
            {
                node = AddAction(root, "Event", time);
                node.StringValues[0] = "施法提示";
                node.BoolValues[1] = true;
                var ent = BoundEntityOnPort(root, node, 1);
                if (ent != null) ent.Type = EntityType.Dealer;
            }
            else if (key == "SignalRing")
            {
                node = AddAction(root, "SkillSignal", time);
                node.BoolValues[0] = true;
                node.FloatValues[0] = .35f;
            }
            else
            {
                node = AddAction(root, key, time);
                if (key == "FormulaImpact")
                {
                    node.calculation.mode = SkillCalculation.Mode.SharedFlow;
                    node.calculation.flow = GameSkillPaths.Current?.defaultDamageFlow;
                }
                if (key == "Animation")
                {
                    node.IntValues[0] = (int)AnimationAction.AnimTypes.SkillMotionBinding;
                    node.motion = new SkillMotion();
                    var ent = BoundEntityOnPort(root, node, 1);
                    if (ent != null) ent.Type = EntityType.Dealer;
                }
            }
            if (key == "OriginalSkillVisual") node.IntValues[0] = stage;
            if (SkillProjectile.IsLaunch(node)) node.requiresProjectileSnap = true;
            if (after != null)
            {
                if (!isHitReaction && ExecutionOrigins(root, after).Any(a => a is Action { ClassName: "SelectTarget" }))
                {
                    for (int pIdx = 0; pIdx < node.inputPort.Count; pIdx++)
                    {
                        if (node.inputPort[pIdx].Type != "EntityIn") continue;
                        var bound = BoundEntityOnPort(root, node, pIdx);
                        if (bound != null && (bound.Type == EntityType.NextCastTarget || bound.Type == EntityType.Target))
                            bound.Type = EntityType.SelectedTarget;
                    }
                }
                if (after is Action parent) parent.EnsureArrivalPort();
                root.outputPort[0].uid.Remove(node.Uid + "#0");
                node.inputPort[0].uid.Remove(root.Uid + "#0");
                Wire(after, node, 0, output);
            }
            if (isHitReaction) ConfigureReactionAction(root, node, key, stage);
            if (after != null) ApplyDefaultSampledPointBinding(root, node, after);
            if (placeGroup)
            {
                var added = LayoutNodes(root).Where(n => !existing.Contains(n)).ToList();
                PlaceActionGroup(node, after, added, occupied);
            }
            return node;
        }

        private static void PlaceActionGroup(Action action, NodeBase source, List<NodeBase> added, List<Rect> occupied)
        {
            Vector2 offset = source == null
                ? Vector2.up * (occupied.Max(r => r.yMax) + LayoutRowGap - added.Min(n => n.Position.y))
                : source.Position + Vector2.right * LayoutColumnStep - action.Position;
            foreach (var node in added) node.Position += offset;

            // Keep the corridor between execution ports free, including when several actions share a hit.
            var inputs = added.Where(n => n != action).ToList();
            if (source != null && inputs.Count > 0 && inputs.All(n => n is EntityClass || n is VariableClass))
            {
                float down = Mathf.Max(0, LayoutRect(source).yMax + LayoutRowGap - inputs.Min(n => n.Position.y));
                foreach (var input in inputs) input.Position += new Vector2(-96, down);
            }

            PlaceBelowObstacles(added, occupied);
        }

        private static void PlaceBelowObstacles(List<NodeBase> added, List<Rect> occupied)
        {
            float shift;
            do
            {
                shift = 0;
                foreach (var node in added)
                {
                    var card = LayoutRect(node);
                    foreach (var other in occupied)
                    {
                        var clearance = Rect.MinMaxRect(other.xMin - 32, other.yMin - LayoutRowGap,
                            other.xMax + 32, other.yMax + LayoutRowGap);
                        if (card.Overlaps(clearance)) shift = Mathf.Max(shift, clearance.yMax - card.yMin);
                    }
                }
                if (shift > 0) foreach (var node in added) node.Position += Vector2.up * shift;
            } while (shift > 0);
        }

        private static GameObject PrefabField(string label, GameObject prefab, string help) =>
            (GameObject)SkillFieldHelp.ObjectField(label, prefab, typeof(GameObject), false, help);

        private const string RuleAimSourceLabel = "高级：按规则选目标";
        private const string RuleAimLabel = "选目标规则 Asset";
        private const string AimSourceHelp = "本节点决定这一发瞄准谁。可直接指定角色、选本次施法名单中的第几人，或在发射时按规则选人。更换投射物配置会保留这里的设置。实际命中谁由碰撞判定决定。";
        private const string RuleAimHelp = "从 Project 拖入共用的选目标规则 Asset。发射时按规则筛选、排序，再取指定序号的角色。缺少规则时跳过这一发。";
        private static readonly string[] AimSources = { "实体输入", "本次施法名单", RuleAimSourceLabel };
        private static readonly string[] RosterShortfallOptions = { "人数不足时跳过", "从第 1 人循环", "选最后一人", "随机选一人" };

        internal static Action.RosterShortfall RosterShortfallField(Action.RosterShortfall current) =>
            (Action.RosterShortfall)SkillFieldHelp.Popup("名单人数不足时", (int)current, RosterShortfallOptions,
                "指定序号有人时直接取那个人。例如实际只有 A、B，第 3 人可跳过、循环取 A、取最后的 B，或在 A、B 中随机取一人。名单为空时跳过。");

        private static void DrawRosterShortfall(Action shot, System.Action<System.Action> change)
        {
            if (shot.castTargetIndex <= 1) return;
            var current = shot.rosterShortfall;
            var picked = RosterShortfallField(current);
            if (picked != current) change(() => shot.rosterShortfall = picked);
        }

        internal static void DrawProjectileAimSource(Action shot, System.Action<System.Action> change, int limit, GraphObject contextGraph = null)
        {
            if (SkillProjectile.DirectionalFor(shot)) return;
            if (contextGraph != null && UsesSampledPointDestination(contextGraph, shot))
            {
                EditorGUILayout.LabelField("落点目标", "上游采样空间位置");
                return;
            }
            GUILayout.Label(new GUIContent("瞄准目标", AimSourceHelp));
            int current = shot.useAimRule ? 2 : shot.castTargetIndex > 0 ? 1 : 0;
            int source = EditorGUILayout.Popup(current, AimSources);
            if (source != current) change(() =>
            {
                if (source == 2) shot.useAimRule = true;
                else SelectCastAim(shot, source == 1 ? Mathf.Max(1, shot.castTargetIndex) : 0);
            });
            if (shot.useAimRule) DrawProjectileAimRule(shot, change, true);
            else if (shot.castTargetIndex > 0)
            {
                int slot = Mathf.Max(1, SkillFieldHelp.DelayedIntField("目标序号", shot.castTargetIndex, "从 1 开始，取本次施法名单中对应位置的角色。"));
                if (slot != shot.castTargetIndex) change(() => shot.castTargetIndex = slot);
                DrawRosterShortfall(shot, change);
                if (slot > limit && shot.rosterShortfall == Action.RosterShortfall.Skip)
                    EditorGUILayout.HelpBox($"名单最多 {limit} 人，取不到第 {slot} 人。", MessageType.Warning);
            }
            DrawAimConditions(shot, change);
        }

        internal static void DrawProjectileAimRule(Action shot, System.Action<System.Action> change, bool compact = false)
        {
            const string label = RuleAimLabel;
            const string help = RuleAimHelp;
            if (compact) GUILayout.Label(label);
            SkillTargetRule picked;
            using (new SkillFieldHelp.Row(label, help))
            {
                picked = (SkillTargetRule)EditorGUILayout.ObjectField(compact ? GUIContent.none : new GUIContent(label,
                    help), shot.aimRule, typeof(SkillTargetRule), false);
            }
            if (picked != shot.aimRule)
                change(() => shot.aimRule = picked);
            var current = shot.aimRule;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (!current && GUILayout.Button("新建选目标规则"))
                {
                    string path = GameSkillContentEditor.SaveAssetPath("新建选目标规则", "选目标规则", "asset", "选择共用规则的保存位置。");
                    if (!string.IsNullOrEmpty(path))
                    {
                        var created = CreateInstance<SkillTargetRule>();
                        AssetDatabase.CreateAsset(created, AssetDatabase.GenerateUniqueAssetPath(path));
                        if (AssetDatabase.Contains(created)) { change(() => shot.aimRule = created); current = created; }
                        else DestroyImmediate(created);
                    }
                }
                if (current && GUILayout.Button("打开共用规则")) EditorUtility.OpenPropertyEditor(current);
            }
            if (!current)
                EditorGUILayout.LabelField("拖入选目标规则后，这枚投射物才会发射。", EditorStyles.wordWrappedMiniLabel);
            if (!shot.projectileSnap || shot.projectileSnap.settings == null)
                EditorGUILayout.HelpBox("发射前还需绑定投射物配置。", MessageType.Info);
            if (!current) return;
            if (current.settings != null)
                EditorGUILayout.LabelField("候选范围", SkillTargetSelection.PoolLabel(current.settings.EffectivePool));
            int position = Mathf.Max(1, shot.castTargetIndex);
            int limit = current.settings?.EffectiveLimit ?? 0;
            if (limit > 1 || position > 1)
            {
                int pickedSlot = SkillFieldHelp.DelayedIntField("规则名单第几人", position, "按规则筛选和排序后的序号取人。");
                if (pickedSlot != position) change(() => shot.castTargetIndex = Mathf.Max(1, pickedSlot));
            }
            DrawRosterShortfall(shot, change);
            if (position > limit && shot.rosterShortfall == Action.RosterShortfall.Skip)
                EditorGUILayout.HelpBox($"规则最多选 {limit} 人，取不到第 {position} 人。", MessageType.Warning);
        }

        private static SkillProjectileSnap ProjectileConfigField(SkillProjectileSnap config)
        {
            const string title = "投射物配置";
            const string help = "选择这次发射使用的配置文件。点「复写」可以单独设置当前节点的这一项。点编辑行右侧的「取消复写」，这一项就恢复使用投射物配置的值。要修改共用的 Prefab 或命中盒，点「打开投射物 Asset」，在 Inspector 里编辑。";
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.HorizontalScope(GUILayout.Width(EditorGUIUtility.labelWidth)))
                {
                    GUILayout.Label(title, GUILayout.ExpandWidth(false));
                    SkillFieldHelp.Button(title, help);
                    GUILayout.FlexibleSpace();
                }
                var field = EditorGUILayout.GetControlRect(false);
                bool repaint = Event.current.type == EventType.Repaint;
                // Keep Unity's picker and drag handling, and draw the value without its generated type suffix.
                Color color = GUI.contentColor;
                SkillProjectileSnap selected;
                try
                {
                    if (repaint) GUI.contentColor = Color.clear;
                    selected = (SkillProjectileSnap)EditorGUI.ObjectField(field, config, typeof(SkillProjectileSnap), false);
                }
                finally { GUI.contentColor = color; }
                field.xMin += 3;
                field.xMax -= 20; // Leave the native picker button visible.
                GUI.Label(field, config ? config.name : "请选择投射物配置", EditorStyles.label);
                return selected;
            }
        }

        private void DrawProjectile(Action node, bool impactNode = false)
        {
            var snap = node.projectileSnap;
            var selected = ProjectileConfigField(snap);
            if (selected != snap)
            {
                Change(() => SetProjectileSnap(node, selected, impactNode));
                snap = selected;
            }
            string saveLabel = snap ? "另存投射物配置" : "新建投射物配置";
            string saveHelp = snap
                ? "将配置原值和本节点的复写合并为新配置。当前节点改用新配置并清除复写，其他节点继续使用原配置。"
                : "从当前投射参数创建配置资产，并绑定到这个节点。保存后，其他技能也可以选择这份配置。";
            bool save;
            using (new SkillFieldHelp.Row(saveLabel, saveHelp))
                save = GUILayout.Button(saveLabel);
            if (save)
            {
                string path = GameSkillContentEditor.SaveAssetPath("保存投射物配置", "投射物配置", "asset", "选择投射物配置的保存位置。");
                if (!string.IsNullOrEmpty(path))
                {
                    SaveProjectileConfig(node, impactNode, path);
                    snap = node.projectileSnap;
                }
            }
            bool bound = snap && snap.settings != null;
            if (!bound)
            {
                string hint = node.projectile != null
                    ? "尚未绑定配置。展开可查看旧节点保存的参数，点「新建投射物配置」可将它们保存成文件并绑定。"
                    : "请选择或新建投射物配置。绑定后才能发射。";
                EditorGUILayout.HelpBox(hint, MessageType.Info);
            }
            var defaults = SkillProjectile.For(node, graph);
            var effective = defaults.WithOverrides(node);
            DrawSocketBake(node, bound);
            if (bound)
            {
                string from = "";
                string aim = effective.EffectiveAim == SkillProjectile.FlightPath.FollowTarget
                    ? "飞行时跟随目标的位置。" : "朝出手时目标所在的位置飞。";
                string contact = "只有碰到瞄准的角色才算命中，其他角色在路上也不会挡下这一发。";
                if (effective.hitRecipients == SkillProjectile.HitRecipients.FirstMatchingEntity && effective.hitTagMode == SkillProjectile.TagMatch.Legacy)
                {
                    string tags = string.Join("、", effective.hitTags.Where(t => !string.IsNullOrWhiteSpace(t))
                        .Select(key => Taco.Gameplay.GameplayTagData.Shared?.FromStorage(key)?.Name ?? key));
                    contact = tags.Length == 0 ? "还没有填写可命中标签，这一发没有可命中的角色。" :
                        "沿途最先碰到且带有这些标签之一的角色会被击中：" + tags + "。";
                }
                else if (effective.hitRecipients == SkillProjectile.HitRecipients.FirstMatchingEntity)
                    contact = "沿途碰到并通过碰撞过滤的角色会被击中。";
                if (UsesSampledPointDestination(graph, node))
                {
                    from = node.sampledPointUsage == SampledPointUsageMode.DropFromAboveSampledPoint
                        ? $"从采样落点上方偏移 ({node.sampledPointSpawnOffset.x:0.#}, {node.sampledPointSpawnOffset.y:0.#}, {node.sampledPointSpawnOffset.z:0.#}) 米处生成，"
                        : "从发射挂点出发，";
                    aim = "飞向上游采样空间落点。";
                    contact = effective.hitRecipients == SkillProjectile.HitRecipients.DesignatedTarget
                        ? "沿途碰到的敌人会被击中。"
                        : contact;
                    if (node.triggerOnPointArrival && node.ClassName == "Projectile")
                        contact += "抵达该空地采样落点时也会触发下游事件。";
                }
                else if (UsesEffectiveSampledPoint(graph, node) && node.sampledPointUsage == SampledPointUsageMode.AtSampledPoint && !effective.IsOrbit)
                {
                    from = "从上游采样空间位置出发，";
                }
                if (effective.IsOrbit)
                {
                    string speedText = string.IsNullOrWhiteSpace(effective.orbitSpeedVariableUid)
                        ? $"{effective.orbitAngularSpeed:0.##}°/秒"
                        : $"读取变量 {effective.orbitSpeedVariableUid}（默认 {effective.orbitAngularSpeed:0.##}°/秒）";
                    string planeText = effective.orbitPlaneAngles == Vector3.zero
                        ? ""
                        : $"，平面倾角 ({effective.orbitPlaneAngles.x:0.##}°, {effective.orbitPlaneAngles.y:0.##}°, {effective.orbitPlaneAngles.z:0.##}°)";
                    from = $"实时跟随施法者，绕半径 {effective.orbitRadius:0.##} 米公转";
                    aim = $"（初相 {effective.orbitStartAngle:0.##}°，角速度 {speedText}，持续 {effective.flightSeconds:0.##} 秒{planeText}）。";
                    if (effective.hitRecipients == SkillProjectile.HitRecipients.DesignatedTarget) contact = "碰到的第一个敌人受击。";
                }
                else if (effective.IsDirectional)
                {
                    from = effective.launchDirection == SkillProjectile.LaunchDirection.CasterForward ? "朝出手时角色的正前方" : "朝出手时挂点的正前方";
                    if (effective.launchAngles != Vector3.zero)
                        from += $"（偏转 {effective.launchAngles.x:0.##}°, {effective.launchAngles.y:0.##}°, {effective.launchAngles.z:0.##}°）";
                    string trajText = effective.EffectiveTrajectory switch
                    {
                        SkillProjectile.TrajectoryType.Sine => "沿正弦曲线飞行",
                        SkillProjectile.TrajectoryType.Waypoints => "沿路径点曲线飞行",
                        _ => "直线飞行"
                    };
                    if (!effective.IsStraight && Mathf.Abs(effective.trajectoryRoll) > .0001f)
                        trajText += $"（轨迹滚转 {effective.trajectoryRoll:0.##}°）";
                    aim = $"{trajText}，最远 {effective.maxDistance:0.##} 米。";
                    if (effective.hitRecipients == SkillProjectile.HitRecipients.DesignatedTarget) contact = "碰到的第一个敌人受击。";
                }
                else if (!effective.IsStraight && Mathf.Abs(effective.trajectoryRoll) > .0001f)
                {
                    aim += $"轨迹顺时针滚转 {effective.trajectoryRoll:0.##}°。";
                }
                if (effective.pierce)
                {
                    string recipients = effective.hitRecipients == SkillProjectile.HitRecipients.DesignatedTarget ? "敌人" : "符合所选标签的角色";
                    contact = $"沿途最多打 {Mathf.Max(1, effective.maxHitActors)} 个不同的{recipients}。";
                    contact += effective.repeatHits ? $"同一角色至少间隔 {Mathf.Max(.01f, effective.repeatInterval):0.##} 秒，每人最多 {Mathf.Max(2, effective.hitsPerActor)} 次。" : "每个角色只打一次。";
                }
                if (effective.hitTagMode != SkillProjectile.TagMatch.Legacy)
                    contact += "接触时还会检查下方配置的阵营和标签条件。";
                if (effective.HasProjectileScale)
                    contact += $"整体缩放 {effective.EffectiveProjectileScale:0.##} 倍（弹体、拖尾与碰撞盒同步等比缩放）。";
                EditorGUILayout.LabelField(from + aim + contact, EditorStyles.wordWrappedLabel);
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bool expanded;
                using (new EditorGUILayout.HorizontalScope())
                {
                    string title = bound ? "投射物配置值（只读）" : "待绑定的投射参数（只读预览）";
                    if (node.projectileOverrideFields != ProjectileField.None || node.OverridesProjectileField(ProjectileField.Speed))
                        title += " · 已有节点复写";
                    expanded = DrawProjectileFoldout(node, title);
                    using (new EditorGUI.DisabledScope(!snap))
                        if (GUILayout.Button("打开投射物 Asset", GUILayout.ExpandWidth(false)))
                            EditorUtility.OpenPropertyEditor(snap);
                }
                if (!expanded) return;
                var preview = defaults.Copy();
                DrawProjectileSettings(preview, (field, draw) =>
                {
                    bool overridden = node.OverridesProjectileField(field);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUILayout.VerticalScope())
                        using (new EditorGUI.DisabledScope(true)) draw(preview);
                        if (overridden)
                            GUILayout.Label("配置原值", EditorStyles.centeredGreyMiniLabel, GUILayout.Width(70));
                        else
                            using (new EditorGUI.DisabledScope(!bound))
                                if (GUILayout.Button("复写", GUILayout.Width(70)))
                                    SetOverride(field == ProjectileField.TrajectoryBake ? effective : defaults);
                    }
                    if (!overridden) return;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label("本节点", EditorStyles.boldLabel, GUILayout.Width(52));
                        using (new EditorGUILayout.VerticalScope())
                        using (var change = new EditorGUI.ChangeCheckScope())
                        {
                            draw(effective);
                            if (change.changed) SetOverride(effective);
                        }
                        if (GUILayout.Button("取消复写", GUILayout.Width(70)))
                        {
                            GUI.FocusControl(null);
                            SetOverride(null);
                        }
                    }
                    void SetOverride(SkillProjectile value) => Change(() =>
                    {
                        node.SetProjectileOverride(field, value);
                        if (field == ProjectileField.LaunchBone && !SkillProjectile.OrbitFor(node)) BakeProjectileBinding(node);
                    });
                }, effective, graph);
            }
        }

        private bool DrawProjectileFoldout(Action node, string title)
        {
            var key = (graph.GetInstanceID(), node.Uid);
            bool expanded = expandedProjectileSettings.Contains(key);
            // The foldout is window state and stays interactive when the node is read-only.
            bool enabled = GUI.enabled;
            bool changed = GUI.changed;
            try
            {
                GUI.enabled = true;
                bool next = EditorGUILayout.Foldout(expanded, title, true);
                if (next != expanded)
                {
                    if (next) expandedProjectileSettings.Add(key);
                    else expandedProjectileSettings.Remove(key);
                }
                return next;
            }
            finally
            {
                GUI.enabled = enabled;
                GUI.changed = changed;
            }
        }

        private void SaveProjectileConfig(Action node, bool impactNode, string path)
        {
            var settings = SkillProjectile.For(node, graph).WithOverrides(node);
            if (settings.impactDuration <= 0f && settings.impactBinding != null && settings.impactBinding.HasValue)
                settings.impactDuration = SkillPrefabField.DefaultDuration(settings.impactBinding);
            if (impactNode && !node.projectileSnap && !node.OverridesProjectileField(ProjectileField.Speed)
                && node.IntValues[0] != (int)SkillPlayback.Style.Projectile && node.FloatValues.Count > 1 && node.FloatValues[1] > 0)
                settings.speed = node.FloatValues[1];
            var asset = CreateInstance<SkillProjectileSnap>();
            asset.settings = settings;
            string uniquePath = AssetDatabase.GenerateUniqueAssetPath(path);
            AssetDatabase.CreateAsset(asset, uniquePath);
            if (!AssetDatabase.Contains(asset))
            {
                DestroyImmediate(asset);
                return;
            }
            Change(() =>
            {
                node.ClearProjectileOverrides();
                SetProjectileSnap(node, asset, impactNode);
            });
        }

        private static void DrawTrajectoryValue(string label, string value, string help)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, value);
                SkillFieldHelp.Button(label, help);
            }
        }

        private static void DrawAimedTrajectoryType(SkillProjectile shot)
        {
            shot.trajectory = (SkillProjectile.TrajectoryType)SkillFieldHelp.Popup(
                "位移轨迹", (int)shot.trajectory,
                new[] { "直线", "公式曲线（正弦）", "路径点", "从发射点向目标取点" },
                "直线、正弦曲线和路径点可分别配置瞄准方式和进度。从发射点向目标取点会固定本段的起点，每帧读取目标挂点。位移等于（初速度 + 加速度 × 已加速秒数）× 已飞秒数。转向下一目标时，从接触点重新起算。");
        }

        private static bool DrawCurveFields(SkillProjectile settings, SkillProjectile active,
            System.Action<ProjectileField, System.Action<SkillProjectile>> Row)
        {
            if (settings.EffectiveTrajectory == SkillProjectile.TrajectoryType.Sine || active.EffectiveTrajectory == SkillProjectile.TrajectoryType.Sine)
            {
                Row(ProjectileField.SineAmplitude, shot => shot.sineAmplitude = SkillFieldHelp.Vector3Field("公式振幅（米）", shot.sineAmplitude, "沿右、上、前三个方向偏移的最大幅度。只想向上拱起时填 (0, 1, 0)。"));
                Row(ProjectileField.SineHalfWaves, shot => shot.sineHalfWaves = Mathf.Clamp(SkillFieldHelp.DelayedIntField("半波数", shot.sineHalfWaves, "1 表示单侧拱起，2 表示先向一侧、再向另一侧。范围 1 至 16。"), 1, 16));
            }
            if (settings.EffectiveTrajectory == SkillProjectile.TrajectoryType.Waypoints || active.EffectiveTrajectory == SkillProjectile.TrajectoryType.Waypoints)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new SkillFieldHelp.Row("路径点", "进度按全程百分比填写。偏移单位为米，沿起点看向瞄准点，X 向右、Y 向上、Z 向前。起点与终点的偏移为零。下图按当前生效的配置绘制飞行曲线。"))
                        EditorGUILayout.LabelField("路径点", EditorStyles.boldLabel);
                    Row(ProjectileField.PathPoints, DrawPathPoints);
                }
            }
            bool hasCurve = settings.EffectiveTrajectory is SkillProjectile.TrajectoryType.Sine or SkillProjectile.TrajectoryType.Waypoints ||
                            active.EffectiveTrajectory is SkillProjectile.TrajectoryType.Sine or SkillProjectile.TrajectoryType.Waypoints;
            if (hasCurve)
            {
                if (!active.IsStraight)
                {
                    Row(ProjectileField.TrajectoryBake, DrawTrajectoryBake);
                    if (active.WantsBakedTrajectory && !active.HasCurrentBake && active != settings)
                        EditorGUILayout.HelpBox("当前曲线与烘焙数据不符。请在投射物配置中重新烘焙，或复写「烘焙轨迹」后为本节点重新烘焙。", MessageType.Warning);
                }
                Row(ProjectileField.TrajectoryRoll, shot => shot.trajectoryRoll = SkillFieldHelp.FloatField(
                    "轨迹滚转角（度）", shot.trajectoryRoll,
                    "从起点看向终点，顺时针绕飞行轴旋转整条曲线。例如基准为正上拱弧线时：0° 为上弧，+90° 为右弧，-90° 为左弧，+45° 为右上斜弧，180° 为下弧。"));
                Row(ProjectileField.PathFacing, shot => shot.pathFacing = (SkillProjectile.PathFacingMode)SkillFieldHelp.Popup(
                    "曲线朝向", (int)shot.pathFacing,
                    new[] { "始终指向终点（默认）", "沿曲线切线转向" },
                    "指向终点保持弹头始终对着目标点；沿切线转向会让飞剑、爪影顺着弧线飞行方向自然拐弯。"));
            }
            return hasCurve;
        }

        private static void DrawTrajectoryBake(SkillProjectile shot)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bool enabled = SkillFieldHelp.Toggle("烘焙轨迹", shot.bakeTrajectory,
                    "开启时把曲线烘焙为局部偏移。每帧只求一次当前位置，碰撞沿跨过的折线逐段检查。更换目标、调整速度和滚转无需重新烘焙。关闭后沿用原有实时采样。");
                bool justEnabled = enabled && !shot.bakeTrajectory;
                shot.bakeTrajectory = enabled;
                if (!enabled || shot.IsStraight) return;
                shot.bakeTolerance = Mathf.Max(.001f, SkillFieldHelp.FloatField("允许偏差（米）", shot.bakeTolerance,
                    "按原曲线与折线在相同进度下的位置偏差自动取点。值越小越贴近原曲线，弯道可能需要更多次扫盒。最小 0.001 米。"));
                if (justEnabled) shot.RebakeTrajectory();
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("烘焙状态", shot.HasCurrentBake ? $"已烘焙 · {shot.BakedPointCount} 个点" : "曲线已变更，需重新烘焙");
                    if (GUILayout.Button("重新烘焙", GUILayout.ExpandWidth(false)))
                    {
                        shot.RebakeTrajectory();
                        GUI.changed = true;
                    }
                    SkillFieldHelp.Button("重新烘焙", "按当前曲线和允许偏差更新烘焙点。修改路径点、公式振幅、半波数或允许偏差后需要重新烘焙。");
                }
            }
        }

        internal static string RedirectTrajectorySummary(Action node)
        {
            var curve = RedirectProjectileAction.TrajectoryOverride(node);
            return curve == null ? "沿用当前轨迹" : curve.trajectory switch
            {
                SkillProjectile.TrajectoryType.Sine => "正弦曲线",
                SkillProjectile.TrajectoryType.Waypoints => $"路径点（{curve.pathPoints.Count} 个）",
                SkillProjectile.TrajectoryType.FromLaunchToTarget => "从接触点向目标取点",
                _ => "直线"
            };
        }

        private void DrawRedirectTrajectory(Action node)
        {
            var current = RedirectProjectileAction.TrajectoryOverride(node);
            bool replace = SkillFieldHelp.Popup("续飞轨迹", current != null ? 1 : 0,
                new[] { "沿用当前轨迹", "重新指定" },
                "转向从本次接触点起飞。沿用会保留上一段实际使用的轨迹。重新指定只改变这把投射物接下来的路线，保留施法快照、命中记录、剑身和拖尾。") == 1;
            if (replace != (current != null))
            {
                Change(() =>
                {
                    if (replace)
                    {
                        node.projectileOverrides ??= new SkillProjectile();
                        node.projectileOverrideFields |= RedirectProjectileAction.TrajectoryFields;
                    }
                    else node.projectileOverrideFields &= ~RedirectProjectileAction.TrajectoryFields;
                });
                return;
            }
            if (!replace) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var edit = current.Copy();
                EditorGUI.BeginChangeCheck();
                DrawAimedTrajectoryType(edit);
                DrawCurveFields(edit, edit, (_, draw) => draw(edit));
                if (EditorGUI.EndChangeCheck()) Change(() => node.projectileOverrides = edit);
                ProjectilePathPreview.Draw(edit);
            }
        }

        internal static void DrawProjectileSettings(SkillProjectile settings,
            System.Action<ProjectileField, System.Action<SkillProjectile>> drawField = null, SkillProjectile effective = null,
            GraphObject contextGraph = null)
        {
            void Row(ProjectileField field, System.Action<SkillProjectile> draw)
            {
                if (drawField == null) draw(settings);
                else drawField(field, draw);
            }

            Row(ProjectileField.LaunchDirection, shot => shot.launchDirection = (SkillProjectile.LaunchDirection)SkillFieldHelp.Popup("发射方向", (int)shot.launchDirection,
                new[] { "瞄准角色", "施法者出手时的正前方", "发射挂点出手时的正前方", "绕施法者公转" },
                "按正前方或绕施法者公转时，无需瞄准角色。绕施法者公转会每帧实时跟随施法者位置绕圈旋转，只有碰到子投射物命中盒的角色才算击中。"));
            var active = effective ?? settings;
            bool directional = active.IsDirectional;
            bool orbit = active.IsOrbit;
            bool linearDirectional = directional && !orbit;
            if (linearDirectional)
                Row(ProjectileField.MaxDistance, shot => shot.maxDistance = Mathf.Max(.01f, SkillFieldHelp.FloatField("最远飞行距离（米）", shot.maxDistance, "从发射点起算。到达此距离仍未碰到合格角色，本发结束。")));
            Row(ProjectileField.Prefab, shot => shot.prefabBinding = SkillPrefabField.Draw("飞行特效 Prefab", shot.prefabBinding, "飞行中的投射物外观。拖入飞剑、法球等预制体；飞行速度和命中范围分别由下方设置控制。", out _, out _));
            Row(ProjectileField.Trail, shot => shot.trailBinding = SkillPrefabField.Draw("拖尾特效 Prefab", shot.trailBinding, "投射物飞行时跟随的尾迹预制体。留空会省略尾迹。", out _, out _));
            Row(ProjectileField.TrailSeconds, shot => shot.trailSeconds = Mathf.Max(0, SkillFieldHelp.FloatField("拖尾消散（秒）", shot.trailSeconds, "飞行结束后停止发射尾迹粒子，并在这里指定的秒数后移除拖尾对象。")));
            Row(ProjectileField.LaunchBone, shot => shot.launchBone = SkillFieldHelp.TextField("发射挂点", shot.launchBone ?? "", orbit ? "在施法者模型中查找这个名字的骨骼或子物体，将其作为公转圆心的参考挂点。留空时使用角色根部。" : "在施法者模型中查找这个名字的骨骼或子物体，将其作为投射物起点。留空时使用角色根部。"));
            Row(ProjectileField.LaunchOffset, shot => shot.launchOffset = SkillFieldHelp.Vector3Field(orbit ? "圆心偏移（角色局部）" : "发射偏移（角色局部）", shot.launchOffset, orbit ? "在发射挂点上偏移公转圆心，例如填 (0, 1, 0) 表示绕角色腰部高度公转。" : "在发射挂点上，按施法者自身朝向移动起点。X、Y、Z 分别对应角色的右方、上方、前方，单位为米。"));
            if (!string.IsNullOrWhiteSpace(active.launchBone) || !string.IsNullOrWhiteSpace(settings.launchBone) ||
                settings.launchOffsetSpace != SkillProjectile.OffsetSpace.CasterRotation ||
                active.launchOffsetSpace != SkillProjectile.OffsetSpace.CasterRotation)
            {
                Row(ProjectileField.LaunchOffsetSpace, shot => shot.launchOffsetSpace = (SkillProjectile.OffsetSpace)SkillFieldHelp.Popup(
                    "偏移参考系", (int)shot.launchOffsetSpace,
                    new[] { "施法者朝向（默认）", "跟随发射挂点骨骼旋转" },
                    "默认按施法者根部的右、上、前计算发射偏移；选跟随挂点骨骼时，偏移随武器或手部骨骼的实时旋转一起转动。"));
                if (string.IsNullOrWhiteSpace(active.launchBone) && active.launchOffsetSpace == SkillProjectile.OffsetSpace.LaunchSocket)
                    EditorGUILayout.HelpBox("当前未填写发射挂点，偏移参考系将回退使用施法者朝向；填写发射挂点后按骨骼旋转生效。", MessageType.Info);
            }
            Row(ProjectileField.LaunchOffsetRotation, shot => shot.launchOffsetRotation = SkillFieldHelp.Vector3Field(
                "发射偏移旋转（度）", shot.launchOffsetRotation,
                "将上方的发射偏移（围绕偏移旋转中心）按欧拉角旋转。例如背后环形排布飞剑时，Asset 填正上方偏移，各节点只复写 Z 轴角度即可排成一圈。"));
            if (settings.launchOffsetRotation != Vector3.zero || active.launchOffsetRotation != Vector3.zero ||
                settings.launchOffsetPivot != Vector3.zero || active.launchOffsetPivot != Vector3.zero)
            {
                Row(ProjectileField.LaunchOffsetPivot, shot => shot.launchOffsetPivot = SkillFieldHelp.Vector3Field(
                    "偏移旋转中心（米）", shot.launchOffsetPivot,
                    "发射偏移旋转所围绕的局部中心点。例如填 (0, 1.2, 0) 表示围绕角色胸口高度旋转发射点；留 (0, 0, 0) 表示围绕挂点原点旋转。"));
            }
            if (orbit)
            {
                DrawTrajectoryValue("飞行路线", "实时跟随施法者移动并绕其公转", "以出手瞬间施法者的水平正前方为 0° 相位基准，圆心每帧跟随施法者位置；施法者退场时自动结束。");
                Row(ProjectileField.OrbitRadius, shot => shot.orbitRadius = Mathf.Max(.01f, SkillFieldHelp.FloatField("公转半径（米）", shot.orbitRadius, "子投射物距离公转圆心的水平半径，圈内未碰到本投射物命中盒的区域不会误判。")));
                Row(ProjectileField.OrbitAngularSpeed, shot => shot.orbitAngularSpeed = Mathf.Clamp(SkillFieldHelp.FloatField("公转角速度（度/秒）", shot.orbitAngularSpeed, "每秒旋转的角度（范围 -7200 至 7200）。填 360 表示 1 秒顺时针转一圈，填负数表示逆时针旋转，填 0 表示固定相位伴随移动。绑定下方变量时作为未传值时的回退角速度。"), -SkillProjectile.MaxOrbitAngularSpeed, SkillProjectile.MaxOrbitAngularSpeed));
                Row(ProjectileField.OrbitSpeedVariable, shot => shot.orbitSpeedVariableUid = DrawOrbitSpeedVariableField(contextGraph, shot.orbitSpeedVariableUid, "可选选择本技能声明的数值型动态变量（DynamicVariables）。施放时若外部通过 SetDynamicValue 传入或技能配置了默认值，本次发射优先使用该变量作为公转角速度（度/秒）。"));
                Row(ProjectileField.OrbitStartAngle, shot => shot.orbitStartAngle = SkillFieldHelp.FloatField("初始相位角（度）", shot.orbitStartAngle, "0° 对应出手时施法者正前方，90° 为右侧。制作 3 枚均匀分布的护身球可共用同一配置并在 3 个节点分别复写 0、120、240。"));
                Row(ProjectileField.OrbitPlaneAngles, shot => shot.orbitPlaneAngles = SkillFieldHelp.Vector3Field(
                    "公转平面倾角（度）", shot.orbitPlaneAngles,
                    "旋转整个公转圆环平面（X 前后倾、Y 水平偏角、Z 左右斜环）。例如两个节点分别复写 Z 为 +35 和 -35 可组成交叉双环护体，X 填 90 可做背后竖直旋转光轮。"));
                Row(ProjectileField.VisualRotation, shot => shot.visualRotation = SkillFieldHelp.Vector3Field(
                    "弹体与命中盒旋转（度）", shot.visualRotation,
                    "调整飞行特效与命中盒自身的局部俯仰（X）、偏航（Y）、滚转（Z）角度。"));
                Row(ProjectileField.ProjectileScale, shot => shot.projectileScale = Mathf.Max(.01f, SkillFieldHelp.FloatField(
                    "投射物整体缩放", shot.EffectiveProjectileScale,
                    "按比例整体缩放飞行弹体（普通粒子、粒子 Mesh、普通 Mesh）、拖尾宽度以及碰撞命中盒尺寸。默认 1.0 为原尺寸，填 2.0 整体放大两倍；各节点可点「复写」单独调整。")));
                Row(ProjectileField.FlightSeconds, shot => shot.flightSeconds = Mathf.Max(.001f, SkillFieldHelp.FloatField("公转时长（秒）", shot.flightSeconds, "从这一发出手开始绕身公转的持续秒数。")));
                ProjectilePathPreview.DrawOrbit(active);
            }
            else
            {
                if (directional)
                {
                    Row(ProjectileField.LaunchAngles, shot => shot.launchAngles = SkillFieldHelp.Vector3Field(
                        "发射方向偏转（度）", shot.launchAngles,
                        "在正前方基础上偏转发射角度：X 为俯仰（正值向下俯射、负值仰射），Y 为水平偏航（做扇形散射时各节点填 -20、0、+20），Z 为滚转。"));
                }
                else
                {
                    Row(ProjectileField.TargetBone, shot => shot.targetBone = SkillFieldHelp.TextField("目标挂点", shot.targetBone ?? "", "在被瞄准角色的模型中查找这个名字的骨骼或子物体，将其作为飞行终点的参考位置。"));
                    Row(ProjectileField.ImpactOffset, shot => shot.impactOffset = SkillFieldHelp.Vector3Field("目标偏移（角色局部）", shot.impactOffset, "从目标挂点出发，按目标自身朝向偏移飞行终点。X、Y、Z 分别对应右、上、前，单位为米。"));
                }
                if (!directional)
                {
                    Row(ProjectileField.Trajectory, DrawAimedTrajectoryType);
                }
                else
                {
                    Row(ProjectileField.Trajectory, shot =>
                    {
                        int current = shot.trajectory == SkillProjectile.TrajectoryType.FromLaunchToTarget ? 0 : (int)shot.trajectory;
                        int picked = SkillFieldHelp.Popup(
                            "位移轨迹", current,
                            new[] { "直线", "公式曲线（正弦）", "路径点" },
                            "定向投射物可沿出手方向直线飞行，或沿该方向叠加正弦曲线、路径点曲线。");
                        if (picked != current)
                            shot.trajectory = (SkillProjectile.TrajectoryType)picked;
                    });
                    if (active.trajectory == SkillProjectile.TrajectoryType.FromLaunchToTarget)
                        EditorGUILayout.HelpBox("原轨迹「从发射点向目标取点」需要瞄准角色，当前定向模式下自动按「直线」执行；切回瞄准角色后恢复原轨迹。", MessageType.Info);
                }
                bool launchToTarget = active.EffectiveTrajectory == SkillProjectile.TrajectoryType.FromLaunchToTarget;
                if (linearDirectional)
                {
                    string routeLabel = active.EffectiveTrajectory switch
                    {
                        SkillProjectile.TrajectoryType.Sine => "沿出手方向按正弦曲线飞行",
                        SkillProjectile.TrajectoryType.Waypoints => "沿出手方向按路径点飞行",
                        _ => "沿出手方向直线飞行"
                    };
                    DrawTrajectoryValue("飞行路线", routeLabel, "出手后转身不会改变已经发出的投射物。");
                }
                else if (launchToTarget)
                    DrawTrajectoryValue("瞄准方式", "持续瞄准目标", "此轨迹每帧使用目标挂点的当前位置。");
                else
                    Row(ProjectileField.Path, shot => shot.path = (SkillProjectile.FlightPath)SkillFieldHelp.Popup("瞄准方式", (int)shot.path, new[] { "出手时锁点", "持续瞄准目标" }, "锁点会记录出手时的位置。持续瞄准会在飞行中读取目标挂点的位置，两种方式都能搭配任意轨迹。"));
                if (DrawCurveFields(settings, active, Row))
                {
                    if (!directional && (!string.IsNullOrWhiteSpace(active.launchBone) || !string.IsNullOrWhiteSpace(settings.launchBone) ||
                        settings.inheritSocketRoll || active.inheritSocketRoll))
                    {
                        Row(ProjectileField.InheritSocketRoll, shot => shot.inheritSocketRoll = SkillFieldHelp.Toggle(
                            "沿用发射挂点滚转", shot.inheritSocketRoll,
                            "以发射挂点骨骼的上方轴作为曲线初始正上方，再叠加轨迹滚转角。"));
                    }
                    Row(ProjectileField.SyncVisualRoll, shot => shot.syncVisualWithTrajectoryRoll = SkillFieldHelp.Toggle(
                        "弹体跟随轨迹滚转", shot.syncVisualWithTrajectoryRoll,
                        "开启后，飞行特效与命中盒会跟随轨迹滚转角同步倾斜（例如斜劈弧线的刀光自动斜倾同样角度）。"));
                }
                Row(ProjectileField.VisualRotation, shot => shot.visualRotation = SkillFieldHelp.Vector3Field(
                    "弹体与命中盒旋转（度）", shot.visualRotation,
                    "调整飞行特效与命中盒自身的局部俯仰（X）、偏航（Y）、滚转（Z）角度。例如同一个横版月牙刀光 Prefab，复写 Z 为 0、45、-45、90 即可分别打出横斩、左斜斩、右斜斩、竖劈。"));
                Row(ProjectileField.ProjectileScale, shot => shot.projectileScale = Mathf.Max(.01f, SkillFieldHelp.FloatField(
                    "投射物整体缩放", shot.EffectiveProjectileScale,
                    "按比例整体缩放飞行弹体（普通粒子、粒子 Mesh、普通 Mesh）、拖尾宽度以及碰撞命中盒尺寸。默认 1.0 为原尺寸，填 2.0 整体放大两倍；各节点可点「复写」单独调整。")));
                ProjectilePathPreview.Draw(active);
                if (launchToTarget)
                    DrawTrajectoryValue("飞行进度", "从发射点按位移取点", "位移 = (初速度 + 加速度 × 已加速秒数) × 已飞秒数，沿当前起点到目标的方向取点。");
                else
                {
                    Row(ProjectileField.ProgressMode, shot =>
                    {
                        bool curve = !active.IsStraight;
                        var options = curve
                            ? new[] { "按初速度和加速度", "指定飞行时长", "从发射点按位移取点" }
                            : new[] { "按初速度和加速度", "指定飞行时长" };
                        int current = !curve && shot.progressMode == SkillProjectile.ProgressMode.FromLaunch ? 0 : (int)shot.progressMode;
                        int picked = SkillFieldHelp.Popup("飞行进度", current, options, curve
                            ? "按速度推进时，按发射时的距离换算进度。指定时长时，按经过时间换算进度。从发射点取点时，用（初速度 + 加速度 × 已加速秒数）× 已飞秒数除以到瞄准点的直线距离，再按此进度取曲线上的位置。"
                            : "按速度从当前位置继续飞，或在指定秒数内走完全程。");
                        if (picked != current) shot.progressMode = (SkillProjectile.ProgressMode)picked;
                    });
                    if (active.IsStraight && active.progressMode == SkillProjectile.ProgressMode.FromLaunch)
                        EditorGUILayout.HelpBox("已保留曲线取点进度。当前直线按初速度和加速度推进，切回曲线后恢复取点。", MessageType.Info);
                }
                if (!launchToTarget && (settings.progressMode == SkillProjectile.ProgressMode.Duration || effective?.progressMode == SkillProjectile.ProgressMode.Duration))
                    Row(ProjectileField.FlightSeconds, shot => shot.flightSeconds = Mathf.Max(.001f, SkillFieldHelp.FloatField("飞行时长（秒）", shot.flightSeconds, "从这一发出手开始计时，每发独立。路径点进度 50% 对应固定时长的一半。")));
                if (launchToTarget || settings.progressMode != SkillProjectile.ProgressMode.Duration || (effective != null && effective.progressMode != SkillProjectile.ProgressMode.Duration))
                {
                    Row(ProjectileField.Speed, shot => shot.speed = Mathf.Max(.01f, SkillFieldHelp.FloatField("初速度（米/秒）", shot.speed, "设置投射物刚发射时每秒飞行的距离。例如填 10，且加速度为 0 时，每秒飞行 10 米。")));
                    Row(ProjectileField.Acceleration, shot => shot.acceleration = SkillFieldHelp.FloatField("加速度（米/秒²）", shot.acceleration, "逐步推进时，每秒按此值改变速度。从发射点按位移取点时，用初速度加上此值乘已加速秒数，再乘已飞秒数。填 0 时匀速飞行。"));
                    if (active.acceleration != 0f && (launchToTarget || active.progressMode != SkillProjectile.ProgressMode.Duration))
                        Row(ProjectileField.AccelerationDelay, shot => shot.accelerationDelay = Mathf.Max(0f, SkillFieldHelp.FloatField(
                            "加速延迟（秒）", shot.accelerationDelay, "先按初速度飞行，经过指定秒数后才开始加速或减速。填 0 时立即生效。转向新目标时从本段起点重新计时。")));
                }
                if (!directional) Row(ProjectileField.TrackingTimeout, shot => shot.trackingTimeout = Mathf.Max(.01f, SkillFieldHelp.FloatField("最长追踪（秒）", shot.trackingTimeout, "追踪移动目标时最多飞行多久。超过这段时间便结束追踪。")));
            }
            EditorGUILayout.LabelField("碰到角色时", EditorStyles.boldLabel);
            Row(ProjectileField.Pierce, shot => shot.pierce = SkillFieldHelp.Popup("命中后", shot.pierce ? 1 : 0,
                new[] { "打中第一个就停", "穿过去，继续飞" }, "穿透会沿原路线继续飞，到达终点或用完命中次数后结束。首碰模式保留已有的命中转向连线。") == 1);
            bool piercing = (effective ?? settings).pierce;
            if (piercing)
            {
                Row(ProjectileField.MaxHitActors, shot => shot.maxHitActors = Mathf.Max(1, SkillFieldHelp.DelayedIntField("最多打几个不同角色", shot.maxHitActors, "每一发单独计数。已打过的角色再次受击不占新人名额。")));
                Row(ProjectileField.RepeatHits, shot => shot.repeatHits = SkillFieldHelp.Popup("同一角色", shot.repeatHits ? 1 : 0,
                    new[] { "只打一次", "允许再次命中" }, "同一个角色的多个受击盒只算一个人。允许重复时，仍须在命中窗口内实际接触。") == 1);
                if ((effective ?? settings).repeatHits)
                {
                    Row(ProjectileField.RepeatInterval, shot => shot.repeatInterval = Mathf.Max(.01f, SkillFieldHelp.FloatField("同一角色命中间隔（秒）", shot.repeatInterval, "从这一发上次碰到这个角色起算。仍在盒内或再次接触，且间隔已到，才会再命中。")));
                    Row(ProjectileField.HitsPerActor, shot => shot.hitsPerActor = Mathf.Max(2, SkillFieldHelp.DelayedIntField("每个角色最多受击次数", shot.hitsPerActor, "包含第一次。例如填 2，每个角色最多触发两次命中。")));
                }
            }
            Row(ProjectileField.HitRecipients, shot => shot.hitRecipients = (SkillProjectile.HitRecipients)SkillFieldHelp.Popup("可命中对象", (int)shot.hitRecipients,
                new[] { piercing ? "沿途的敌人" : directional ? "沿途第一个敌人" : "只可打中瞄准的角色", piercing ? "沿途符合标签的角色" : "打中沿途第一个符合标签的角色" }, "在命中盒开启期间检测实际接触。角色离开飞行路线时，这一发可能落空。"));
            Row(ProjectileField.HitTags, DrawProjectileHitTags);
            Row(ProjectileField.HitBoxSize, shot => shot.hitBoxSize = Vector3.Max(Vector3.one * .01f, SkillFieldHelp.Vector3Field("命中盒尺寸（米）", shot.hitBoxSize, "投射物检测受击体所用盒子的基础宽、高、深，对应 X、Y、Z。调整上方「投射物整体缩放」时，碰撞盒会按相同比例自动等比缩放。")));
            if (active.HasProjectileScale)
            {
                DrawTrajectoryValue(
                    "缩放后命中盒尺寸",
                    $"{active.EffectiveHitBoxSize.x:0.###} × {active.EffectiveHitBoxSize.y:0.###} × {active.EffectiveHitBoxSize.z:0.###} 米",
                    $"由基础命中盒尺寸按整体缩放 {active.EffectiveProjectileScale:0.###} 倍等比缩放得出。");
            }
            Row(ProjectileField.HitBoxStart, shot => shot.hitBoxStart = Mathf.Max(0, SkillFieldHelp.FloatField("命中盒开启（发射后秒数）", shot.hitBoxStart, "从投射物发射开始，延迟多久才允许检测接触。填 0 会从发射位置开始检测。")));
            Row(ProjectileField.HitBoxSeconds, shot => shot.hitBoxSeconds = Mathf.Max(0, SkillFieldHelp.FloatField("开启时长（0 至飞行结束）", shot.hitBoxSeconds, "从命中盒开启开始，可以检测接触的持续秒数。填 0 会一直检测到飞行结束。")));
            Row(ProjectileField.HitBoxOffset, shot => shot.hitBoxOffset = SkillFieldHelp.Vector3Field("命中盒偏移（飞行局部）", shot.hitBoxOffset, "相对于投射物的位置移动命中盒中心。Z 沿飞行方向，X 和 Y 分别向右、向上，单位为米。"));
            if (active.HasProjectileScale && active.hitBoxOffset != Vector3.zero)
            {
                DrawTrajectoryValue(
                    "缩放后命中盒偏移",
                    $"({active.EffectiveHitBoxOffset.x:0.###}, {active.EffectiveHitBoxOffset.y:0.###}, {active.EffectiveHitBoxOffset.z:0.###}) 米",
                    $"由基础命中盒偏移按整体缩放 {active.EffectiveProjectileScale:0.###} 倍等比缩放得出。");
            }
            Row(ProjectileField.HitLayers, shot =>
            {
                int mask = UnityEditorInternal.InternalEditorUtility.LayerMaskToConcatenatedLayersMask(shot.hitLayers);
                int picked = SkillFieldHelp.MaskField("受击层", mask, UnityEditorInternal.InternalEditorUtility.layers, "选择参与接触检测的 Unity 物理层。");
                if (picked != mask) shot.hitLayers = UnityEditorInternal.InternalEditorUtility.ConcatenatedLayersMaskToLayerMask(picked);
            });
            Row(ProjectileField.Impact, shot =>
            {
                shot.impactBinding = SkillPrefabField.Draw("命中特效 Prefab", shot.impactBinding, "投射物接触有效受击体时，在接触点生成的特效预制体。", out bool impactChanged, out var impactPrefab);
                if (impactChanged && drawField == null)
                    shot.impactDuration = SkillPrefabField.DefaultDuration(impactPrefab);
            });
            var activeImpact = (effective ?? settings).impactBinding;
            if ((activeImpact != null && activeImpact.HasValue) || (settings.impactBinding != null && settings.impactBinding.HasValue) || settings.impactDuration > 0f)
            {
                Row(ProjectileField.ImpactDuration, shot =>
                    shot.impactDuration = SkillPrefabField.DrawDurationWithReset(
                        "命中特效辅助时间（秒）",
                        shot.impactDuration,
                        (effective ?? shot).impactBinding,
                        "拖入命中特效时自动按粒子时长填充，可手动修改；点击右侧「重置辅助时间」可按当前 Prefab 重新计算。运行时按此时长回收特效并归还引用。"));
            }
            Row(ProjectileField.ImpactScale, shot => shot.impactScale = Mathf.Max(0, SkillFieldHelp.FloatField("命中特效缩放", shot.impactScale, "按比例缩放命中特效的外观。1 为原尺寸，2 为两倍；碰撞范围由命中盒尺寸控制。")));
        }

        private static void DrawPathPoints(SkillProjectile shot)
        {
            for (int i = 0; i < shot.pathPoints.Count; i++)
            {
                var point = shot.pathPoints[i];
                float lower = i == 0 ? .01f : shot.pathPoints[i - 1].progress * 100 + .01f;
                float upper = i + 1 == shot.pathPoints.Count ? 99.99f : shot.pathPoints[i + 1].progress * 100 - .01f;
                using (new EditorGUILayout.HorizontalScope())
                {
                    float percent = SkillFieldHelp.FloatField($"点 {i + 1} · 全程进度（%）", point.progress * 100, "这个点位于整条轨迹的百分之几。0% 是起点，100% 是瞄准点。");
                    if (percent != point.progress * 100) point.progress = Mathf.Clamp(percent, lower, upper) / 100;
                    if (GUILayout.Button("移除", GUILayout.Width(48)))
                    {
                        shot.pathPoints.RemoveAt(i--);
                        GUI.changed = true;
                        continue;
                    }
                }
                point.offset = SkillFieldHelp.Vector3Field("相对偏移（米）", point.offset, "相对于该进度的直线位置向右、向上、向前偏移多少米。负 X 会飞向左侧。");
                shot.pathPoints[i] = point;
            }
            if (GUILayout.Button("添加路径点"))
            {
                // Insert in the widest free interval, including the gap before the first point.
                float widest = 0, previous = 0, midpoint = .5f;
                int insert = 0;
                for (int i = 0; i <= shot.pathPoints.Count; i++)
                {
                    float next = i == shot.pathPoints.Count ? 1 : shot.pathPoints[i].progress;
                    if (next - previous > widest)
                    {
                        widest = next - previous;
                        midpoint = (previous + next) * .5f;
                        insert = i;
                    }
                    previous = next;
                }
                if (widest >= .0002f) shot.pathPoints.Insert(insert, new ProjectilePathPoint { progress = midpoint });
                GUI.changed = true;
            }
        }

        private const string ProjectileHitTagModeHelp =
            "【碰撞时检查标签（决定投射物飞过去能撞中谁）】\n\n" +
            "• 这句话干嘛用：发射前的「瞄准目标」只决定飞向谁；而这里决定飞行途中命中盒【实际擦碰到某个角色时】，算不算有效命中。\n\n" +
            "• 四种模式怎么选：\n" +
            "  • 沿用可命中对象与原配置：保持旧投射物默认行为（通常只打瞄准目标或指定敌方）；\n" +
            "  • 匹配任一条件（OR）：碰到的角色只要满足下面任意一条标签条件就算打中；\n" +
            "  • 匹配全部条件（AND）：碰到的角色必须同时满足下面每一条标签条件才算打中；\n" +
            "  • 标签不限：只看下方「受击者相对施法者」的阵营关系，不再额外卡标签。";

        private const string ProjectileHitRelationHelp =
            "【受击者相对施法者】\n\n" +
            "• 敌方：只撞对面阵营的敌人（最常用，防止飞剑把自家队友挡了）；\n" +
            "• 友方：只撞同阵营友军（适合发射治疗弹、增益球）；\n" +
            "• 阵营不限：敌我双方只要满足下方标签都能撞中。";

        private const string ProjectileAimConditionTypeHelp =
            "【发射选目标筛选条件】\n\n" +
            "• 每一条都是必须同时满足（AND）的门槛，目标全部通过才会被选为本次发射对象；\n" +
            "• 选「候选 Unit 标签判断」时，可按树形父子标签筛选目标（例如只瞄准挂了标记子标签或 Boss 标签的敌人）。";

        private static void DrawProjectileHitTags(SkillProjectile shot)
        {
            var mode = (SkillProjectile.TagMatch)SkillFieldHelp.Popup("碰撞时检查标签", (int)shot.hitTagMode,
                new[] { "沿用可命中对象与原配置", "匹配任一条件", "匹配全部条件", "标签不限" },
                ProjectileHitTagModeHelp);
            if (mode != shot.hitTagMode)
            {
                if (shot.hitTagMode == SkillProjectile.TagMatch.Legacy && shot.hitTagConditions.Count == 0)
                    foreach (string key in shot.hitTags)
                    {
                        var tag = Taco.Gameplay.GameplayTagData.Shared?.FromStorage(key);
                        shot.hitTagConditions.Add(tag == null ? new UnitTagQuery { legacyKey = key } : new UnitTagQuery { guid = tag.Guid });
                    }
                shot.hitTagMode = mode;
            }
            if (mode == SkillProjectile.TagMatch.Legacy)
            {
                if (shot.hitRecipients == SkillProjectile.HitRecipients.FirstMatchingEntity)
                {
                    string old = string.Join("、", shot.hitTags.Select(k => Taco.Gameplay.GameplayTagData.Shared?.FromStorage(k)?.Name ?? k));
                    EditorGUILayout.LabelField("原有过滤（任一匹配）", old.Length == 0 ? "列表为空，无法命中" : old);
                }
                return;
            }
            shot.hitRelation = (SkillProjectile.Relation)SkillFieldHelp.Popup("受击者相对施法者", (int)shot.hitRelation,
                new[] { "阵营不限", "敌方", "友方" }, ProjectileHitRelationHelp);
            if (mode == SkillProjectile.TagMatch.Unrestricted) return;
            for (int i = 0; i < shot.hitTagConditions.Count; i++)
            {
                var row = shot.hitTagConditions[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    if (!string.IsNullOrEmpty(row.legacyKey))
                        EditorGUILayout.LabelField("原 MCC 标签（精确匹配）", row.legacyKey);
                    var next = GameplayTagEditor.Field("候选 Unit 的 Tag", row.guid, GameplayTagEditor.QueryTagHelp);
                    if (next != row.guid) { row.guid = next; row.legacyKey = null; }
                    if (string.IsNullOrEmpty(row.legacyKey))
                    {
                        row.exclude = SkillFieldHelp.Popup("判断", row.exclude ? 1 : 0, new[] { "包含", "不包含" }, GameplayTagEditor.QueryExcludeHelp) == 1;
                        row.includeChildren = SkillFieldHelp.Toggle("包含子标签", row.includeChildren, GameplayTagEditor.QueryIncludeChildrenHelp);
                    }
                    shot.hitTagConditions[i] = row;
                    if (GUILayout.Button("移除此条件")) { shot.hitTagConditions.RemoveAt(i--); GUI.changed = true; }
                }
            }
            if (GUILayout.Button("添加可命中标签")) { shot.hitTagConditions.Add(new UnitTagQuery { includeChildren = true }); GUI.changed = true; }
            if (shot.hitTagConditions.Count == 0) EditorGUILayout.HelpBox("尚无可命中的标签。添加条件，或选择「标签不限」。", MessageType.Info);
        }

        private static void DrawAimConditions(Action shot, System.Action<System.Action> change)
        {
            var conditions = shot.aimConditions;
            int count = conditions?.Count ?? 0;
            using (new SkillFieldHelp.Row("发射选目标条件", "每行可填原有条件或拖入规则 Asset，同一个角色要通过所有行。每份 Asset 按自己的范围、排序和人数选人。本节点按规则选目标时，从通过这些条件的人中按该规则挑选。沿用原有瞄准目标时，目标通过所有条件才发射。"))
                EditorGUILayout.LabelField("发射选目标条件（全部满足 AND）", count + " 项");
            for (int i = 0; i < count; i++)
            {
                var row = conditions[i];
                using var edit = new EditorGUI.ChangeCheckScope();
                using (new EditorGUILayout.HorizontalScope())
                {
                    row.useAsset = EditorGUILayout.Popup("条件 " + (i + 1), row.useAsset ? 1 : 0, new[] { "原有条件", "规则 Asset" }) == 1;
                    if (GUILayout.Button("移除", GUILayout.Width(45)))
                    {
                        change(() => conditions.RemoveAt(i));
                        GUI.changed = true;
                        return;
                    }
                }
                if (row.useAsset)
                {
                    row.asset = (SkillTargetRule)EditorGUILayout.ObjectField("必须被这份规则选中", row.asset, typeof(SkillTargetRule), false);
                    if (!row.asset) EditorGUILayout.LabelField("请拖入规则。此行留空时没有合格目标。", EditorStyles.wordWrappedMiniLabel);
                }
                else
                {
                    var prevLocal = row.local;
                    row.local = (Action.AimCondition.Local)SkillFieldHelp.Popup("筛选条件", (int)row.local, new[] {
                        "目标存活", "在指定半径内", "生命比例不超过", "本枚投射物尚未接触", "本次施法的投射物均未接触", "候选 Unit 标签判断" },
                        ProjectileAimConditionTypeHelp);
                    if (row.local == Action.AimCondition.Local.UnitTag)
                    {
                        if (prevLocal != Action.AimCondition.Local.UnitTag && string.IsNullOrEmpty(row.unitTag.guid) && string.IsNullOrEmpty(row.unitTag.legacyKey))
                            row.unitTag.includeChildren = true;
                        row.unitTag.guid = GameplayTagEditor.Field("候选 Unit 的 Tag", row.unitTag.guid, GameplayTagEditor.QueryTagHelp);
                        row.unitTag.exclude = SkillFieldHelp.Popup("判断", row.unitTag.exclude ? 1 : 0, new[] { "包含", "不包含" }, GameplayTagEditor.QueryExcludeHelp) == 1;
                        row.unitTag.includeChildren = SkillFieldHelp.Toggle("包含子标签", row.unitTag.includeChildren, GameplayTagEditor.QueryIncludeChildrenHelp);
                    }
                    if (row.local == Action.AimCondition.Local.Radius) row.radius = Mathf.Max(0, EditorGUILayout.FloatField("半径（米）", row.radius));
                    if (row.local == Action.AimCondition.Local.HealthPercent) row.healthPercent = EditorGUILayout.Slider("生命比例上限（%）", row.healthPercent, 0, 100);
                }
                if (edit.changed) change(() => conditions[i] = row);
            }
            if (GUILayout.Button("添加 AND 条件"))
            {
                change(() => (shot.aimConditions ??= new List<Action.AimCondition>()).Add(
                    new Action.AimCondition { radius = 8, healthPercent = 50, unitTag = new UnitTagQuery { includeChildren = true } }));
                GUI.changed = true;
            }
        }

        private void BakeProjectileBinding(Action node)
        {
            if (node.projectileSnap && (node.socketBake?.enabled == true || !string.IsNullOrEmpty(BakeBone(node))))
                TryAutoBakeSocket(graph, node);
        }

        private void SetProjectileSnap(Action node, SkillProjectileSnap snap, bool impactNode)
        {
            node.projectileSnap = snap;
            node.requiresProjectileSnap = true;
            if (snap) node.projectile = null;
            if (impactNode && snap)
            {
                node.IntValues[0] = (int)SkillPlayback.Style.Projectile;
                node.EnsureArrivalPort();
            }
            BakeProjectileBinding(node);
        }

        private void DrawBoneHitbox(Action node)
        {
            var settings = node.boneHitbox;
            if (settings == null) return;
            EditorGUILayout.LabelField("角色或武器上的命中盒", EditorStyles.boldLabel);
            var nextBinding = SkillPrefabField.Draw("角色或武器 Prefab", settings.prefabBinding,
                "拖入带有命中盒的角色或装备 Prefab。剑刃等挂点下的 BoxCollider 请取消勾选组件，让技能在挥击期间读取它的形状。",
                out bool prefabChanged, out var prefab, requireResources: false);
            if (prefabChanged) Change(() =>
            {
                settings.prefabBinding = nextBinding;
                SkillPrefabField.ConfigureBoneHitbox(settings, prefab, null);
            });
            var currentBox = SkillPrefabField.ResolveBoneHitboxCollider(settings, out prefab);
            if (prefab)
            {
                var boxes = prefab.GetComponentsInChildren<BoxCollider>(true).Where(box => !box.enabled).ToArray();
                var labels = new[] { "请选择命中盒" }.Concat(boxes.Select(box =>
                    box.transform == prefab.transform ? prefab.name : SkillBoneHitbox.RelativePath(prefab.transform, box.transform))).ToArray();
                int index = System.Array.IndexOf(boxes, currentBox) + 1;
                int chosen = SkillFieldHelp.Popup("命中盒挂点", index, labels, "选择运行时随骨骼移动的盒子。挂点路径须能在施法者身上唯一匹配。");
                if (chosen != index)
                {
                    Change(() =>
                    {
                        SkillPrefabField.ConfigureBoneHitbox(settings, prefab, chosen > 0 ? boxes[chosen - 1] : null);
                        if (chosen > 0) TryAutoBakeSocket(graph, node);
                    });
                    currentBox = SkillPrefabField.ResolveBoneHitboxCollider(settings, out prefab);
                }
                if (currentBox) EditorGUILayout.LabelField("盒子尺寸（局部）", currentBox.size.ToString("0.###"));
                if (boxes.Length == 0) EditorGUILayout.HelpBox("请先在武器或角色 Prefab 的挂点下添加 BoxCollider，设置尺寸和中心，并取消勾选这个组件。", MessageType.Info);
                if (GUILayout.Button("打开角色或武器 Prefab")) AssetDatabase.OpenAsset(prefab);
            }
            else if (settings.hasBox)
            {
                EditorGUILayout.LabelField("已存命中盒路径", string.IsNullOrEmpty(settings.boxRelativePath) ? settings.prefabRootName : settings.boxRelativePath);
                EditorGUILayout.LabelField("盒子尺寸（局部）", settings.boxSize.ToString("0.###"));
            }
            Edit("开启时长（秒）", settings.seconds, x => settings.seconds = Mathf.Max(.001f, x), "从动作开始执行起，持续检查武器扫过的区域。施法被打断时立即关闭。");
            bool boxReady = (prefab && currentBox && !currentBox.enabled) || (!prefab && settings.hasBox);
            if (GameSkillPaths.PresentationLoadMode != SkillPresentationLoadMode.Sync && node.socketBake?.enabled != true)
                EditorGUILayout.HelpBox("异步加载或禁用表现时，模型可能不在场。请勾选下方「烘焙命中盒轨迹」并完成烘焙。", MessageType.Warning);
            DrawSocketBake(node, boxReady);
            int limit = Mathf.Max(0, SkillFieldHelp.DelayedIntField("最多命中几人（0 为不限）", settings.limit, "每次挥击单独计数。同一敌人有多个受击盒或一直与剑刃重叠，本次也只触发一次。"));
            if (limit != settings.limit) Change(() => settings.limit = limit);
            EditorGUILayout.LabelField("可命中对象", "实际接触的敌方受击体");
        }

        internal static string HitActionPrerequisite(Action node, GraphObject skill)
        {
            if (node.ClassName == "HitKnockback") return node.knockback?.enableWallCheck == true ? null : "开启防穿墙检测后可连接撞墙动作。";
            if (!IsHitSource(node, skill))
                return node.calculation?.EffectiveMode == SkillCalculation.Mode.NativeGraph
                    ? "当前使用 MCC 原生伤害图。结算成功后的动作在图内的成功分支配置。"
                    : "当前动作配置未启用此事件。";
            if (node.ClassName == "FormulaImpact")
            {
                if (node.calculation == null) return "请先配置伤害结算。";
                try { node.calculation.ValidateFlow(); }
                catch (InvalidOperationException error) { return error.Message; }
            }
            if ((SkillProjectile.IsLaunch(node) || SkillProjectile.IsImpactLaunch(node)) &&
                (!node.projectileSnap || node.projectileSnap.settings == null))
                return "请先绑定投射物配置。";
            if (node.ClassName is "SelectTarget" or "CountTargets" && node.EffectiveSelection == null)
                return "请先配置选目标规则。";
            if (node.ClassName == "SampleAreaPoints" &&
                (node.areaPointSample == null || node.areaPointSample.centerMode == AreaPointSampleSettings.CenterMode.EntityOrRule) &&
                SkillPresentationTargets.UsesRule(node) && node.EffectiveSelection == null)
                return "请先配置基准选目标规则。";
            if (node.ClassName == "BoneHitbox")
            {
                var box = node.boneHitbox;
                var boxCol = SkillPrefabField.ResolveBoneHitboxCollider(box, out var boxPrefab);
                if (box == null || !box.hasBox || box.seconds <= 0 ||
                    (boxPrefab && (!boxCol || boxCol.enabled || SkillBoneHitbox.RelativePath(boxPrefab.transform, boxCol.transform) == null)))
                    return "请先选择角色或武器上的已禁用 BoxCollider，并设置正的开启时长。";
            }
            if (node.ClassName == "RedirectProjectile" && !CanContinueProjectile(skill.RootSet, node))
                return "请先把转向动作接到可续飞投射物的接触分支。";
            return null;
        }

        private void DrawHitActions(Action node)
        {
            bool connected = node.outputPort.Count > 0 && node.outputPort[0].uid.Count > 0;
            string requirement = HitActionPrerequisite(node, graph);
            if (requirement != null && !connected)
            {
                if (node.ClassName == "RedirectProjectile") EditorGUILayout.HelpBox(requirement, MessageType.Info);
                return;
            }
            bool projectile = CountsProjectileHits(node);
            EditorGUILayout.LabelField(requirement == null ? "事件动作   " + HitEventSource(node) : "已连接的后续动作 · 当前未启用", EditorStyles.boldLabel);
            if (requirement != null) EditorGUILayout.HelpBox(requirement, MessageType.Info);
            if (projectile) EditorGUILayout.LabelField("每一发从第 1 次命中开始计数。每次命中的动作和指定次数的额外动作分别执行。", EditorStyles.wordWrappedMiniLabel);
            if (node.ClassName == "RedirectProjectile")
            {
                using (new EditorGUI.DisabledScope(requirement != null)) DrawRedirectTrajectory(node);
                EditorGUILayout.LabelField("转向后命中指定目标时，原投射物的命中动作仍会执行。下方只添加续飞额外触发的动作，避免重复扣血。", EditorStyles.wordWrappedMiniLabel);
            }
            if (connected)
                foreach (var link in node.outputPort[0].uid)
                {
                    string uid = link.Split('#')[0];
                    var child = graph.RootSet.Actions.Find(a => a.Uid == uid);
                    if (child == null)
                    {
                        if (GUILayout.Button("编辑条件分支 · " + uid)) selection = uid;
                        continue;
                    }
                    string label = HitActionLabel(child);
                    if (child.ClassName == "FormulaImpact")
                    {
                        label += "  ·  " + CalculationSource(child);
                        var calc = child.calculation;
                        if (projectile && calc?.EffectiveMode == SkillCalculation.Mode.SharedFlow && calc.segmentPercent?.Count == 1 &&
                            calc.GetStageEntries()?.Any(s => s?.kind == SkillDamageFlow.Kind.SegmentShare && calc.IsStageEnabled(s.id)) == true)
                            label += $" · 伤害倍率 {calc.segmentPercent[0]:0.##}%";
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (node.ClassName == "SampleAreaPoints")
                            DrawSampledPointFilterInline(child, requirement != null);
                        if (projectile)
                        {
                            using (new EditorGUI.DisabledScope(requirement != null))
                            {
                                bool only = child.projectileHitNumber > 0;
                                bool chooseNumber = EditorGUILayout.Popup(only ? 1 : 0, new[] { "每次命中", "仅第 N 次命中" }, GUILayout.Width(108)) == 1;
                                int number = chooseNumber ? Mathf.Max(1, child.projectileHitNumber) : 0;
                                if (chooseNumber) number = Mathf.Max(1, EditorGUILayout.DelayedIntField(number, GUILayout.Width(48)));
                                if (number != child.projectileHitNumber) Change(() => child.projectileHitNumber = number);
                            }
                        }
                        if (GUILayout.Button("编辑 " + label)) { selection = uid; Repaint(); }
                    }
                }
            if (requirement == null && GUILayout.Button(node.ClassName == "HitKnockback" ? "添加撞墙后动作（击退途中碰到后方阻挡物时触发）" : "添加动作 · " + HitEventName(node))) ShowHitActionMenu(node);
        }

        private void ShowHitActionMenu(Action source)
        {
            var menu = new GenericMenu();
            AddBranchChoice(menu, source, 0);
            AddActionChoices(menu, (key, stage) =>
                Change(() => selection = AddWorkspaceAction(graph.RootSet, key, stage, 0, source).Uid),
                CanContinueProjectile(graph.RootSet, source), source);
            menu.ShowAsContext();
        }

        internal static bool CanContinueProjectile(Root root, NodeBase source)
        {
            var sources = ExecutionSources(root);
            var pending = new Stack<NodeBase>();
            var seen = new HashSet<NodeBase>();
            pending.Push(source);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (!seen.Add(node)) continue;
                if (node is Action action && (SkillProjectile.IsLaunch(action) || SkillProjectile.IsImpactLaunch(action)) &&
                    action.projectileSnap && action.projectileSnap.settings != null &&
                    !SkillProjectile.DirectionalFor(action) && !SkillProjectile.PiercesFor(action)) return true;
                if (!(node is Action { ClassName: "RedirectProjectile" } || node is Action { ClassName: "SelectTarget" or "CountTargets" } selector && selector.EffectiveSelection != null ||
                    node is Branch { Type: BranchType.Action })) continue;
                for (int port = 0; port < node.inputPort.Count; port++)
                    foreach (var owner in sources[node.Uid + "#" + port]) pending.Push(owner);
            }
            return false;
        }

        private void DrawVisualAction(Action node)
        {
            int stage = node.IntValues.ElementAtOrDefault(0);
            if (stage != 1 && stage != 2 && stage != 6) return;
            var fx = OriginalSkillVisualAction.EffectFor(node, graph as OriginalSkillGraph)?.Copy() ?? new OriginalSkillGraph.EffectCue();
            bool atSampledPoint = stage == 6 && UsesEffectiveSampledPoint(graph, node) && node.sampledPointUsage == SampledPointUsageMode.AtSampledPoint;
            EditorGUI.BeginChangeCheck();
            fx.prefabBinding = SkillPrefabField.Draw("特效 Prefab", fx.prefabBinding,
                "这个动作播放的特效预制体。比如剑雨落地的粒子效果；落在哪里由空间落点或「挂接对象」「挂点」决定。",
                out bool fxChanged, out var fxPrefab);
            if (fxChanged)
                fx.duration = SkillPrefabField.DefaultDuration(fxPrefab);
            if (atSampledPoint)
            {
                EditorGUILayout.LabelField("生成位置基准", "上游采样空间位置与水平朝向");
            }
            else
            {
                fx.onTarget = SkillFieldHelp.Popup("挂接对象", fx.onTarget ? 1 : 0, graph is HitReactionGraph ? new[] { "受击者自身", "表现目标" } : new[] { "施法者", "目标" }, "决定从哪个角色取得挂点位置。") == 1;
                fx.bone = SkillFieldHelp.TextField("挂点", fx.bone ?? "", "填写模型中骨骼或子物体的名字，例如 vfx_p_hit。特效从这个位置出现。留空时使用角色物体的位置。");
                fx.followBone = SkillFieldHelp.Toggle("跟随位置", fx.followBone, "开启后，特效跟着挂点移动，延迟判定也取挂点当时的位置。关闭后，特效和判定中心使用特效出现时记录的位置。");
                fx.followRotation = SkillFieldHelp.Toggle("使用挂点旋转", fx.followRotation, "开启后用挂点的朝向生成特效，同时跟随位置时还会跟着挂点转动。关闭时使用角色朝向生成特效。");
            }
            fx.offset = SkillFieldHelp.Vector3Field("特效位置偏移（米）", fx.offset,
                "从挂点出发偏移特效出现位置（勾选「使用挂点旋转」时按挂点局部右 X、上 Y、前 Z 偏移，否则按角色局部右 X、上 Y、前 Z 偏移）。若开启触发目标命中，判定盒中心也会同步偏移。");
            fx.rotation = SkillFieldHelp.Vector3Field("特效旋转（度）", fx.rotation,
                "在当前朝向（角色朝向或挂点旋转）基础上叠加局部俯仰（X）、偏航（Y）、滚转（Z）角度。例如同一刀光 Prefab 填 (0, 0, 45)、(0, 0, -45)、(0, 0, 90) 即可复用打出斜斩与竖劈；若开启触发目标命中，判定盒朝向也会同步旋转。");
            fx.scale = Mathf.Max(.01f, SkillFieldHelp.FloatField("特效整体缩放", fx.EffectiveScale,
                "按比例整体缩放该特效（同时兼容普通粒子、粒子 Mesh、普通 Mesh 与 Trail 拖尾）；若下方开启「触发目标命中」，判定盒尺寸也会按同比例自动缩放。默认 1.0 为原尺寸。"));
            string autoDuration = fxPrefab && fxPrefab.TryGetComponent<OriginalEffectLifetime>(out var lifetime)
                ? $"这个预制体的原作回收时长为 {lifetime.seconds:0.###} 秒。"
                : "拖入预制体时会自动估算默认时长；也可手动修改或点击右侧「重置辅助时间」重新计算。";
            fx.duration = SkillPrefabField.DrawDurationWithReset("辅助销毁时长（秒）", fx.duration, fx.prefabBinding,
                "控制特效播放完毕销毁并归还资源引用的时间。" + autoDuration + "命中判定有独立的延迟设置。");
            if (stage == 6) fx.triggerHit = SkillFieldHelp.Toggle("触发目标命中", fx.triggerHit, "开启后，这道轨道特效会检查表现目标的碰撞器是否与判定盒重叠。重叠时执行本节点「命中后执行」端口连接的动作。关闭后只播放表现。");
            if (stage == 6 && fx.triggerHit)
            {
                fx.hitDelay = Mathf.Max(0, SkillFieldHelp.FloatField("判定延迟（秒）", fx.hitDelay, "从这次轨道特效出现开始，等多少秒检查一次目标。填 0 会立即检查。例如特效在 1.003 秒出现，延迟 0.2 秒，约在 1.203 秒检查。"));
                fx.hitBoxSize = Vector3.Max(Vector3.one * .01f, SkillFieldHelp.Vector3Field("判定盒尺寸（米）", fx.hitBoxSize, "轨道特效检查目标时使用的基础盒子大小。X、Y、Z 分别是沿判定盒自身方向的完整宽、高、深。调整上方「特效整体缩放」时，判定盒会按同比例自动缩放。"));
                if (fx.HasScale)
                {
                    DrawTrajectoryValue("缩放后判定盒尺寸",
                        $"{fx.EffectiveHitBoxSize.x:0.###} × {fx.EffectiveHitBoxSize.y:0.###} × {fx.EffectiveHitBoxSize.z:0.###} 米",
                        $"由基础判定盒尺寸按特效整体缩放 {fx.EffectiveScale:0.###} 倍等比缩放得出。");
                }
            }
            if (EditorGUI.EndChangeCheck()) Change(() => node.visualEffect = fx);
        }
    }

    [CustomEditor(typeof(SkillProjectileSnap))]
    internal sealed class SkillProjectileConfigEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var config = (SkillProjectileSnap)target;
            var shot = config.settings?.Copy() ?? new SkillProjectile();
            EditorGUI.BeginChangeCheck();
            SkillWorkbench.DrawProjectileSettings(shot);
            if (!EditorGUI.EndChangeCheck()) return;
            Undo.RecordObject(config, "修改投射物配置");
            config.settings = shot;
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssetIfDirty(config);
        }
    }
}
