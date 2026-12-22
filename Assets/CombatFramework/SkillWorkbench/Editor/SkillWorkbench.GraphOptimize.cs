using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        internal struct GraphOptimizeStats
        {
            public int mergedEntities;
            public int mergedVariables;
            public int mergedActions;
            public int mergedBranches;
            public bool AnyChanged => mergedEntities > 0 || mergedVariables > 0 || mergedActions > 0 || mergedBranches > 0;
        }

        private static int CanonicalFloatBits(float value) =>
            BitConverter.SingleToInt32Bits(value == 0f ? 0f : value);

        internal static bool CanPoolEntity(EntityClass entity) =>
            entity != null && (entity.inputPort == null || entity.inputPort.All(p => p.uid.Count == 0));

        internal static string EntityPoolKey(EntityClass entity)
        {
            if (!CanPoolEntity(entity)) return null;
            string uid = entity.Type == EntityType.Specified ? (entity.EntityUid ?? "") : "";
            int ord = entity.Type == EntityType.SelectedTarget ? Mathf.Max(0, entity.selectedListIndex) : 0;
            int sf = ord > 0 ? (int)entity.selectedListShortfall : 0;
            return $"{(int)entity.Type}|{uid}|{ord}|{sf}";
        }

        internal static bool CanPoolVariable(VariableClass variable)
        {
            if (variable == null || variable.Type == VariableType.Random) return false;
            if (variable.Type is VariableType.Constant or VariableType.DynamicVariable)
                return variable.inputPort == null || variable.inputPort.All(p => p.uid.Count == 0);
            if (variable.Type is VariableType.Attribute or VariableType.BuffState)
                return variable.inputPort != null && variable.inputPort.Count == 1 && variable.inputPort[0].uid.Count <= 1;
            return false;
        }

        internal static string VariablePoolKey(VariableClass variable)
        {
            if (!CanPoolVariable(variable)) return null;
            return variable.Type switch
            {
                VariableType.Constant => $"C|{CanonicalFloatBits(variable.Constant)}",
                VariableType.DynamicVariable => $"D|{variable.VariableUid ?? ""}|{CanonicalFloatBits(variable.Constant)}",
                VariableType.Attribute => $"A|{variable.inputPort[0].uid.FirstOrDefault() ?? ""}|{variable.AttributeKey ?? ""}|{(int)variable.passiveSnapshotMode}",
                VariableType.BuffState => $"B|{variable.inputPort[0].uid.FirstOrDefault() ?? ""}|{(int)variable.buffScope}|{(int)variable.buffMetric}|{variable.buffKey ?? ""}|{variable.buffVariableUid ?? ""}|{CanonicalFloatBits(variable.Constant)}",
                _ => null
            };
        }

        internal static EntityClass GetOrCreatePooledEntity(
            Root root,
            EntityType role,
            Vector2 fallbackPos,
            string entityUid = "",
            int selectedListIndex = 0,
            Action.RosterShortfall shortfall = Action.RosterShortfall.Skip)
        {
            int ord = role == EntityType.SelectedTarget ? Mathf.Max(0, selectedListIndex) : 0;
            var sf = ord > 0 ? shortfall : Action.RosterShortfall.Skip;
            string uid = role == EntityType.Specified ? (entityUid ?? "") : "";
            string key = $"{(int)role}|{uid}|{ord}|{(int)sf}";
            var existing = root.Entities.FirstOrDefault(e => EntityPoolKey(e) == key);
            if (existing != null) return existing;

            var created = new EntityClass(root)
            {
                Type = role,
                Position = fallbackPos,
                EntityUid = uid,
                selectedListIndex = ord,
                selectedListShortfall = sf
            };
            PlaceBelowObstacles(new List<NodeBase> { created }, OccupiedNodeRects(root).ToList());
            root.Entities.Add(created);
            return created;
        }

        internal static VariableClass GetOrCreatePooledVariable(
            Root root,
            VariableType type,
            float constant,
            Vector2 fallbackPos,
            string variableUid = "")
        {
            if (type is VariableType.Constant or VariableType.DynamicVariable)
            {
                string key = type == VariableType.Constant
                    ? $"C|{CanonicalFloatBits(constant)}"
                    : $"D|{variableUid ?? ""}|{CanonicalFloatBits(constant)}";
                var existing = root.Variables.FirstOrDefault(v => VariablePoolKey(v) == key);
                if (existing != null) return existing;
            }

            var created = new VariableClass(root)
            {
                Type = type,
                Constant = constant,
                VariableUid = type == VariableType.DynamicVariable ? (variableUid ?? "") : "",
                Position = fallbackPos
            };
            PlaceBelowObstacles(new List<NodeBase> { created }, OccupiedNodeRects(root).ToList());
            root.Variables.Add(created);
            return created;
        }

        internal static EntityClass BoundEntityOnPort(Root root, NodeBase consumer, int port)
        {
            if (consumer == null || port < 0 || port >= consumer.inputPort.Count) return null;
            var links = consumer.inputPort[port].uid;
            return root.Entities.Find(e => links.Contains(e.Uid + "#0"));
        }

        internal static VariableClass BoundVariableOnPort(Root root, NodeBase consumer, int port)
        {
            if (consumer == null || port < 0 || port >= consumer.inputPort.Count) return null;
            var links = consumer.inputPort[port].uid;
            return root.Variables.Find(v => links.Contains(v.Uid + "#0"));
        }

        private static void UnbindPortAndSweepLeaf(Root root, NodeBase consumer, int port)
        {
            string targetLink = consumer.Uid + "#" + port;
            var oldSources = new List<NodeBase>();
            foreach (var n in LayoutNodes(root))
            {
                foreach (var output in n.outputPort)
                {
                    if (output.uid.RemoveAll(l => l == targetLink) > 0)
                        oldSources.Add(n);
                }
            }
            consumer.inputPort[port].uid.Clear();
            foreach (var src in oldSources)
            {
                if (src.outputPort.Any(p => p.uid.Count > 0)) continue;
                if (src is EntityClass ent) root.Entities.Remove(ent);
                else if (src is VariableClass varNode && (varNode.inputPort == null || varNode.inputPort.All(p => p.uid.Count == 0)))
                    root.Variables.Remove(varNode);
            }
        }

        internal static VariableClass BindConstantVariable(Root root, CustomNode consumer, int port, float constant)
        {
            var current = BoundVariableOnPort(root, consumer, port);
            if (current != null && current.Type == VariableType.Constant &&
                CanonicalFloatBits(current.Constant) == CanonicalFloatBits(constant) &&
                (current.inputPort == null || current.inputPort.All(p => p.uid.Count == 0)))
                return current;

            Vector2 pos = current?.Position ?? (consumer.Position + new Vector2(-LayoutColumnStep, 144 + port * 160));
            UnbindPortAndSweepLeaf(root, consumer, port);
            var target = GetOrCreatePooledVariable(root, VariableType.Constant, constant, pos);
            Wire(target, consumer, port);
            return target;
        }

        internal static VariableClass BindDynamicVariable(Root root, CustomNode consumer, int port, string variableUid, float fallbackConstant)
        {
            var current = BoundVariableOnPort(root, consumer, port);
            if (current != null && current.Type == VariableType.DynamicVariable &&
                current.VariableUid == (variableUid ?? "") &&
                CanonicalFloatBits(current.Constant) == CanonicalFloatBits(fallbackConstant) &&
                (current.inputPort == null || current.inputPort.All(p => p.uid.Count == 0)))
                return current;

            Vector2 pos = current?.Position ?? (consumer.Position + new Vector2(-LayoutColumnStep, 144 + port * 160));
            UnbindPortAndSweepLeaf(root, consumer, port);
            var target = GetOrCreatePooledVariable(root, VariableType.DynamicVariable, fallbackConstant, pos, variableUid);
            Wire(target, consumer, port);
            return target;
        }

        /// <summary>
        /// Copy-on-Write edit for a VariableClass bound to a specific consumer input port.
        /// Never mutates other consumers that share the previous variable node.
        /// </summary>
        internal static VariableClass MutateBoundVariable(Root root, CustomNode consumer, int port, System.Action<VariableClass> edit)
        {
            var current = BoundVariableOnPort(root, consumer, port);
            if (current == null) return null;
            if (current.outputPort[0].uid.Count <= 1 && current.Type is not (VariableType.Constant or VariableType.DynamicVariable))
            {
                edit(current);
                return current;
            }

            var probe = current.Copy();
            edit(probe);
            if (probe.Type == VariableType.Constant && (probe.inputPort == null || probe.inputPort.All(p => p.uid.Count == 0)))
                return BindConstantVariable(root, consumer, port, probe.Constant);
            if (probe.Type == VariableType.DynamicVariable && (probe.inputPort == null || probe.inputPort.All(p => p.uid.Count == 0)))
                return BindDynamicVariable(root, consumer, port, probe.VariableUid, probe.Constant);

            if (current.outputPort[0].uid.Count <= 1)
            {
                edit(current);
                return current;
            }

            UnbindPortAndSweepLeaf(root, consumer, port);
            var clone = current.Copy();
            clone.SetRoot(root);
            clone.Uid = "Node" + root.GetAvailableUid();
            clone.outputPort[0].uid.Clear();
            if (clone.inputPort != null)
            {
                for (int p = 0; p < clone.inputPort.Count; p++)
                {
                    foreach (var srcLink in clone.inputPort[p].uid)
                    {
                        var srcNode = LayoutNodes(root).FirstOrDefault(n => n.Uid + "#0" == srcLink);
                        if (srcNode != null && !srcNode.outputPort[0].uid.Contains(clone.Uid + "#" + p))
                            srcNode.outputPort[0].uid.Add(clone.Uid + "#" + p);
                    }
                }
            }
            edit(clone);
            PlaceBelowObstacles(new List<NodeBase> { clone }, OccupiedNodeRects(root).ToList());
            root.Variables.Add(clone);
            Wire(clone, consumer, port);
            return clone;
        }

        private static void RewireNodeOutputZero(Root root, NodeBase duplicate, NodeBase canonical)
        {
            string oldRef = duplicate.Uid + "#0";
            string newRef = canonical.Uid + "#0";
            foreach (var node in LayoutNodes(root))
            {
                if (node == duplicate) continue;
                for (int p = 0; p < node.inputPort.Count; p++)
                {
                    var uids = node.inputPort[p].uid;
                    bool touched = false;
                    for (int i = 0; i < uids.Count; i++)
                    {
                        if (uids[i] != oldRef) continue;
                        uids[i] = newRef;
                        touched = true;
                    }
                    if (!touched) continue;
                    // Deduplicate accidental identical links on the same input port while preserving order.
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = uids.Count - 1; i >= 0; i--)
                        if (!seen.Add(uids[i])) uids.RemoveAt(i);
                    string backLink = node.Uid + "#" + p;
                    if (!canonical.outputPort[0].uid.Contains(backLink))
                        canonical.outputPort[0].uid.Add(backLink);
                }
            }
            duplicate.outputPort[0].uid.Clear();
            if (duplicate.inputPort != null)
            {
                for (int p = 0; p < duplicate.inputPort.Count; p++)
                {
                    string dupIn = duplicate.Uid + "#" + p;
                    foreach (var n in LayoutNodes(root))
                        foreach (var outPort in n.outputPort)
                            outPort.uid.RemoveAll(l => l == dupIn);
                    duplicate.inputPort[p].uid.Clear();
                }
            }
        }

        internal static void PoolStatelessInputs(Root root, ref GraphOptimizeStats stats)
        {
            if (root == null) return;
            root.BindNodeRoots();

            var entityCanon = new Dictionary<string, EntityClass>(StringComparer.Ordinal);
            var removeEntities = new HashSet<EntityClass>();
            foreach (var entity in root.Entities)
            {
                string key = EntityPoolKey(entity);
                if (key == null) continue;
                if (!entityCanon.TryGetValue(key, out var canon))
                {
                    entityCanon[key] = entity;
                    continue;
                }
                RewireNodeOutputZero(root, entity, canon);
                removeEntities.Add(entity);
                stats.mergedEntities++;
            }
            if (removeEntities.Count > 0)
            {
                foreach (var g in root.Groups) g.Children.RemoveAll(id => removeEntities.Any(e => e.Uid == id));
                root.Entities.RemoveAll(removeEntities.Contains);
            }

            var variableCanon = new Dictionary<string, VariableClass>(StringComparer.Ordinal);
            var removeVariables = new HashSet<VariableClass>();
            foreach (var variable in root.Variables)
            {
                string key = VariablePoolKey(variable);
                if (key == null) continue;
                if (!variableCanon.TryGetValue(key, out var canon))
                {
                    variableCanon[key] = variable;
                    continue;
                }
                RewireNodeOutputZero(root, variable, canon);
                removeVariables.Add(variable);
                stats.mergedVariables++;
            }
            if (removeVariables.Count > 0)
            {
                foreach (var g in root.Groups) g.Children.RemoveAll(id => removeVariables.Any(v => v.Uid == id));
                root.Variables.RemoveAll(removeVariables.Contains);
            }
        }

        private static string ObjectRefKey(UnityEngine.Object asset)
        {
            if (!asset) return "-";
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long localId) && !string.IsNullOrEmpty(guid))
                return $"{guid}:{localId}";
            return $"inst:{asset.GetInstanceID()}";
        }

        private static string SerializedDataSignature(object obj) =>
            obj == null ? "-" : EditorJsonUtility.ToJson(obj);

        private static string CalculationSignature(SkillCalculation calc) =>
            calc == null ? "-" : EditorJsonUtility.ToJson(calc);

        private static string ValueExprSignature(
            Root root,
            NodeBase node,
            Dictionary<string, NodeBase> byUid,
            HashSet<string> visiting,
            out bool nonMergeable)
        {
            nonMergeable = false;
            if (node == null) return "null";
            if (!visiting.Add(node.Uid)) { nonMergeable = true; return "cycle"; }
            try
            {
                if (node is EntityClass ent)
                {
                    string ek = EntityPoolKey(ent);
                    if (ek == null) { nonMergeable = true; return "ent_unpooled"; }
                    return "E(" + ek + ")";
                }
                if (node is VariableClass v)
                {
                    if (v.Type == VariableType.Random) { nonMergeable = true; return "rand"; }
                    string vk = VariablePoolKey(v);
                    if (vk != null) return "V(" + vk + ")";
                    nonMergeable = true;
                    return "var_custom";
                }
                if (node is MathClass m)
                {
                    var sb = new StringBuilder();
                    sb.Append("M(").Append((int)m.Type);
                    foreach (var p in m.inputPort)
                    {
                        sb.Append('[');
                        foreach (var link in p.uid)
                        {
                            byUid.TryGetValue(root.GetNodeName(link), out var child);
                            sb.Append(ValueExprSignature(root, child, byUid, visiting, out bool bad)).Append(',');
                            if (bad) { nonMergeable = true; return "bad_math"; }
                        }
                        sb.Append(']');
                    }
                    sb.Append(')');
                    return sb.ToString();
                }
                if (node is Branch vb && vb.Type == BranchType.Variable)
                {
                    var sb = new StringBuilder("BV(");
                    foreach (var p in vb.inputPort)
                    {
                        sb.Append('[');
                        foreach (var link in p.uid)
                        {
                            byUid.TryGetValue(root.GetNodeName(link), out var child);
                            string sub = child is Condition
                                ? ConditionExprSignature(root, child, byUid, visiting, out bool bad)
                                : ValueExprSignature(root, child, byUid, visiting, out bad);
                            sb.Append(sub).Append(',');
                            if (bad) { nonMergeable = true; return "bad_bv"; }
                        }
                        sb.Append(']');
                    }
                    sb.Append(')');
                    return sb.ToString();
                }
                nonMergeable = true;
                return "other";
            }
            finally
            {
                visiting.Remove(node.Uid);
            }
        }

        private static string ConditionExprSignature(
            Root root,
            NodeBase node,
            Dictionary<string, NodeBase> byUid,
            HashSet<string> visiting,
            out bool nonMergeable)
        {
            nonMergeable = false;
            if (node == null) return "null";
            if (!visiting.Add(node.Uid)) { nonMergeable = true; return "cycle"; }
            try
            {
                if (node is ConditionGroup grp)
                {
                    var sb = new StringBuilder();
                    sb.Append("CG(").Append((int)grp.Type).Append(':');
                    foreach (var link in grp.inputPort[0].uid)
                    {
                        byUid.TryGetValue(root.GetNodeName(link), out var child);
                        sb.Append(ConditionExprSignature(root, child, byUid, visiting, out bool bad)).Append(',');
                        if (bad) { nonMergeable = true; return "bad_cg"; }
                    }
                    sb.Append(')');
                    return sb.ToString();
                }
                if (node is Handler h)
                {
                    // Stateful counter handlers (First_X_Time / Every_X_Time / After_X_Time) track per-node counts across hits.
                    if (h.StateType != HandlerStateType.Default) { nonMergeable = true; return "stateful_handler"; }
                    var sb = new StringBuilder();
                    sb.Append("H(").Append(h.ClassName).Append('|')
                      .Append((int)h.passiveSnapshotMode).Append('|')
                      .Append(ObjectRefKey(h.passiveConditionAsset)).Append('|')
                      .Append(SerializedDataSignature(h.skillFilter)).Append('|')
                      .Append(string.Join(",", h.IntValues)).Append('|')
                      .Append(string.Join(",", h.FloatValues.Select(CanonicalFloatBits))).Append('|')
                      .Append(string.Join("\u001f", h.StringValues)).Append('|')
                      .Append(string.Join(",", h.BoolValues.Select(b => b ? "1" : "0"))).Append('|');
                    foreach (var p in h.inputPort)
                    {
                        sb.Append('[');
                        foreach (var link in p.uid)
                        {
                            byUid.TryGetValue(root.GetNodeName(link), out var child);
                            sb.Append(ValueExprSignature(root, child, byUid, visiting, out bool bad)).Append(',');
                            if (bad) { nonMergeable = true; return "bad_h_in"; }
                        }
                        sb.Append(']');
                    }
                    sb.Append(')');
                    return sb.ToString();
                }
                nonMergeable = true;
                return "unknown_cond";
            }
            finally
            {
                visiting.Remove(node.Uid);
            }
        }

        private static string EventSubtreeSignature(
            Root root,
            NodeBase node,
            Dictionary<string, NodeBase> byUid,
            Dictionary<string, string> memo,
            HashSet<string> unmergeableMemo,
            HashSet<string> visiting)
        {
            if (node == null) return null;
            if (unmergeableMemo.Contains(node.Uid)) return null;
            if (memo.TryGetValue(node.Uid, out var cached)) return cached;
            if (!visiting.Add(node.Uid)) { unmergeableMemo.Add(node.Uid); return null; }

            try
            {
                if (node is Branch br)
                {
                    if (br.Type != BranchType.Action) { unmergeableMemo.Add(node.Uid); return null; }
                    var sb = new StringBuilder("BA(");
                    // inputPort[0] = conditions
                    sb.Append("cond:[");
                    foreach (var link in br.inputPort[0].uid)
                    {
                        byUid.TryGetValue(root.GetNodeName(link), out var cond);
                        string cs = ConditionExprSignature(root, cond, byUid, new HashSet<string>(StringComparer.Ordinal), out bool bad);
                        if (bad) { unmergeableMemo.Add(node.Uid); return null; }
                        sb.Append(cs).Append(',');
                    }
                    sb.Append("]|out:");
                    for (int p = 0; p < br.outputPort.Count; p++)
                    {
                        sb.Append(p).Append(":[");
                        foreach (var outLink in br.outputPort[p].uid)
                        {
                            string[] parts = outLink.Split('#');
                            if (!byUid.TryGetValue(parts[0], out var child)) { unmergeableMemo.Add(node.Uid); return null; }
                            string childSig = EventSubtreeSignature(root, child, byUid, memo, unmergeableMemo, visiting);
                            if (childSig == null) { unmergeableMemo.Add(node.Uid); return null; }
                            sb.Append(parts.ElementAtOrDefault(1) ?? "0").Append(':').Append(childSig).Append(';');
                        }
                        sb.Append(']');
                    }
                    sb.Append(')');
                    string sig = Hash128.Compute(sb.ToString()).ToString();
                    memo[node.Uid] = sig;
                    return sig;
                }

                if (node is not Action a)
                {
                    unmergeableMemo.Add(node.Uid);
                    return null;
                }

                // Actions with active socket bakes depend on their specific upstream release timing/pose.
                if (a.socketBake?.enabled == true)
                {
                    unmergeableMemo.Add(node.Uid);
                    return null;
                }

                var builder = new StringBuilder(512);
                builder.Append("ACT|").Append(a.ClassName).Append('|')
                       .Append((int)a.Type).Append('|')
                       .Append(a.Count).Append('|')
                       .Append(CanonicalFloatBits(a.WaitTime)).Append('|')
                       .Append(CanonicalFloatBits(a.KeepTime)).Append('|')
                       .Append(CanonicalFloatBits(a.Interval)).Append('|')
                       .Append(a.includeInReactionDuration ? '1' : '0').Append('|')
                       .Append(a.projectileHitNumber).Append('|')
                       .Append(a.hitReactionKey ?? "").Append('|')
                       .Append((int)a.hitReactionMode).Append('|')
                       .Append((int)a.hitReactionTiming).Append('|')
                       .Append(a.hitReactionStageId ?? "").Append('|')
                       .Append(a.customStageTag ?? "").Append('|')
                       .Append(a.markCritical ? '1' : '0').Append('|')
                       .Append((int)a.passiveSnapshotMode).Append('|')
                       .Append(a.buffByTag ? '1' : '0').Append('|')
                       .Append(a.buffTag ?? "").Append('|')
                       .Append(a.buffAddLayers).Append('|')
                       .Append(a.buffAddLayersVariableUid ?? "").Append('|')
                       .Append(a.castTargetIndex).Append('|')
                       .Append((int)a.rosterShortfall).Append('|')
                       .Append(a.useAimRule ? '1' : '0').Append('|')
                       .Append(ObjectRefKey(a.aimRule)).Append('|')
                       .Append(ObjectRefKey(a.selectionRuleAsset)).Append('|')
                       .Append(ObjectRefKey(a.projectileSnap)).Append('|')
                       .Append(a.requiresProjectileSnap ? '1' : '0').Append('|')
                       .Append(CanonicalFloatBits(a.projectileSpeedOverride)).Append('|')
                       .Append((long)a.projectileOverrideFields).Append('|')
                       .Append((int)a.samplePointFilterMode).Append('|')
                       .Append(a.samplePointIndicesSpec ?? "").Append('|')
                       .Append((int)a.sampledPointUsage).Append('|')
                       .Append(CanonicalFloatBits(a.sampledPointSpawnOffset.x)).Append(',')
                       .Append(CanonicalFloatBits(a.sampledPointSpawnOffset.y)).Append(',')
                       .Append(CanonicalFloatBits(a.sampledPointSpawnOffset.z)).Append('|')
                       .Append(a.triggerOnPointArrival ? '1' : '0').Append('|')
                       .Append(ObjectRefKey(a.areaPointSample?.pointCountFormula)).Append('|')
                       .Append(CalculationSignature(a.calculation)).Append('|');

                if (a.buffVariableOverrides != null && a.buffVariableOverrides.Count > 0)
                {
                    foreach (var bv in a.buffVariableOverrides)
                        builder.Append(SerializedDataSignature(bv)).Append(';');
                }
                builder.Append('|');
                if (a.aimConditions != null && a.aimConditions.Count > 0)
                {
                    foreach (var ac in a.aimConditions)
                        builder.Append(EditorJsonUtility.ToJson(ac)).Append(';');
                }
                builder.Append('|');

                builder.Append(SerializedDataSignature(a.cooldownModify)).Append('|')
                       .Append(SerializedDataSignature(a.derivedSkill)).Append('|')
                       .Append(SerializedDataSignature(a.knockback)).Append('|')
                       .Append(SerializedDataSignature(a.tilt)).Append('|')
                       .Append(SerializedDataSignature(a.lag)).Append('|')
                       .Append(SerializedDataSignature(a.motion)).Append('|')
                       .Append(SerializedDataSignature(a.selectionRules)).Append('|')
                       .Append(SerializedDataSignature(a.projectile)).Append('|')
                       .Append(SerializedDataSignature(a.projectileOverrides)).Append('|')
                       .Append(SerializedDataSignature(a.boneHitbox)).Append('|')
                       .Append(SerializedDataSignature(a.visualEffect)).Append('|')
                       .Append(SerializedDataSignature(a.audioBinding)).Append('|')
                       .Append(SerializedDataSignature(a.prefabBinding)).Append('|')
                       .Append(SerializedDataSignature(a.linkEffect)).Append('|')
                       .Append(SerializedDataSignature(a.areaPointSample)).Append('|');

                // Normalize RecipientSelector's StringValues[0] ("<childUid>#<port>") relative to its sole child so pairs match.
                string soleChildUid = a.ClassName == "SelectTarget" && a.outputPort.Count > 0 && a.outputPort[0].uid.Count == 1
                    ? a.outputPort[0].uid[0].Split('#')[0] : null;
                var normalizedStrings = new List<string>(a.StringValues.Count);
                for (int si = 0; si < a.StringValues.Count; si++)
                {
                    string sv = a.StringValues[si] ?? "";
                    if (si == 0 && soleChildUid != null && sv.StartsWith(soleChildUid + "#", StringComparison.Ordinal))
                        sv = "@soleChild" + sv.Substring(soleChildUid.Length);
                    normalizedStrings.Add(sv);
                }

                builder.Append(string.Join(",", a.IntValues)).Append('|')
                       .Append(string.Join(",", a.FloatValues.Select(CanonicalFloatBits))).Append('|')
                       .Append(string.Join("\u001f", normalizedStrings)).Append('|')
                       .Append(string.Join(",", a.BoolValues.Select(b => b ? "1" : "0"))).Append('|');

                // Non-execution inputs (ports 1..N, including ExecutionConditionPort)
                for (int p = 1; p < a.inputPort.Count; p++)
                {
                    var port = a.inputPort[p];
                    builder.Append("in").Append(p).Append('(').Append(port.Type).Append("):[");
                    foreach (var link in port.uid)
                    {
                        byUid.TryGetValue(root.GetNodeName(link), out var src);
                        string sub = port.Type == "ConditionIn"
                            ? ConditionExprSignature(root, src, byUid, new HashSet<string>(StringComparer.Ordinal), out bool bad)
                            : ValueExprSignature(root, src, byUid, new HashSet<string>(StringComparer.Ordinal), out bad);
                        if (bad) { unmergeableMemo.Add(node.Uid); return null; }
                        builder.Append(sub).Append(',');
                    }
                    builder.Append(']');
                }

                // Downstream execution outputs
                for (int p = 0; p < a.outputPort.Count; p++)
                {
                    var port = a.outputPort[p];
                    builder.Append("out").Append(p).Append('(').Append(port.Type).Append("):[");
                    foreach (var outLink in port.uid)
                    {
                        string[] parts = outLink.Split('#');
                        if (!byUid.TryGetValue(parts[0], out var child)) { unmergeableMemo.Add(node.Uid); return null; }
                        string childSig = EventSubtreeSignature(root, child, byUid, memo, unmergeableMemo, visiting);
                        if (childSig == null) { unmergeableMemo.Add(node.Uid); return null; }
                        builder.Append(parts.ElementAtOrDefault(1) ?? "0").Append(':').Append(childSig).Append(';');
                    }
                    builder.Append(']');
                }

                string hash = Hash128.Compute(builder.ToString()).ToString();
                memo[node.Uid] = hash;
                return hash;
            }
            finally
            {
                visiting.Remove(node.Uid);
            }
        }

        private static HashSet<string> NodesDirectlyOnCastClock(Root root, Dictionary<string, NodeBase> byUid)
        {
            // Nodes executed directly on the Root cast clock (Root -> Action, or Root -> ActionBranch -> Action).
            // Merging two cast-clock siblings would reduce N scheduled executions to 1, so only event-driven
            // downstream nodes (triggered by an Action's event output port) are eligible for Fan-in merging.
            var castClock = new HashSet<string>(StringComparer.Ordinal) { root.Uid };
            var queue = new Queue<NodeBase>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (current != root && current is not Branch) continue;
                foreach (var port in current.outputPort)
                {
                    if (!IsExecutionOutput(port)) continue;
                    foreach (var link in port.uid)
                    {
                        string id = root.GetNodeName(link);
                        if (castClock.Add(id) && byUid.TryGetValue(id, out var next) && next is Branch)
                            queue.Enqueue(next);
                    }
                }
            }
            return castClock;
        }

        internal static void MergeIsomorphicEventSubgraphs(Root root, ref GraphOptimizeStats stats, Dictionary<string, string> uidRemap = null)
        {
            if (root == null) return;
            var retiredCandidates = new HashSet<NodeBase>();

            // Iterate to fixed point so merging children allows parents (if also event-driven) or deeper chains to settle cleanly.
            for (int pass = 0; pass < 8; pass++)
            {
                var allNodes = LayoutNodes(root).ToArray();
                var byUid = allNodes.ToDictionary(n => n.Uid, StringComparer.Ordinal);
                var castClock = NodesDirectlyOnCastClock(root, byUid);

                // Any node that has AT LEAST ONE incoming execution link from Root or a cast-clock Branch cannot be merged.
                var hasCastClockParent = new HashSet<string>(castClock, StringComparer.Ordinal);
                foreach (var src in new NodeBase[] { root }.Concat(root.Branchs.Where(b => castClock.Contains(b.Uid))))
                {
                    foreach (var port in src.outputPort.Where(IsExecutionOutput))
                        foreach (var link in port.uid)
                            hasCastClockParent.Add(root.GetNodeName(link));
                }

                var memo = new Dictionary<string, string>(StringComparer.Ordinal);
                var unmergeable = new HashSet<string>(StringComparer.Ordinal);

                // Collect all event-output edges (from event-emitting Actions or non-cast-clock Action Branches).
                // Group by (TargetSignature, SameParentOrdinalSlot) so two identical siblings on the SAME parent port
                // NEVER collapse into 1 link, while identical children across DIFFERENT parent ports merge 1-to-1!
                var canonicalBySlotKey = new Dictionary<string, NodeBase>(StringComparer.Ordinal);
                bool rewiredInPass = false;

                var eventParents = root.Actions.Cast<NodeBase>()
                    .Concat(root.Branchs.Where(b => b.Type == BranchType.Action && !castClock.Contains(b.Uid)))
                    .ToArray();

                foreach (var parent in eventParents)
                {
                    for (int outIdx = 0; outIdx < parent.outputPort.Count; outIdx++)
                    {
                        var port = parent.outputPort[outIdx];
                        if (!IsExecutionOutput(port) || port.uid.Count == 0) continue;

                        var perParentSigOrdinal = new Dictionary<string, int>(StringComparer.Ordinal);
                        for (int li = 0; li < port.uid.Count; li++)
                        {
                            string rawLink = port.uid[li];
                            string[] parts = rawLink.Split('#');
                            string childId = parts[0];
                            int childInPort = parts.Length > 1 && int.TryParse(parts[1], out int parsed) ? parsed : 0;
                            if (childInPort != 0 || hasCastClockParent.Contains(childId)) continue;
                            if (!byUid.TryGetValue(childId, out var child)) continue;

                            string sig = EventSubtreeSignature(root, child, byUid, memo, unmergeable, new HashSet<string>(StringComparer.Ordinal));
                            if (sig == null) continue;

                            perParentSigOrdinal.TryGetValue(sig, out int slotOrdinal);
                            perParentSigOrdinal[sig] = slotOrdinal + 1;
                            string slotKey = sig + "#" + slotOrdinal;

                            if (!canonicalBySlotKey.TryGetValue(slotKey, out var canonical))
                            {
                                canonicalBySlotKey[slotKey] = child;
                                continue;
                            }
                            if (canonical == child) continue;

                            // Rewire (parent, outIdx)[li] from child#0 -> canonical#0
                            string parentOutRef = parent.Uid + "#" + outIdx;
                            child.inputPort[0].uid.Remove(parentOutRef);
                            port.uid[li] = canonical.Uid + "#0";
                            if (!canonical.inputPort[0].uid.Contains(parentOutRef))
                                canonical.inputPort[0].uid.Add(parentOutRef);

                            if (uidRemap != null) uidRemap[child.Uid] = canonical.Uid;
                            retiredCandidates.Add(child);
                            rewiredInPass = true;
                        }
                    }
                }

                if (!rewiredInPass) break;
            }

            if (uidRemap != null && uidRemap.Count > 1)
            {
                var keys = uidRemap.Keys.ToArray();
                foreach (var k in keys)
                {
                    string target = uidRemap[k];
                    int guard = 0;
                    while (uidRemap.TryGetValue(target, out var next) && next != target && ++guard < 16)
                        target = next;
                    uidRemap[k] = target;
                }
            }

            if (retiredCandidates.Count == 0) return;

            // Sweep ONLY nodes that belong to the merged-away subtrees and are no longer reachable from Root!
            var allCurrent = LayoutNodes(root).ToArray();
            var uses = NodeDependencies(root, allCurrent);
            var scope = new HashSet<NodeBase>();
            foreach (var retired in retiredCandidates)
                if (allCurrent.Contains(retired))
                    scope.UnionWith(ReachableNodes(retired, uses));
            scope.ExceptWith(ReachableNodes(root, uses));

            if (scope.Count > 0)
            {
                stats.mergedActions += scope.Count(n => n is Action);
                stats.mergedBranches += scope.Count(n => n is Branch);
                stats.mergedEntities += scope.Count(n => n is EntityClass);
                stats.mergedVariables += scope.Count(n => n is VariableClass);
                RemoveNodes(root, scope);
            }
        }

        internal static GraphOptimizeStats OptimizeGraph(GraphObject asset) =>
            OptimizeGraph(asset, out _);

        internal static GraphOptimizeStats OptimizeGraph(GraphObject asset, out Dictionary<string, string> uidRemap)
        {
            uidRemap = new Dictionary<string, string>(StringComparer.Ordinal);
            var stats = default(GraphOptimizeStats);
            if (!asset || asset is SkillFormula || asset.RootSet == null) return stats;
            asset.RootSet.BindNodeRoots();
            PoolStatelessInputs(asset.RootSet, ref stats);
            MergeIsomorphicEventSubgraphs(asset.RootSet, ref stats, uidRemap);
            // Second input pool pass catches any entities/variables exposed after subtree merging.
            PoolStatelessInputs(asset.RootSet, ref stats);
            if (stats.AnyChanged)
            {
                asset.InvalidateCompiledGraph();
                EditorUtility.SetDirty(asset);
                RemapOpenWorkbenchSelection(asset, uidRemap);
            }
            return stats;
        }

        internal static string ResolveRemappedUid(string uid, Dictionary<string, string> uidRemap) =>
            !string.IsNullOrEmpty(uid) && uidRemap != null && uidRemap.TryGetValue(uid, out var mapped) ? mapped : uid;

        private static void RemapOpenWorkbenchSelection(GraphObject asset, Dictionary<string, string> uidRemap)
        {
            if (!asset || uidRemap == null || uidRemap.Count == 0) return;
            foreach (var win in Resources.FindObjectsOfTypeAll<SkillWorkbench>())
            {
                if (!win || string.IsNullOrEmpty(win.selection)) continue;
                if (win.graph == asset || win.passiveGraph == asset || win.reactionGraph == asset)
                    win.selection = ResolveRemappedUid(win.selection, uidRemap);
            }
        }

        private void OpenNodeGraphFromWorkbench(GraphObject targetGraph, string focusUid = null)
        {
            if (!targetGraph) return;
            string focus = focusUid ?? selection;
            if (!EditorApplication.isPlaying && !(targetGraph is SkillFormula) && !MasterGraphWindow.IsEditing(targetGraph))
            {
                OptimizeGraph(targetGraph, out var remap);
                focus = ResolveRemappedUid(focus, remap);
                if (focusUid == null) selection = focus;
            }
            MasterGraphWindow.OpenWindow(targetGraph, focus);
        }

        /// <summary>
        /// Splits a shared event-driven subtree into an independent deep copy for a single upstream link,
        /// so designers can customize one specific branch without affecting other branches sharing the original.
        /// </summary>
        internal static Action SplitSharedEventSubtreeForLink(Root root, NodeBase sharedRoot, (NodeBase source, int output, int input) link)
        {
            if (root == null || sharedRoot == null || link.source == null) return null;
            root.BindNodeRoots();

            var allNodes = LayoutNodes(root).ToDictionary(n => n.Uid, StringComparer.Ordinal);
            var eventNodesToClone = new List<NodeBase>();
            var visited = new HashSet<NodeBase>();
            var queue = new Queue<NodeBase>();
            queue.Enqueue(sharedRoot);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (!visited.Add(cur)) continue;
                eventNodesToClone.Add(cur);
                foreach (var p in cur.outputPort.Where(IsExecutionOutput))
                {
                    foreach (var outLink in p.uid)
                    {
                        if (allNodes.TryGetValue(root.GetNodeName(outLink), out var next) && (next is Action || next is Branch { Type: BranchType.Action }))
                            queue.Enqueue(next);
                    }
                }
            }

            var cloneMap = new Dictionary<string, NodeBase>(StringComparer.Ordinal);
            Vector2 offset = new Vector2(0f, 220f);
            foreach (var orig in eventNodesToClone)
            {
                NodeBase copy;
                if (orig is Action act)
                {
                    var actCopy = act.Copy();
                    if (act.selectionRules != null) actCopy.selectionRules = act.selectionRules.Clone();
                    if (act.calculation != null)
                    {
                        var calcClone = new SkillCalculation();
                        EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(act.calculation), calcClone);
                        actCopy.calculation = calcClone;
                    }
                    actCopy.SetRoot(root);
                    actCopy.Uid = "Node" + root.GetAvailableUid();
                    actCopy.Position = act.Position + offset;
                    root.Actions.Add(actCopy);
                    copy = actCopy;
                }
                else if (orig is Branch br)
                {
                    var brCopy = br.Copy();
                    brCopy.SetRoot(root);
                    brCopy.Uid = "Node" + root.GetAvailableUid();
                    brCopy.Position = br.Position + offset;
                    root.Branchs.Add(brCopy);
                    copy = brCopy;
                }
                else continue;
                cloneMap[orig.Uid] = copy;
            }

            // Rewire internal execution & non-execution links on the cloned event nodes
            foreach (var kv in cloneMap)
            {
                string origUid = kv.Key;
                var copy = kv.Value;

                // Clear incoming execution port 0 on the root clone (it will receive ONLY `link`);
                // for internal clones, keep only links coming from inside `cloneMap`.
                for (int p = 0; p < copy.inputPort.Count; p++)
                {
                    var inPort = copy.inputPort[p];
                    if (IsExecutionInput(inPort))
                    {
                        var updated = new List<string>();
                        if (origUid != sharedRoot.Uid)
                        {
                            foreach (var inLink in inPort.uid)
                            {
                                string[] parts = inLink.Split('#');
                                if (cloneMap.TryGetValue(parts[0], out var clonedParent))
                                    updated.Add(clonedParent.Uid + "#" + (parts.ElementAtOrDefault(1) ?? "0"));
                            }
                        }
                        inPort.uid = updated;
                    }
                    else
                    {
                        // Non-execution inputs (Entity / Variable / Math / Condition): share existing upstream input nodes
                        // and register back-links on their output ports!
                        foreach (var inLink in inPort.uid)
                        {
                            string[] parts = inLink.Split('#');
                            int srcOut = parts.Length > 1 && int.TryParse(parts[1], out int parsed) ? parsed : 0;
                            if (allNodes.TryGetValue(parts[0], out var srcNode) && srcOut < srcNode.outputPort.Count)
                            {
                                string back = copy.Uid + "#" + p;
                                if (!srcNode.outputPort[srcOut].uid.Contains(back))
                                    srcNode.outputPort[srcOut].uid.Add(back);
                            }
                        }
                    }
                }

                for (int p = 0; p < copy.outputPort.Count; p++)
                {
                    var outPort = copy.outputPort[p];
                    if (!IsExecutionOutput(outPort)) continue;
                    for (int i = 0; i < outPort.uid.Count; i++)
                    {
                        string[] parts = outPort.uid[i].Split('#');
                        if (cloneMap.TryGetValue(parts[0], out var clonedChild))
                            outPort.uid[i] = clonedChild.Uid + "#" + (parts.ElementAtOrDefault(1) ?? "0");
                    }
                }

                // Update RecipientSelector StringValues[0] if this cloned SelectTarget points to a cloned child
                if (copy is Action copyAct && copyAct.ClassName == "SelectTarget" && copyAct.StringValues.Count > 0)
                {
                    string[] svParts = (copyAct.StringValues[0] ?? "").Split('#');
                    if (svParts.Length == 2 && cloneMap.TryGetValue(svParts[0], out var clonedRecipient))
                        copyAct.StringValues[0] = clonedRecipient.Uid + "#" + svParts[1];
                }
            }

            // Detach `link` from `sharedRoot` and attach it to `cloneMap[sharedRoot.Uid]`
            var newEntry = cloneMap[sharedRoot.Uid];
            Unlink(link.source, link.output, sharedRoot, link.input);
            Wire(link.source, newEntry, link.input, link.output);
            return newEntry as Action;
        }

        [MenuItem("Tools/技能工作台/一键无损归并优化全部技能节点图")]
        public static void OptimizeAllProjectSkillGraphs()
        {
            int scanned = 0, changedGraphs = 0, totalEnt = 0, totalVar = 0, totalAct = 0, totalBr = 0;
            bool cancelled = false;
            int total = 0;
            try
            {
                var paths = GameSkillPaths.FindSkills("t:GraphObject")
                    .Union(AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets" }))
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Where(p => !string.IsNullOrEmpty(p))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .ToArray();
                total = paths.Length;

                for (int i = 0; i < paths.Length; i++)
                {
                    string path = paths[i];
                    if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                        "一键无损归并优化全部技能节点图",
                        $"正在优化 ({i + 1}/{paths.Length})：{System.IO.Path.GetFileNameWithoutExtension(path)}",
                        (float)(i + 1) / Mathf.Max(1, paths.Length)))
                    {
                        cancelled = true;
                        break;
                    }

                    var asset = AssetDatabase.LoadAssetAtPath<GraphObject>(path);
                    if (!asset || asset is SkillFormula || asset.RootSet == null) continue;
                    scanned++;
                    var stats = OptimizeGraph(asset);
                    // Also mark dirty if legacy serialized mRoot references block still exists in YAML so Unity writes slimmed YAML!
                    bool hadLegacySerializedRoot = false;
                    string fullPath = System.IO.Path.GetFullPath(path);
                    if (System.IO.File.Exists(fullPath))
                    {
                        // Check if YAML still contains serialized mRoot reference field from before [NonSerialized]
                        foreach (var line in System.IO.File.ReadLines(fullPath))
                        {
                            if (line.Contains("mRoot:", StringComparison.Ordinal))
                            {
                                hadLegacySerializedRoot = true;
                                break;
                            }
                        }
                    }

                    if (stats.AnyChanged || hadLegacySerializedRoot)
                    {
                        asset.InvalidateCompiledGraph();
                        EditorUtility.SetDirty(asset);
                        changedGraphs++;
                        totalEnt += stats.mergedEntities;
                        totalVar += stats.mergedVariables;
                        totalAct += stats.mergedActions;
                        totalBr += stats.mergedBranches;
                    }
                }
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
            }

            if (changedGraphs > 0) AssetDatabase.SaveAssets();
            Debug.Log($"SKILL_GRAPH_OPTIMIZE cancelled={cancelled} scanned={scanned}/{total} saved={changedGraphs} mergedEntities={totalEnt} mergedVariables={totalVar} mergedActions={totalAct} mergedBranches={totalBr}");
            if (!Application.isBatchMode)
            {
                string header = cancelled
                    ? $"已手动取消（已处理 {scanned}/{total} 张技能图）：\n"
                    : $"已完成全部技能图无损归并瘦身（共扫描 {scanned} 张技能图）：\n";
                string summary = header +
                                 $"• 更新保存资产：{changedGraphs} 张\n" +
                                 $"• 归并共享实体节点（Entity）：{totalEnt} 个\n" +
                                 $"• 归并共享变量节点（Variable）：{totalVar} 个\n" +
                                 $"• 归并同构命中子动作（Action）：{totalAct} 个\n" +
                                 $"• 归并同构子分支（Branch）：{totalBr} 个";
                EditorUtility.DisplayDialog("一键无损归并优化全部技能节点图", summary, "确定");
            }
        }
    }

    /// <summary>
    /// Ensures any Timeline / Workbench skill edits saved via Ctrl+S / File -> Save Project / AssetDatabase.SaveAssets
    /// automatically run lossless node pooling and hit-subgraph merging before writing to disk.
    /// </summary>
    internal sealed class SkillGraphSaveOptimizer : AssetModificationProcessor
    {
        private static bool running;

        private static string[] OnWillSaveAssets(string[] paths)
        {
            if (running || paths == null || paths.Length == 0) return paths;
            if (EditorApplication.isPlayingOrWillChangePlaymode || AssetDatabase.IsAssetImportWorkerProcess()) return paths;

            running = true;
            try
            {
                foreach (string path in paths)
                {
                    if (string.IsNullOrEmpty(path) || !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase)) continue;
                    var type = AssetDatabase.GetMainAssetTypeAtPath(path);
                    if (type == null || !typeof(GraphObject).IsAssignableFrom(type) || typeof(SkillFormula).IsAssignableFrom(type)) continue;
                    var graph = AssetDatabase.LoadAssetAtPath<GraphObject>(path);
                    if (!graph || graph is SkillFormula || graph.RootSet == null) continue;
                    if (MasterGraphWindow.IsEditing(graph)) continue;
                    SkillWorkbench.OptimizeGraph(graph);
                }
            }
            finally
            {
                running = false;
            }
            return paths;
        }
    }
}
