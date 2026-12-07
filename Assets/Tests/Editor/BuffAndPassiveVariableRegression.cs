using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEditor.Compilation;
using SoftKitty.MasterCombatCore;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SoftKitty.Tests
{
    public static class BuffAndPassiveVariableRegression
    {
        public static void RunFromCommandLine() => PassiveSkillRegression.RunSuite(true);
    }

    public static partial class PassiveSkillRegression
    {
        private const string VariableBuff = "test.dynamic-variable.burn";
        private const string TaggedSharedBuff = "test.dynamic-variable.tagged-shared";
        private const string SyncBuff = "test.dynamic-variable.sync";
        private const string VariableEvent = "test.dynamic-variable";
        private static bool VariableSuite => SessionState.GetBool(Key + "variables", false);

        private sealed class VariableGate : PassiveConditionAssetBase
        {
            public override bool Evaluate(in PassiveTriggerContext context, Entity owner, Entity target)
                => context.TryGetVariable("threshold", out float threshold) && context.HpRatio < threshold &&
                   context.TryGetVariable("flag", out float flag) && flag == 0f &&
                   context.TryGetVariable("zero", out float zero) && zero == 0f;
        }

        private static SkillDynamicVariableDef Def(string uid, float value, SkillDynamicVariableType type = SkillDynamicVariableType.Float)
            => new SkillDynamicVariableDef { uid = uid, defaultValue = value, type = type };

        private static void BindDynamic(VariableClass node, string key)
        {
            node.Type = VariableType.DynamicVariable;
            node.VariableUid = key;
        }

        private static void VariableEditorChecks()
        {
            var graph = New<PassiveSkillGraph>();
            graph.dynamicVariables.Add(Def("threshold", .3f));
            var table = New<SkillLevelTable>();
            table.rows.Add(new SkillLevelTable.Row { fields = { new SkillLevelTable.Field { key = "coefficient" } } });
            foreach (string key in new[] { "", "threshold", "Layer", "TotalLayers", "skill.level", "level.x", "hit.x", "passive.x", "coefficient" })
                Check(SkillWorkbench.VariableNameIssue(key, graph.dynamicVariables, new[] { table }) != null, "accepted invalid variable " + key);
            Check(SkillWorkbench.VariableNameIssue("allowed", graph.dynamicVariables, new[] { table }) == null, "valid variable rejected");
            var node = Add(graph, "OverTimeEffect");
            node.buffVariableOverrides.Add(new SkillDynamicVariableOverride { uid = "threshold", value = 0f });
            var dataCopy = new Action(node);
            Check(dataCopy.buffVariableOverrides.Single().enabled && dataCopy.buffVariableOverrides.Single().value == 0f &&
                  dataCopy.buffVariableOverrides[0] != node.buffVariableOverrides[0], "action copy lost override or aliased it");
            BindDynamic(Value(graph, node, 2), "threshold");
            var buff = new OverTimeEffect { durationVariableUid = "threshold",
                attributeModifiers = { new BuffAttributeModifier { variableUid = "threshold" } } };
            SkillWorkbench.RenameVariableReferences(graph, buff, "threshold", "renamed");
            graph.dynamicVariables[0].uid = "renamed";
            Check(buff.durationVariableUid == "renamed" && buff.attributeModifiers[0].variableUid == "renamed", "Buff input rename");
            Save(graph, "Persist");
            AssetDatabase.SaveAssets();
            string path = Folder + "/Persist.asset";
            Resources.UnloadAsset(graph);
            var reopened = AssetDatabase.LoadAssetAtPath<PassiveSkillGraph>(path);
            Check(reopened.dynamicVariables.Single().uid == "renamed" &&
                  reopened.RootSet.Variables.Any(v => v.Type == VariableType.DynamicVariable && v.VariableUid == "renamed") &&
                  reopened.RootSet.Actions.Single().buffVariableOverrides.Single().enabled, "asset reopen lost declaration, reference or override");
            Object.DestroyImmediate(table);
        }

        private static SkillDamageFlow DamageFlow(string name, SkillFormula formula)
        {
            var flow = New<SkillDamageFlow>();
            flow.stages.Add(new SkillDamageFlow.Stage { id = "base", label = "base", kind = SkillDamageFlow.Kind.BaseDamage, formula = formula });
            flow.stages.Add(new SkillDamageFlow.Stage { id = "life", label = "life", kind = SkillDamageFlow.Kind.ApplyHealth });
            return Save(flow, name);
        }

        private static void CreateVariableFixtures()
        {
            var burn = New<SkillFormula>();
            var dealer = new EntityClass(burn.RootSet) { Type = EntityType.Dealer };
            burn.RootSet.Entities.Add(dealer);
            var atk = new VariableClass(burn.RootSet) { Type = VariableType.Attribute, AttributeKey = "atk" };
            burn.RootSet.Variables.Add(atk);
            var ratio = new VariableClass(burn.RootSet) { Type = VariableType.DynamicVariable, VariableUid = "burnRatio" };
            burn.RootSet.Variables.Add(ratio);
            var layer = new VariableClass(burn.RootSet) { Type = VariableType.DynamicVariable, VariableUid = "Layer" };
            burn.RootSet.Variables.Add(layer);
            var multiply = new MathClass(burn.RootSet) { Type = MathType.Multiply };
            burn.RootSet.Maths.Add(multiply);
            var result = new MathClass(burn.RootSet) { Type = MathType.Multiply };
            burn.RootSet.Maths.Add(result);
            Link(dealer, atk, 0); Link(atk, multiply, 0); Link(ratio, multiply, 1); Link(multiply, result, 0); Link(layer, result, 1);
            burn.outputUid = result.Uid;
            Save(burn, "BurnFormula");

            var periodic = New<GraphObject>();
            var impact = Add(periodic, "FormulaImpact");
            SkillWorkbench.BindEntityRole(periodic.RootSet, impact, 1, EntityType.Dealer);
            SkillWorkbench.BindEntityRole(periodic.RootSet, impact, 2, EntityType.Target);
            impact.IntValues[0] = (int)SkillPlayback.Style.Direct;
            impact.calculation.flow = DamageFlow("BurnFlow", burn);
            impact.WaitTime = .08f;
            Save(periodic, "Periodic");
            var sync = New<GraphObject>();
            ChangeHealth(sync, null, 0);
            BindDynamic(Value(sync, sync.RootSet.Actions.Single(), 2), "amount");
            Save(sync, "Sync");
            DamageFlow("PassiveFlow", Formula("PassiveAmount", 0, "amount"));

            var db = GameManager.OverTimeEffectData;
            db.overTimeEffects.Add(new OverTimeEffect
            {
                uid = VariableBuff, name = "Independent burn test", tags = { "Debuff", "Burn" }, DesignGraph = periodic, layered = true,
                maxLayer = 2, stackingMode = BuffStackingMode.IndependentInstances, duration = 2f,
                durationVariableUid = "duration",
                DeclaredVariables = { Def("burnRatio", 1.2f), Def("attackRatio", .9f), Def("duration", 2f), Def("hitDamage", 0f) },
                attributeModifiers = { new BuffAttributeModifier { attributeUid = "atk", variableUid = "attackRatio" } }
            });
            db.overTimeEffects.Add(new OverTimeEffect
            {
                uid = SyncBuff, name = "Synchronous tick test", DesignGraph = sync, duration = 4f,
                DeclaredVariables = { Def("amount", 12f) }
            });
            db.overTimeEffects.Add(new OverTimeEffect
            {
                uid = TaggedSharedBuff, name = "Tagged shared status", category = " Debuff ",
                layered = true, permanent = true, DeclaredVariables = { Def("burnRatio", 2f) }
            });
            db.GetId(TaggedSharedBuff);
            db.GetId(VariableBuff);
            db.GetId(SyncBuff);
            CreateGenericStatusFixtures();
            EditorUtility.SetDirty(db);
            AssetDatabase.SaveAssets();
        }

        private static void CreateGenericStatusFixtures()
        {
            var formula = New<SkillFormula>();
            var role = new EntityClass(formula.RootSet) { Type = EntityType.Target };
            formula.RootSet.Entities.Add(role);
            NodeBase sum = null;
            foreach (BuffValueMetric metric in Enum.GetValues(typeof(BuffValueMetric)))
            {
                var variable = new VariableClass(formula.RootSet)
                {
                    Type = VariableType.BuffState, buffScope = BuffValueScope.ByTag,
                    buffKey = "Debuff", buffMetric = metric, buffVariableUid = "burnRatio", Constant = 1f
                };
                formula.RootSet.Variables.Add(variable);
                Link(role, variable, 0);
                if (sum == null) sum = variable;
                else
                {
                    var add = new MathClass(formula.RootSet) { Type = MathType.Add };
                    formula.RootSet.Maths.Add(add);
                    Link(sum, add, 0);
                    Link(variable, add, 1);
                    sum = add;
                }
            }
            formula.outputUid = sum.Uid;
            Save(formula, "StatusFormula");
            DamageFlow("StatusFormulaFlow", formula);

            SkillLevelTable LevelTable(string name, float ratio)
            {
                var table = New<SkillLevelTable>();
                table.rows.Add(new SkillLevelTable.Row
                {
                    fields = { new SkillLevelTable.Field { key = "stacks", value = 2f },
                        new SkillLevelTable.Field { key = "ratio", value = ratio } }
                });
                return Save(table, name);
            }

            var active = New<GraphObject>();
            active.skillLevelTable = LevelTable("StatusCastLevels", 4f);
            var rootBuff = Add(active, "OverTimeEffect");
            var impact = Add(active, "FormulaImpact");
            impact.IntValues[0] = (int)SkillPlayback.Style.Direct;
            SkillWorkbench.BindEntityRole(active.RootSet, impact, 1, EntityType.Dealer);
            SkillWorkbench.BindEntityRole(active.RootSet, impact, 2, EntityType.Target);
            impact.calculation.flow = DamageFlow("StatusImpactFlow", Formula("StatusImpactAmount", 1f));
            impact.calculation.levels = LevelTable("StatusImpactLevels", 7f);
            Value(active, impact, 3).Constant = 1f;
            impact.EnsureArrivalPort();
            var hitBuff = Add(active, "OverTimeEffect", impact);
            void Configure(Action action, string uid)
            {
                SkillWorkbench.BindEntityRole(active.RootSet, action, 1, EntityType.Target);
                Value(active, action, 2).Constant = GameManager.OverTimeEffectData.GetId(uid);
                action.buffAddLayersVariableUid = "level.stacks";
                action.buffVariableOverrides.Add(new SkillDynamicVariableOverride
                    { uid = "burnRatio", value = -1f, sourceVariableUid = "level.ratio" });
            }
            Configure(rootBuff, TaggedSharedBuff);
            Configure(hitBuff, VariableBuff);
            hitBuff.buffVariableOverrides.Add(new SkillDynamicVariableOverride
                { uid = "hitDamage", value = -1f, sourceVariableUid = "hit.raw" });
            Save(active, "StatusActive");

            var removal = New<GraphObject>();
            var remove = Add(removal, "OverTimeEffect");
            remove.IntValues[0] = (int)OverTimeEffectAction.actions.Remove_Effect;
            remove.buffByTag = true;
            remove.buffTag = "Debuff";
            remove.EnsureStatusRemovalPort();
            var follow = Add(removal, "OverTimeEffect", remove);
            SkillWorkbench.BindEntityRole(removal.RootSet, follow, 1, EntityType.Target);
            Value(removal, follow, 2).Constant = GameManager.OverTimeEffectData.GetId(SyncBuff);
            follow.buffVariableOverrides.Add(new SkillDynamicVariableOverride
                { uid = "amount", value = -1f, sourceVariableUid = SkillDynamicVariables.RemovedStatusLayersKey });
            Check(SkillWorkbench.HasUpstreamStatusRemoval(removal, follow), "workbench recognises removal event context");
            Save(removal, "StatusRemoval");
        }

        private static IEnumerator VariableRuntimeChecks()
        {
            battle = SceneManager.GetActiveScene();
            float originalInterval = GameManager.OverTimeEffectData.OverTimeEffectInterval;
            GameManager.OverTimeEffectData.OverTimeEffectInterval = 100f;
            try
            {
            SkillPreviewResources.EnsureInitialized();
            yield return Wait(() => !SkillPreviewResources.IsLoading, "initialize resources");
            var seed = GameManager.EntityManagerData.EntityData.EntityList.Select(e => GameManager.GetEntity(e.uid))
                .First(e => e != null && !GameManager.GetEntityInstance(e.uid) && e.GetAttributeData("chp") != null &&
                            e.GetAttributeFloat("hp") >= 10 && e.GetAttributeData("atk") != null);
            seed.MultipleInstances = true;
            template = seed.uid;
            hero = Actor("friendly", 0); enemy = Actor("hostile", 2); ally = Actor("friendly", -5);
            enemy.mData.GetAttributeData("hp").SetValue(1000f);
            enemy.mData.GetAttributeData("chp").SetValue(1000f);
            hero.mData.GetAttributeData("atk").SetValue(100f);
            ally.mData.GetAttributeData("atk").SetValue(200f);
            enemy.mData.GetAttributeData("atk").SetValue(100f);
            var shortLayer = new Dictionary<string, float> { ["burnRatio"] = 1.5f, ["attackRatio"] = .85f };
            var longLayer = new Dictionary<string, float> { ["duration"] = 3f };
            var target = enemy.mData;
            var burn = target.AddOverTimeEffect(VariableBuff, hero.mData, runtimeVariables: shortLayer);
            target.AddOverTimeEffect(VariableBuff, ally.mData, runtimeVariables: longLayer);
            Check(burn.IndependentLayerCount == 2 && burn.timer == 3f && Near(target.GetAttributeFloat("atk"), 76.5f), "two independent modifiers");
            Check(burn.independentLayers[0].casterSnapshot?.GetAttribute("atk") == 100f &&
                  burn.independentLayers[1].casterSnapshot?.GetAttribute("atk") == 200f, "each layer captures its own attack");
            ulong retired = hero.mData.RuntimeId;
            Object.DestroyImmediate(hero.gameObject);
            Check(GameManager.GetEntityByRuntimeId(retired) == null, "caster left battle");
            target.UpdateOverTimeEffect(.5f);
            Check(target.GetAttributeFloat("chp") == 1000f, "FormulaImpact did not wait");
            yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "first periodic hosts complete");
            Check(Near(target.GetAttributeFloat("chp"), 610f),
                $"snapshot-backed damage 150 + 240, remaining health {target.GetAttributeFloat("chp")}");
            target.DispellOverTimeEffect(VariableBuff);
            Check(burn.layer == 1 && Near(burn.timer, 2.5f) && Near(target.GetAttributeFloat("atk"), 90f), "dispel earliest modifier and keep remaining time");
            target.AddOverTimeEffect(VariableBuff, ally.mData, runtimeVariables: shortLayer);
            var oldest = burn.independentLayers[1];
            target.AddOverTimeEffect(VariableBuff, ally.mData, runtimeVariables: longLayer);
            Check(!burn.independentLayers.Contains(oldest) && burn.layer == 2 && Near(target.GetAttributeFloat("atk"), 81f), "cap replaces earliest");
            target.RemoveOverTimeEffect(VariableBuff);
            Check(target.GetOverTimeEffect(VariableBuff) == null && Near(target.GetAttributeFloat("atk"), 100f), "immediate full removal");

            target.GetAttributeData("chp").SetValue(1000f);
            target.AddOverTimeEffect(VariableBuff, ally.mData, runtimeVariables: shortLayer);
            target.AddOverTimeEffect(VariableBuff, ally.mData, runtimeVariables: longLayer);
            target.UpdateOverTimeEffect(2f);
            Check(target.GetOverTimeEffect(VariableBuff)?.layer == 1 && Near(target.GetAttributeFloat("atk"), 90f), "2s modifier expired independently");
            target.UpdateOverTimeEffect(1f);
            Check(target.GetOverTimeEffect(VariableBuff) == null && Near(target.GetAttributeFloat("atk"), 100f), "3s modifier expired");
            yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "expiring periodic hosts complete");
            Check(Near(target.GetAttributeFloat("chp"), 220f),
                $"independent delayed tick inputs after expiry, remaining health {target.GetAttributeFloat("chp")}");

            hero = Actor("friendly", 0);
            hero.mData.GetAttributeData("chp").SetValue(200f);
            target.GetAttributeData("chp").SetValue(200f);
            target.AddOverTimeEffect(SyncBuff, ally.mData, runtimeVariables: new Dictionary<string, float> { ["amount"] = 15f });
            hero.mData.AddOverTimeEffect(SyncBuff, ally.mData);
            void Nested(string uid, float change, Entity source)
            {
                if (uid == "chp") hero.mData.UpdateOverTimeEffect(1f);
            }
            target.RegisterAttributeChangeCallback(Nested);
            target.UpdateOverTimeEffect(1f);
            target.UnRegisterAttributeChangeCallback(Nested);
            Check(Near(target.GetAttributeFloat("chp"), 185f) && Near(hero.GetAttributeFloat("chp"), 188f), "synchronous nested tick values");
            target.RemoveOverTimeEffect(SyncBuff);
            hero.mData.RemoveOverTimeEffect(SyncBuff);
            yield return CheckGenericStatusFeatures();
            CheckBuffRefreshAndMutation(target);
            CheckLegacyBuffs(target, ally.mData);
            yield return CheckPassiveVariableSlots();
            yield return CheckYiyangzhiAndYanghuo();
            yield return CheckFiveProtagonistSkills();
            yield return CheckFourPurpleSkills();
            yield return CheckTwoRedPoisonSkills();
            yield return CheckCrossBatchStatusSynergies();
            yield return CheckTwoPurpleSwordSkills();
            yield return CheckSkillClipPlayerBlendingAndComboRefCounts();
            yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "retire tick hosts");
            foreach (var file in new[] { "Periodic.asset", "BurnFlow.asset", "PassiveFlow.asset" })
                Check((AssetCacheManager.Instance.FindOrgObjCache(Load<ScriptableObject>(file))?.RefCount ?? 0) == 0, "leaked " + file);
            }
            finally
            {
                GameManager.OverTimeEffectData.OverTimeEffectInterval = originalInterval;
            }
        }

        private static IEnumerator CheckGenericStatusFeatures()
        {
            var target = enemy.mData;
            var caster = ally.mData;
            var burnSetting = GameManager.GetOverTimeEffect(VariableBuff);
            var copy = burnSetting.Copy();
            Check(copy.HasTag(" Debuff ") && copy.HasTag("Burn") && !copy.HasTag("burn") &&
                !copy.HasTag(" ") && GameManager.GetOverTimeEffect(TaggedSharedBuff).HasTag("Debuff"), "status tag matching");
            copy.tags.Clear();
            Check(burnSetting.HasTag("Burn"), "copied status aliases original tags");

            var graph = New<GraphObject>();
            var role = new EntityClass(graph.RootSet) { Type = EntityType.Target };
            graph.RootSet.Entities.Add(role);
            var runtime = new GraphRuntimeState();
            graph.RootSet.InitRuntimeState(ref runtime);
            runtime.RootState.SetInvolvedEntity("Dealer", caster);
            runtime.RootState.SetInvolvedEntity("Target", target);
            runtime.HandlerStates = new HandlerRuntimeState[1];

            var add = Add(graph, "OverTimeEffect");
            Value(graph, add, 2).Constant = burnSetting.id;
            runtime.NodeStates = new NodeRuntimeState[1];
            runtime.Hash = 1;
            add.buffAddLayers = 2;
            add.buffAddLayersVariableUid = "level.stacks";
            add.buffVariableOverrides.Add(new SkillDynamicVariableOverride
                { uid = "burnRatio", value = 1.5f, sourceVariableUid = "level.ratio" });
            var addRuntime = new OverTimeEffectAction().InitAction(add);
            addRuntime.inputPort[1].connectedNodes.Add(role);
            addRuntime.inputPort[2].connectedNodes.Add(Value(graph, add, 2).Copy());
            addRuntime.Execute(runtime);
            Check(target.GetOverTimeEffectLayer(VariableBuff) == 2 &&
                target.GetOverTimeEffect(VariableBuff).TryGetLayerVariable(0, "burnRatio", out float ratio) &&
                ratio == 1.5f, "constant layer and variable fallbacks");
            for (int i = 0; i < 3; i++) target.AddOverTimeEffect(TaggedSharedBuff, caster);
            target.AddOverTimeEffect(SyncBuff, caster);
            Check(target.GetOverTimeEffectCountByTag("Debuff") == 2 && target.GetOverTimeEffectLayersByTag("Debuff") == 5,
                "status count differs from layer count");

            var condition = new Handler(graph.RootSet) { ClassName = "OverTimeEffect" };
            condition.ResetInputPortSetting();
            condition.IntValues.Clear();
            condition.IntValues.AddRange(new[] { (int)OverTimeEffectHandler.logics.Layer_Greater_Than, 2, 0, 1, 1 });
            condition.StringValues.Clear();
            condition.StringValues.AddRange(new[] { VariableBuff, "Debuff" });
            var handler = new OverTimeEffectHandler().InitHandler(condition);
            handler.inputPort[0].connectedNodes.Add(role);
            handler.Update(runtime);
            Check(!runtime.HandlerStates[0].Active, "tag condition counts two status kinds");
            handler.metric = BuffValueMetric.TotalLayers;
            handler.Update(runtime);
            Check(runtime.HandlerStates[0].Active, "tag condition counts five layers");

            yield return CheckBuffStateFormulas(runtime.RootState, target);

            var dispelled = Equip(enemy, Listener(PassiveTriggerEvent.OnBuffChanged, entry =>
            {
                entry.buffUid = VariableBuff;
                entry.buffTiming = PassiveBuffChangeTiming.Removed;
                entry.buffRemoveReasons = PassiveBuffRemoveReasonFlags.Dispelled;
            }));
            var cleared = Equip(enemy, Listener(PassiveTriggerEvent.OnBuffChanged, entry =>
            {
                entry.buffUid = TaggedSharedBuff;
                entry.buffTiming = PassiveBuffChangeTiming.Removed;
                entry.buffRemoveReasons = PassiveBuffRemoveReasonFlags.Cleared;
            }));
            addRuntime.buffByTag = true;
            addRuntime.buffTag = "Debuff";
            addRuntime.action = OverTimeEffectAction.actions.Dispell_Effect;
            addRuntime.inputPort[2].connectedNodes.Clear();
            addRuntime.Execute(runtime);
            var vars = runtime.RootState.DynamicVariableDic;
            Check(vars[SkillDynamicVariables.RemovedStatusLayersKey] == 2 && vars[SkillDynamicVariables.RemovedStatusCountKey] == 2,
                "tag dispel removes one layer per matching status");
            addRuntime.buffTag = "Burn";
            addRuntime.Execute(runtime);
            Check(Count(dispelled) == 1 && target.GetOverTimeEffect(VariableBuff) == null, "tag dispel emits Dispelled");
            addRuntime.action = OverTimeEffectAction.actions.Remove_Effect;
            addRuntime.buffTag = "Debuff";
            addRuntime.Execute(runtime);
            Check(vars[SkillDynamicVariables.RemovedStatusLayersKey] == 2 && vars[SkillDynamicVariables.RemovedStatusCountKey] == 1 &&
                Count(cleared) == 1 && target.GetOverTimeEffect(SyncBuff) != null, "tag remove emits Cleared and preserves untagged status");
            Clear();
            target.RemoveOverTimeEffect(SyncBuff);

            var active = Load<GraphObject>("StatusActive.asset");
            var host = Cast(active, ally, enemy);
            yield return Wait(() => target.GetOverTimeEffectLayer(TaggedSharedBuff) == 2 &&
                target.GetOverTimeEffectLayer(VariableBuff) == 2, "cast-root and settlement status applications");
            Check(target.GetOverTimeEffect(TaggedSharedBuff).TryGetLayerVariable(0, "burnRatio", out ratio) && ratio == 4f,
                "cast-root level column overrides status variable");
            Check(target.GetOverTimeEffect(VariableBuff).TryGetLayerVariable(0, "burnRatio", out ratio) && ratio == 7f,
                "settled action sees formula level column");
            Check(target.GetOverTimeEffect(VariableBuff).TryGetLayerVariable(0, "hitDamage", out float hitDamage) && hitDamage == 1f,
                "settled action sees data written by the current damage segment");
            Object.DestroyImmediate(host.gameObject);
            var removal = Cast(Load<GraphObject>("StatusRemoval.asset"), ally, enemy);
            yield return Wait(() => target.GetOverTimeEffect(SyncBuff) != null, "removal event continuation");
            Check(target.GetOverTimeEffectLayersByTag("Debuff") == 0 &&
                target.GetOverTimeEffect(SyncBuff).TryGetLayerVariable(0, "amount", out float removed) && removed == 4f,
                "downstream action sees total removed layers");
            Object.DestroyImmediate(removal.gameObject);
            target.RemoveOverTimeEffect(SyncBuff);
            Object.DestroyImmediate(graph);
        }

        private static IEnumerator CheckBuffStateFormulas(RootRuntimeState context, Entity target)
        {
            var formula = Load<SkillFormula>("StatusFormula.asset");
            string result = formula.outputUid;
            var expected = new[] { 5f, 2f, 5f, 9f };
            foreach (var node in formula.RootSet.Variables)
            {
                int i = (int)node.buffMetric;
                formula.outputUid = node.Uid;
                formula.Invalidate();
                Check(formula.Evaluate(context) == expected[i], "formula status metric " + node.buffMetric);
                var key = SkillFormula.BuffStateInputKey(formula.RootSet.Entities.Single(), node);
                Check(formula.Evaluate(context, new Dictionary<string, float> { [key] = 19f }) == 19f,
                    "standalone status sample " + node.buffMetric);
            }
            formula.outputUid = result;
            formula.Invalidate();
            var flow = Load<SkillDamageFlow>("StatusFormulaFlow.asset");
            var source = DamageProgramExport.Source(flow, out _);
            var scratch = Path.Combine("Library", "StatusFormula-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                var cs = Path.Combine(scratch, "Fixture.cs");
                var dll = Path.Combine(scratch, "Fixture.dll");
                File.WriteAllText(cs, source);
                CompilerMessage[] messages = null;
                var builder = new AssemblyBuilder(dll, new[] { cs })
                {
                    flags = AssemblyBuilderFlags.EditorAssembly,
                    additionalReferences = new[]
                    {
                        typeof(SkillDamageFlow).Assembly.Location,
                        typeof(InitializeOnLoadMethodAttribute).Assembly.Location
                    }
                };
                builder.buildFinished += (_, completed) => messages = completed;
                Check(builder.Build(), "start status formula C# compilation");
                yield return Wait(() => messages != null, "compile generated status formula C#", 30f);
                Check(!messages.Any(message => message.type == CompilerMessageType.Error),
                    string.Join("\n", messages.Select(message => message.message)));
                var assembly = System.Reflection.Assembly.Load(File.ReadAllBytes(dll));
                var type = assembly.GetTypes().Single(item => item.IsSubclassOf(typeof(GeneratedDamageProgram)));
                var program = (GeneratedDamageProgram)Activator.CreateInstance(type);
                var calculation = new SkillCalculation { flow = flow };
                var input = new GeneratedDamageProgram.Inputs(calculation, context, null, target.GetAttributeData("chp"), default, 1, 100);
                using var execution = program.Calculate(input);
                while (execution.MoveNext()) { }
                Check(input.Damage == expected.Sum(), "compiled damage program reads all four status metrics");
            }
            finally { Directory.Delete(scratch, true); }
        }

        private static IEnumerator CheckSkillClipPlayerBlendingAndComboRefCounts()
        {
            var huanying = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>("Assets/Resources/宗师之上/逻辑资源/技能/幻影剑诀/幻影剑诀.asset");
            var canglang = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>("Assets/Resources/宗师之上/逻辑资源/技能/沧浪剑法/沧浪剑法.asset");
            var kuangfeng = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>("Assets/Resources/宗师之上/逻辑资源/技能/狂风快剑/狂风快剑.asset");
            Check(huanying && canglang && kuangfeng, "load three sword skills for clip blend check");

            var hyMotion = SkillMotion.For(huanying.RootSet.Actions.First(SkillMotion.UsesBinding), huanying);
            var clMotion = SkillMotion.For(canglang.RootSet.Actions.First(SkillMotion.UsesBinding), canglang);
            var kfMotion = SkillMotion.For(kuangfeng.RootSet.Actions.First(SkillMotion.UsesBinding), kuangfeng);
            Check(hyMotion.enableClipBlend &&
                  Near(hyMotion.clipBlendInSeconds, SkillMotion.DefaultClipBlendInSeconds) &&
                  Near(hyMotion.clipCrossfadeSeconds, SkillMotion.DefaultClipCrossfadeSeconds) &&
                  Near(hyMotion.clipBlendOutSeconds, SkillMotion.DefaultClipBlendOutSeconds) &&
                  Near(hyMotion.clipEarlyExitSeconds, SkillMotion.DefaultClipEarlyExitSeconds),
                  "existing skill asset defaults to enableClipBlend=true with reference blend values");

            var customMotion = hyMotion.Copy();
            customMotion.enableClipBlend = false;
            customMotion.clipBlendInSeconds = 0.11f;
            customMotion.clipCrossfadeSeconds = 0.22f;
            customMotion.clipBlendOutSeconds = 0.33f;
            customMotion.clipEarlyExitSeconds = 0.09f;
            var roundtrip = JsonUtility.FromJson<SkillMotion>(JsonUtility.ToJson(customMotion));
            Check(!roundtrip.enableClipBlend &&
                  Near(roundtrip.clipBlendInSeconds, 0.11f) &&
                  Near(roundtrip.clipCrossfadeSeconds, 0.22f) &&
                  Near(roundtrip.clipBlendOutSeconds, 0.33f) &&
                  Near(roundtrip.clipEarlyExitSeconds, 0.09f),
                  "SkillMotion preserves unchecked enableClipBlend and custom blend durations across serialization");

            var heroActor = Actor("friendly", 70f);
            var rigObj = Object.Instantiate(GameSkillPaths.Current.previewHero, heroActor.transform, false);
            var animator = rigObj.GetComponentInChildren<Animator>(true);
            Check(animator && animator.runtimeAnimatorController != null, "previewHero has runtimeAnimatorController");
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            GraphRuntimeState MakeCastState()
            {
                var root = new GraphRuntimeState();
                root.RootState.InvolvedEntityDic = new Dictionary<string, ulong>();
                root.RootState.DynamicVariableDic = new Dictionary<string, float>();
                return root.ForCast(heroActor.mData);
            }

            try
            {
                var hyClip = SkillAnimationClipField.Resolve(hyMotion);
                Check(hyClip != null && !hyClip.isLooping, "resolve jian_huanying_24120 clip");
                yield return null;
                animator.Update(0f);

                var allBones = animator.GetComponentsInChildren<Transform>(true);
                var idleRotations = allBones.ToDictionary(t => t, t => t.localRotation);

                var testBlend = new SkillClipBlendSettings(true, 0.12f, 0.12f, 0.25f, 0f);
                var player = animator.gameObject.AddComponent<SkillClipPlayer>();
                player.Play(animator, hyClip, MakeCastState(), initialTime: Math.Max(0d, hyClip.length - 0.04d), blend: testBlend);
                Check(player.enabled && Near(player.OutputWeight, 1f), "SkillClipPlayer full weight near end of clip");
                yield return null;

                Transform testBone = allBones.OrderByDescending(b => Quaternion.Angle(b.localRotation, idleRotations[b])).First();
                Quaternion qSkillEnd = testBone.localRotation;
                float totalArc = Quaternion.Angle(qSkillEnd, idleRotations[testBone]);
                Check(totalArc > 5f, $"selected bone {testBone.name} differs between skill tail and idle_yj ({totalArc:0.0} deg)");

                yield return Wait(() => player.IsFadingOut && player.OutputWeight > 0.15f && player.OutputWeight < 0.85f,
                    "enter mid fade-out back to idle_yj");
                Quaternion qMid = testBone.localRotation;
                Quaternion qIdleNow = idleRotations[testBone];
                float dSkillToMid = Quaternion.Angle(qSkillEnd, qMid);
                float dMidToIdle = Quaternion.Angle(qMid, qIdleNow);
                Check(!player.IsPlayingOrLoading && player.IsFadingOut, "IsPlayingOrLoading yields during FadingOut");
                Check(dSkillToMid > 0.5f && dMidToIdle > 0.5f && (dSkillToMid + dMidToIdle) <= totalArc + 8f,
                    $"mid fade-out bone {testBone.name} interpolates smoothly toward idle_yj (d1={dSkillToMid:0.1}, d2={dMidToIdle:0.1}, arc={totalArc:0.1})");

                yield return Wait(() => !player.enabled, "natural completion of fade-out to idle_yj");
                Check(Near(player.OutputWeight, 0f) && player.OutgoingClipCount == 0, "OutputWeight=0 and 0 outgoing clips after fade-out");

                AssetCacheManager.Instance.ClearUnUsed();
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
                try
                {
                    var fastComboMotionA = clMotion.Copy();
                    fastComboMotionA.clipBlendInSeconds = 0.15f;
                    fastComboMotionA.clipCrossfadeSeconds = 0.20f;
                    fastComboMotionA.clipBlendOutSeconds = 0.15f;

                    var fastComboMotionB = hyMotion.Copy();
                    fastComboMotionB.clipBlendInSeconds = 0.15f;
                    fastComboMotionB.clipCrossfadeSeconds = 0.20f;
                    fastComboMotionB.clipBlendOutSeconds = 0.15f;

                    var fastComboMotionC = kfMotion.Copy();
                    fastComboMotionC.clipBlendInSeconds = 0.15f;
                    fastComboMotionC.clipCrossfadeSeconds = 0.20f;
                    fastComboMotionC.clipBlendOutSeconds = 0.15f;

                    Check(heroActor.PlaySkillMotion(fastComboMotionA, MakeCastState(), out string errA) && errA == null, "play combo A");
                    yield return Wait(() => !player.IsLoadingClip && player.enabled && player.CurrentTime > 0.05d, "combo A playing");

                    Check(heroActor.PlaySkillMotion(fastComboMotionB, MakeCastState(), out string errB) && errB == null, "play combo B");
                    yield return Wait(() => !player.IsLoadingClip && player.OutgoingClipCount >= 1, "combo A->B crossfading");
                    Check(player.OutputWeight > 0.2f, "combo A->B preserves positive output weight without snapping to 0");

                    Check(heroActor.PlaySkillMotion(fastComboMotionC, MakeCastState(), out string errC) && errC == null, "play combo C mid A->B");
                    yield return Wait(() => !player.IsLoadingClip && player.OutgoingClipCount >= 1, "combo B->C crossfading");
                    yield return Wait(() => player.OutgoingClipCount == 0, "combo outgoing slots released after crossfade");

                    Check(fastComboMotionC.clipBinding.TryGetAddress(out string addrC), "addrC");
                    Check(player.PlayAddress(animator, heroActor.ResourceLoader, addrC, MakeCastState(),
                        initialTime: Math.Max(0d, fastComboMotionC.clipBinding.clipLength - 0.06d),
                        blend: fastComboMotionC.EffectiveClipBlend), "seek combo C near end");
                    yield return Wait(() => !player.IsLoadingClip && !player.enabled, "combo C finished fade-out");

                    foreach (var m in new[] { clMotion, hyMotion, kfMotion })
                    {
                        var asset = SkillAnimationClipField.Resolve(m);
                        int refCount = AssetCacheManager.Instance.FindOrgObjCache(asset)?.RefCount ?? 0;
                        Check(refCount == 0, $"combo clip {asset.name} RefCount == 0 (got {refCount})");
                    }
                }
                finally
                {
                    GameSkillPaths.SetPresentationLoadModeOverride(null);
                }
            }
            finally
            {
                if (heroActor) Object.Destroy(heroActor.gameObject);
            }
            yield return null;
        }

        private static void CheckBuffRefreshAndMutation(Entity target)
        {
            var first = ally.mData;
            var second = hero.mData;
            var definition = GameManager.GetOverTimeEffect(SyncBuff);
            var state = target.AddOverTimeEffect(SyncBuff, first, runtimeVariables: new Dictionary<string, float> { ["amount"] = 15f });
            target.UpdateOverTimeEffect(1f);
            target.AddOverTimeEffect(SyncBuff, second);
            Check(state.layer == 1 && state.timer == definition.duration && state.casterSnapshot.DealerId == second.RuntimeId &&
                  state.TryGetLayerVariable(0, "amount", out float reset) && reset == 12f, "single refresh resets to defaults and updates source");
            target.RemoveOverTimeEffect(SyncBuff);

            definition.layered = true;
            definition.stackingMode = BuffStackingMode.IndependentInstances;
            definition.durationVariableUid = "ttl";
            try
            {
                state = target.AddOverTimeEffect(SyncBuff, first);
                target.AddOverTimeEffect(SyncBuff, second, runtimeVariables: new Dictionary<string, float> { ["ttl"] = 1f });
                void Mutate(string key, float change, Entity source)
                {
                    if (key != "chp") return;
                    target.DispellOverTimeEffect(SyncBuff);
                    target.AddOverTimeEffect(SyncBuff, second);
                }
                float before = target.GetAttributeFloat("chp");
                target.RegisterAttributeChangeCallback(Mutate);
                try { target.UpdateOverTimeEffect(1f); }
                finally { target.UnRegisterAttributeChangeCallback(Mutate); }
                Check(Near(target.GetAttributeFloat("chp"), before - 12f) && state.layer == 2 &&
                      Near(state.independentLayers[0].timer, 3f) && Near(state.independentLayers[1].timer, 4f),
                    "tick snapshot excludes removed and newly added layers");
            }
            finally
            {
                target.RemoveOverTimeEffect(SyncBuff);
                definition.layered = false;
                definition.stackingMode = BuffStackingMode.SharedCounter;
                definition.durationVariableUid = "";
            }
        }

        private static void RemoveVariableFixtures()
        {
            var db = GameManager.OverTimeEffectData;
            if (db.overTimeEffects.RemoveAll(effect => effect.uid == VariableBuff || effect.uid == SyncBuff || effect.uid == TaggedSharedBuff) == 0) return;
            db.IdManager.idToKey.RemoveAll(mapping => mapping.key == VariableBuff || mapping.key == SyncBuff);
            EditorUtility.SetDirty(db);
            AssetDatabase.SaveAssetIfDirty(db);
        }

        private static bool Near(float a, float b) => Mathf.Abs(a - b) < .03f;

        private static void CheckLegacyBuffs(Entity target, Entity dealer)
        {
            foreach (string uid in new[] { "poison", "zszs.bleed" })
            {
                var def = GameManager.GetOverTimeEffect(uid);
                bool poison = uid == "poison";
                Check(def.layered == poison && def.stackingMode == BuffStackingMode.SharedCounter, uid + " legacy mode");
                bool layered = def.layered;
                int max = def.maxLayer;
                target.GetAttributeData("chp").SetValue(10000f);
                var state = target.AddOverTimeEffect(uid, dealer);
                float Damage()
                {
                    float before = target.GetAttributeFloat("chp");
                    CombatManager.ExecuteOverTimeEffect(uid, state.layer, dealer, target);
                    return before - target.GetAttributeFloat("chp");
                }
                float one = Damage();
                Check(one > 0f, uid + " single tick damage");
                if (!poison)
                {
                    target.AddOverTimeEffect(uid, dealer);
                    Check(state.layer == 1 && Near(Damage(), one), uid + " real asset stays single layer");
                    def.layered = true;
                    def.maxLayer = 3;
                }
                try
                {
                    target.AddOverTimeEffect(uid, dealer);
                    Check(state.layer == 2 && Near(Damage(), poison ? one * 2f : one), uid + " two layers");
                    for (int i = 0; i < def.maxLayer; i++) target.AddOverTimeEffect(uid, dealer);
                    Check(state.layer == def.maxLayer && Near(Damage(), poison ? one * def.maxLayer : one), uid + " capped layers");
                }
                finally { def.layered = layered; def.maxLayer = max; }
                target.RemoveOverTimeEffect(uid);
            }
            var noInputs = GameManager.OverTimeEffectData.overTimeEffects.First(e => e.DynamicVariables.Count == 0 && e.DeclaredVariables.Count == 0);
            Check(target.AddOverTimeEffect(noInputs.uid, dealer).sharedVariables == null, "no-parameter legacy state");
            target.RemoveOverTimeEffect(noInputs.uid);
            MovementSpeedBuff.Observe(target);
            foreach (string uid in new[] { "zszs.slow", "zszs.canglang.slow" })
            {
                float speed = target.GetAttributeFloat("speed");
                target.AddOverTimeEffect(uid, dealer);
                Check(target.GetAttributeFloat("speed") < speed, uid + " slows");
                target.RemoveOverTimeEffect(uid);
                Check(Near(target.GetAttributeFloat("speed"), speed), uid + " restores speed");
            }
        }

        private static IEnumerator CheckPassiveVariableSlots()
        {
            var owner = hero.mData;
            var victim = enemy.mData;
            victim.GetAttributeData("chp").SetValue(1000f);
            var graph = Listener(PassiveTriggerEvent.OnCustomEvent, entry => entry.customEventUid = VariableEvent);
            graph.dynamicVariables.AddRange(new[] { Def("threshold", .3f), Def("amount", 4f),
                Def("flag", 1f, SkillDynamicVariableType.Bool), Def("zero", 1f, SkillDynamicVariableType.Int) });
            var gate = ScriptableObject.CreateInstance<VariableGate>();
            graph.entry.conditionAsset = gate;
            var condition = SkillWorkbench.AddCondition(graph.RootSet, "VariableCompare");
            BindDynamic(Value(graph, condition, 0), "passive.hpRatio");
            BindDynamic(Value(graph, condition, 1), "threshold");
            condition.IntValues[0] = (int)VariableCompareHandler.logics.Less;
            var formula = Add(graph, "FormulaImpact");
            formula.calculation.flow = Load<SkillDamageFlow>("PassiveFlow.asset");
            formula.WaitTime = .07f;
            ChangeHealth(graph, null, 0);
            var delayed = graph.RootSet.Actions.Last();
            delayed.WaitTime = .09f;
            BindDynamic(Value(graph, delayed, 2), "amount");
            Dictionary<string, float> Inputs(float threshold, float amount) => new Dictionary<string, float>
            {
                ["threshold"] = threshold, ["amount"] = amount, ["flag"] = 0f, ["zero"] = 0f
            };
            ulong a = PassiveSkillRunner.Equip(owner.RuntimeId, graph, 1, runtimeVariables: Inputs(.3f, 4f));
            ulong b = PassiveSkillRunner.Equip(owner.RuntimeId, graph, 3, runtimeVariables: Inputs(.6f, 9f));
            Check(a != 0 && b != 0 && a != b, "two slots for one graph");
            void Send(float hp)
            {
                owner.GetAttributeData("chp").SetValue(HitReactionConditionAsset.MaxHp(owner) * hp);
                CombatPassiveEventBus.NotifyCustomEvent(owner, VariableEvent, 0, victim, false);
            }
            Send(.5f);
            Check(Count(a) == 0 && Count(b) == 1, "only B at half health");
            Send(.2f);
            Check(Count(a) == 1 && Count(b) == 2, "both slots at low health");
            yield return Wait(() => Near(victim.GetAttributeFloat("chp"), 956f), "separate delayed formulas and actions");
            Check(PassiveSkillRunner.Unequip(owner.RuntimeId, b) && PassiveSkillRunner.SetLevel(owner.RuntimeId, a, 3), "unequip and level update");
            Send(.5f); Send(.2f);
            Check(Count(a) == 2 && Count(b) == 2 && notices.Last().Level == 3, "A keeps override after SetLevel and B unequip");
            yield return Wait(() => Near(victim.GetAttributeFloat("chp"), 948f), "remaining slot settles with original overrides");
            PassiveSkillRunner.Unequip(owner.RuntimeId, a);
            Object.DestroyImmediate(gate);
            Object.DestroyImmediate(graph);
        }

        private static IEnumerator CheckCrossBatchStatusSynergies()
        {
            const string root = "Assets/Resources/宗师之上/逻辑资源/技能/";
            const string magma = "zszs.rongyan";
            const string poison = "zszs.poison";
            var catalog = AssetDatabase.LoadAssetAtPath<SkillCooldownCatalog>(root + "共用/技能冷却配置.asset");
            Check(catalog, "cross-batch cooldown catalog");
            var dealerActor = Actor("friendly", 260);
            var targetActor = Actor("hostile", 264);
            var dealer = dealerActor.mData;
            var target = targetActor.mData;
            void SetStats(Entity actor)
            {
                actor.GetAttributeData("hp").SetValue(100000);
                actor.GetAttributeData("chp").SetValue(100000);
                actor.GetAttributeData("atk").SetValue(100);
                actor.GetAttributeData("def").SetValue(0);
            }

            SetStats(dealer);
            SetStats(target);
            EntityComponent controlActor = null;
            var casts = new List<GameObject>();
            List<(ulong targetId, float amount)> Cast(string name, int id, int level = 1)
            {
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>($"{root}{name}/{name}.asset");
                Check(graph && graph.sourceId == id, name + " synergy graph");
                SkillCooldownService.ModifyCooldown(catalog, dealer, new SkillCooldownModifySettings
                {
                    scope = SkillCooldownModifySettings.Scope.SpecificSkill,
                    mode = SkillCooldownModifySettings.Mode.ResetCooldown,
                    targetSourceId = id
                }, 1, default);
                var go = new GameObject("Cross-batch synergy " + name);
                casts.Add(go);
                SceneManager.MoveGameObjectToScene(go, battle);
                var damage = go.AddComponent<CombatDamage>();
                damage.enabled = false;
                damage.PhysicsDetection = false;
                damage.mGraph = graph;
                damage.Init();
                damage.SetDynamicValue("skill.level", level);
                var hits = new List<(ulong targetId, float amount)>();
                var roster = controlActor
                    ? SkillCastTargets.Resolve(graph, dealer, target, new[] { controlActor.mData })
                    : SkillCastTargets.Direct(graph, dealer, target);
                Check(SkillCooldownService.TryCast(catalog, damage, roster,
                    (_, receiver, amount, _) => hits.Add((receiver.RuntimeId, amount))), "cast " + name);
                return hits;
            }

            IEnumerator ExpectHitAndHeal(string name, int id, float heal, int level = 1)
            {
                dealer.GetAttributeData("chp").SetValue(1000);
                target.GetAttributeData("chp").SetValue(target.GetAttributeFloat("hp"));
                float targetBefore = target.GetAttributeFloat("chp");
                int segments = controlActor ? 3 : 1;
                var hits = Cast(name, id, level);
                yield return Wait(() => hits.Count >= segments, $"{name} Lv.{level} synergy hits");
                yield return Seconds(.3f);
                float actualHeal = dealer.GetAttributeFloat("chp") - 1000;
                Check(hits.Count == segments && Near(actualHeal, heal),
                    $"{name} Lv.{level} expected {segments} segments and {heal} heal, got {hits.Count} and {actualHeal}");
                var primary = hits.Where(hit => hit.targetId == target.RuntimeId).Select(hit => hit.amount).ToArray();
                Check(primary.Length == (controlActor ? 2 : 1), name + " hit the selected target");
                if (controlActor)
                {
                    var control = controlActor.mData;
                    var secondary = hits.Single(hit => hit.targetId == control.RuntimeId);
                    Check(Near(primary[1], 120) && Near(targetBefore - target.GetAttributeFloat("chp"), primary[0] + 120) &&
                        Near(secondary.amount, primary[0]) && Near(100000 - control.GetAttributeFloat("chp"), secondary.amount),
                        "达摩渡世拳 adds a 120% attack damage segment only to the magma target");
                }
            }

            try
            {
                Cast("裂地神拳", 24030);
                yield return Wait(() => target.GetOverTimeEffectLayer(magma) == 1, "裂地神拳 applies magma");
                Check(new[] { "burn", "zszs.ranmu.burning", "zszs.yanghuo", "zszs.burn", "poison", poison,
                    "frost", "zszs.bleed", "zszs.slow", "zszs.canglang.slow" }
                    .All(uid => target.GetOverTimeEffectLayer(uid) == 0), "magma is the target's only abnormal status");

                yield return ExpectHitAndHeal("醉梦罗汉拳", 24040, 60);
                yield return ExpectHitAndHeal("醉梦罗汉拳", 24040, 80, level: 11);
                yield return ExpectHitAndHeal("醉梦罗汉拳", 24040, 80, level: 16);
                controlActor = Actor("hostile", 266);
                controlActor.SetPosition(new Vector3(1.4f, 0, 266), false);
                Physics.SyncTransforms();
                SetStats(controlActor.mData);
                yield return ExpectHitAndHeal("达摩渡世拳", 25040, 90);
                Object.DestroyImmediate(controlActor.gameObject);
                controlActor = null;
                yield return ExpectHitAndHeal("流风回雪扇", 26140, 120);

                target.RemoveOverTimeEffect(magma);
                yield return ExpectHitAndHeal("醉梦罗汉拳", 24040, 40, level: 11);
                Cast("青冥九针", 26130);
                yield return Wait(() => target.GetOverTimeEffectLayer(poison) == 1, "青冥九针 applies poison");
                Check(target.GetOverTimeEffectLayer("poison") == 0, "青冥九针 does not apply Demo poison");
                yield return ExpectHitAndHeal("流风回雪扇", 26140, 240);
                foreach (var tier in new[] { (level: 6, heal: 275f), (level: 21, heal: 310f), (level: 41, heal: 345f) })
                    yield return ExpectHitAndHeal("流风回雪扇", 26140, tier.heal, tier.level);

                target.RemoveOverTimeEffect(poison);
                target.AddOverTimeEffect("poison", dealer);
                foreach (var tier in new[] { (level: 1, heal: 240f), (level: 6, heal: 275f), (level: 21, heal: 310f), (level: 41, heal: 345f) })
                    yield return ExpectHitAndHeal("流风回雪扇", 26140, tier.heal, tier.level);
            }
            finally
            {
                foreach (var cast in casts) if (cast) Object.DestroyImmediate(cast);
                if (controlActor) Object.DestroyImmediate(controlActor.gameObject);
                if (dealerActor) Object.DestroyImmediate(dealerActor.gameObject);
                if (targetActor) Object.DestroyImmediate(targetActor.gameObject);
            }

            yield return Wait(() => SkillWorldEffectPlayback.ActiveNodeCount(battle) == 0 &&
                SkillSoundPlayback.ActiveNodeCount(battle) == 0, "drain cross-batch synergy presentation");
        }

        private static IEnumerator CheckTwoRedPoisonSkills()
        {
            const string root = "Assets/Resources/宗师之上/逻辑资源/";
            const string poison = "zszs.poison";
            var cooldown = AssetDatabase.LoadAssetAtPath<SkillCooldownCatalog>(root + "技能/共用/技能冷却配置.asset");
            var expiration = AssetDatabase.LoadAssetAtPath<PassiveSkillGraph>(root + "被动技能/中毒_结束结算联动.asset");
            Check(cooldown && expiration, "red poison skill fixtures");
            var actors = new[] { Actor("friendly", 220), Actor("hostile", 224), Actor("hostile", 226),
                Actor("hostile", 228), Actor("hostile", 230) };
            var caster = actors[0].mData;
            var targets = actors.Skip(1).Select(a => a.mData).ToArray();
            var casts = new List<GameObject>();
            var hits = new List<(ulong target, float amount)>();
            float Health(Entity entity) => entity.GetAttributeFloat("chp");
            foreach (var actor in actors)
            {
                actor.mData.GetAttributeData("hp").SetValue(10000);
                actor.mData.GetAttributeData("chp").SetValue(10000);
                actor.mData.GetAttributeData("atk").SetValue(100);
                actor.mData.GetAttributeData("def").SetValue(0);
            }
            actors[2].SetPosition(new Vector3(1.4f, 0, 226), false);
            actors[3].SetPosition(new Vector3(-1.4f, 0, 228), false);
            Physics.SyncTransforms();

            void Cast(string name, int id)
            {
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>($"{root}技能/{name}/{name}.asset");
                Check(graph && graph.sourceId == id, name + " graph");
                SkillCooldownService.ModifyCooldown(cooldown, caster, new SkillCooldownModifySettings {
                    scope = SkillCooldownModifySettings.Scope.SpecificSkill,
                    mode = SkillCooldownModifySettings.Mode.ResetCooldown,
                    targetSourceId = id
                }, 1, default);
                var go = new GameObject("Poison regression " + name);
                casts.Add(go);
                SceneManager.MoveGameObjectToScene(go, battle);
                var damage = go.AddComponent<CombatDamage>();
                damage.enabled = false;
                damage.PhysicsDetection = false;
                damage.mGraph = graph;
                damage.Init();
                damage.SetDynamicValue("skill.level", 1);
                var observations = hits;
                var roster = SkillCastTargets.Resolve(graph, caster, targets[0], targets.Skip(1).ToArray());
                Check(SkillCooldownService.TryCast(cooldown, damage, roster,
                    (_, target, amount, _) => observations.Add((target.RuntimeId, amount))), "cast " + name);
            }

            try
            {
                Equip(actors[0], expiration);
                Cast("青冥九针", 26130);
                yield return Wait(() => targets.Take(3).All(target => target.GetOverTimeEffectLayer(poison) == 1),
                    "青冥九针 applies poison to the selected targets");
                yield return Seconds(.85f);
                Check(hits.Count == 3 && hits.All(hit => Near(hit.amount, 585)),
                    "青冥九针 barrage settles only the first wave");
                foreach (var target in targets.Take(3))
                    Check(Near(Health(target), 9415) && target.GetOverTimeEffectLayer(poison) == 1,
                        "青冥九针 settles 585 and applies one poison layer");
                Check(Near(Health(targets[3]), 10000) && targets[3].GetOverTimeEffectLayer(poison) == 0,
                    "青冥九针 excludes the fourth target");

                caster.GetAttributeData("atk").SetValue(250);
                for (int tick = 1; tick <= 5; tick++)
                {
                    foreach (var target in targets.Take(3)) target.UpdateOverTimeEffect(1f);
                    yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(),
                        "青冥九针 poison damage settles");
                    float expected = 9415 - 40 * tick - (tick == 5 ? 160 : 0);
                    foreach (var target in targets.Take(3))
                        Check(Near(Health(target), expected) && target.GetOverTimeEffectLayer(poison) == (tick < 5 ? 1 : 0),
                            $"青冥九针 tick {tick} snapshot, expected HP {expected}, actual {Health(target)}");
                }

                caster.GetAttributeData("atk").SetValue(100);
                foreach (var target in targets) target.GetAttributeData("chp").SetValue(10000);
                hits = new List<(ulong target, float amount)>();
                Cast("碧落黄泉手", 26150);
                yield return Wait(() => targets[0].GetOverTimeEffectLayer(poison) == 1, "碧落黄泉手 clean target poison");
                yield return Seconds(.55f);
                Check(hits.Count == 1 && Near(hits[0].amount, 715) && Near(Health(targets[0]), 9285),
                    $"碧落黄泉手 clean target expected 715, actual {10000 - Health(targets[0])}, segments {hits.Count}");

                hits = new List<(ulong target, float amount)>();
                Cast("碧落黄泉手", 26150);
                yield return Wait(() => hits.Count >= 2, "碧落黄泉手 existing poison bonus");
                Check(hits.Count == 2 && Near(hits[0].amount, 715) && Near(hits[1].amount, 350) &&
                    Near(Health(targets[0]), 8220) && targets[0].GetOverTimeEffectLayer(poison) == 1,
                    $"碧落黄泉手 existing poison expected a 350 bonus and one layer, actual HP {Health(targets[0])}");
                Check(targets.Skip(1).All(target => Near(Health(target), 10000) && target.GetOverTimeEffectLayer(poison) == 0),
                    "碧落黄泉手 affects only the primary target at Lv.1");
            }
            finally
            {
                PassiveSkillRunner.ClearEquipped(caster.RuntimeId);
                foreach (var cast in casts) if (cast) Object.DestroyImmediate(cast);
                foreach (var actor in actors) if (actor) Object.DestroyImmediate(actor.gameObject);
            }
        }


        private static IEnumerator CheckFourPurpleSkills()
        {
            const string root = "Assets/Resources/宗师之上/逻辑资源/";
            const string magmaUid = "zszs.rongyan";
            const string formationUid = "zszs.tiangang";
            var catalog = AssetDatabase.LoadAssetAtPath<SkillCooldownCatalog>(root + "技能/共用/技能冷却配置.asset");
            var passive = AssetDatabase.LoadAssetAtPath<PassiveSkillGraph>(root + "被动技能/九宫八卦掌_吸血联动.asset");
            Check(catalog && passive, "four purple skill fixtures");
            var actors = new[] { Actor("friendly", 180), Actor("hostile", 184), Actor("hostile", 186),
                Actor("hostile", 188), Actor("hostile", 190) };
            var caster = actors[0].mData;
            var targets = actors.Skip(1).Select(a => a.mData).ToArray();
            var casts = new List<GameObject>();
            var hits = new List<(ulong target, float amount)>();
            float Health(Entity entity) => entity.GetAttributeFloat("chp");
            foreach (var actor in actors)
            {
                actor.mData.GetAttributeData("hp").SetValue(10000);
                actor.mData.GetAttributeData("chp").SetValue(10000);
                actor.mData.GetAttributeData("atk").SetValue(100);
                actor.mData.GetAttributeData("def").SetValue(0);
            }
            actors[2].SetPosition(new Vector3(1.4f, 0, 186), false);
            actors[3].SetPosition(new Vector3(-1.4f, 0, 188), false);
            Physics.SyncTransforms();

            void ResetHealth()
            {
                caster.GetAttributeData("chp").SetValue(1000);
                foreach (var target in targets) target.GetAttributeData("chp").SetValue(10000);
                hits = new List<(ulong target, float amount)>();
            }

            void Cast(string name, int id, int level = 1)
            {
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>($"{root}技能/{name}/{name}.asset");
                Check(graph && graph.sourceId == id, name + " graph");
                SkillCooldownService.ModifyCooldown(catalog, caster, new SkillCooldownModifySettings {
                    scope = SkillCooldownModifySettings.Scope.SpecificSkill,
                    mode = SkillCooldownModifySettings.Mode.ResetCooldown,
                    targetSourceId = id
                }, 1, default);
                var go = new GameObject("Four purple regression " + name);
                casts.Add(go);
                SceneManager.MoveGameObjectToScene(go, battle);
                var damage = go.AddComponent<CombatDamage>();
                damage.enabled = false;
                damage.PhysicsDetection = false;
                damage.mGraph = graph;
                damage.Init();
                damage.SetDynamicValue("skill.level", level);
                var observations = hits;
                var roster = SkillCastTargets.Resolve(graph, caster, targets[0], targets.Skip(1).ToArray());
                Check(SkillCooldownService.TryCast(catalog, damage, roster,
                    (_, target, amount, _) => observations.Add((target.RuntimeId, amount))), "cast " + name);
            }

            void ExpectTargets(int count, float expectedLoss, string label)
            {
                for (int i = 0; i < targets.Length; i++)
                    Check(Near(10000 - Health(targets[i]), i < count ? expectedLoss : 0),
                        $"{label} target {i} HP lost {10000 - Health(targets[i])}");
            }

            try
            {
                Equip(actors[0], passive);
                ResetHealth();
                Cast("裂地神拳", 24030);
                yield return Wait(() => targets[1].GetOverTimeEffect(magmaUid) != null, "裂地神拳 two contacts and magma");
                ExpectTargets(2, 300, "裂地神拳 impact");
                Check(Near(Health(caster), 1000), "九宫八卦掌 passive ignores other source skills");
                caster.GetAttributeData("atk").SetValue(200);
                foreach (var target in targets.Take(2)) target.UpdateOverTimeEffect(1f);
                yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "裂地神拳 first magma tick");
                ExpectTargets(2, 350, "裂地神拳 first snapshot tick");
                foreach (var target in targets.Take(2)) target.UpdateOverTimeEffect(1f);
                yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "裂地神拳 second magma tick");
                Check(targets.All(target => target.GetOverTimeEffect(magmaUid) == null), "熔岩 expires after two ticks");
                ExpectTargets(2, 400, "裂地神拳 total snapshot ticks");
                caster.GetAttributeData("atk").SetValue(100);
                foreach (var target in targets) target.RemoveOverTimeEffect(magmaUid);

                ResetHealth();
                Cast("九宫八卦掌", 24070);
                yield return Wait(() => hits.Count == 6, "九宫八卦掌 six contacts");
                ExpectTargets(3, 270, "九宫八卦掌");
                float baseHeal = Health(caster) - 1000;
                Check(Near(baseHeal, .08f * 3 * 270), $"九宫八卦掌 base heal {baseHeal}");

                ResetHealth();
                Cast("天罡北斗阵", 24050);
                yield return Wait(() => caster.GetOverTimeEffect(formationUid) != null, "天罡 Lv.1 applied");
                var marker = caster.GetOverTimeEffect(formationUid);
                Check(marker != null && Near(marker.timer, 2), "天罡 Lv.1 duration");
                yield return Wait(() => hits.Count == 3, "天罡北斗阵 three hits");
                ExpectTargets(3, 270, "天罡北斗阵");
                Check(Near(Health(caster), 1000), "formation damage does not lifesteal");
                ResetHealth();
                Cast("九宫八卦掌", 24070);
                yield return Wait(() => hits.Count == 6, "九宫八卦掌 six contacts during 天罡");
                ExpectTargets(3, 270, "九宫八卦掌 with 天罡");
                Check(Near(Health(caster) - 1000, 2 * baseHeal), "天罡 doubles actual health-loss healing");

                ResetHealth();
                Cast("天罡北斗阵", 24050, 6);
                yield return Wait(() => Near(caster.GetOverTimeEffect(formationUid)?.timer ?? 0, 3), "天罡 Lv.6 refreshed");
                marker = caster.GetOverTimeEffect(formationUid);
                Check(marker != null && Near(marker.timer, 3), "天罡 Lv.6 duration");
                yield return Wait(() => hits.Count == 3, "天罡北斗阵 Lv.6");
                ResetHealth();
                Cast("震天铁掌", 24060);
                yield return Wait(() => hits.Count == 6, "震天铁掌 two waves plus extra segments");
                ExpectTargets(2, 370, "震天铁掌");
                foreach (var target in targets.Take(2))
                    Check(hits.Where(hit => hit.target == target.RuntimeId).Select(hit => hit.amount).OrderBy(amount => amount)
                        .Zip(new[] { 70f, 150f, 150f }, Near).All(equal => equal), "震天铁掌 damage segment shares");
            }
            finally
            {
                PassiveSkillRunner.ClearEquipped(caster.RuntimeId);
                foreach (var cast in casts) if (cast) Object.DestroyImmediate(cast);
                foreach (var actor in actors) if (actor) Object.DestroyImmediate(actor.gameObject);
            }
        }


        private static IEnumerator CheckFiveProtagonistSkills()
        {
            const string root = "Assets/Resources/宗师之上/逻辑资源/";
            const string burn = "zszs.burn";
            var catalog = AssetDatabase.LoadAssetAtPath<SkillCooldownCatalog>(root + "技能/共用/技能冷却配置.asset");
            var actors = new[] { Actor("friendly", 100), Actor("hostile", 104), Actor("hostile", 106),
                Actor("hostile", 108), Actor("hostile", 110) };
            var caster = actors[0].mData;
            var targets = actors.Skip(1).Select(a => a.mData).ToArray();
            var casts = new List<GameObject>();
            var passives = new List<PassiveSkillGraph>();
            var hits = new List<(int segment, ulong target, float amount)>();
            void ConfigureRoster(float center)
            {
                foreach (var actor in actors)
                {
                    actor.mData.GetAttributeData("hp").SetValue(10000);
                    actor.mData.GetAttributeData("chp").SetValue(10000);
                    actor.mData.GetAttributeData("atk").SetValue(10);
                    actor.mData.GetAttributeData("def").SetValue(1);
                }
                actors[2].SetPosition(new Vector3(1.4f, 0, center + 6), false);
                actors[3].SetPosition(new Vector3(-1.4f, 0, center + 8), false);
                Physics.SyncTransforms();
            }
            void ReplaceRoster(float center)
            {
                foreach (var actor in actors) Object.DestroyImmediate(actor.gameObject);
                actors = new[] { Actor("friendly", center), Actor("hostile", center + 4), Actor("hostile", center + 6),
                    Actor("hostile", center + 8), Actor("hostile", center + 10) };
                caster = actors[0].mData;
                targets = actors.Skip(1).Select(a => a.mData).ToArray();
                ConfigureRoster(center);
            }
            ConfigureRoster(100);

            void ResetHealth()
            {
                caster.GetAttributeData("chp").SetValue(1000);
                foreach (var target in targets) target.GetAttributeData("chp").SetValue(10000);
                hits = new List<(int segment, ulong target, float amount)>();
            }

            void Cast(string name, int id, bool freshCooldown = false)
            {
                var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>($"{root}技能/{name}/{name}.asset");
                Check(graph && graph.sourceId == id, name + " graph");
                if (freshCooldown)
                {
                    SkillCooldownService.ModifyCooldown(catalog, caster, new SkillCooldownModifySettings {
                        scope = SkillCooldownModifySettings.Scope.SpecificSkill,
                        mode = SkillCooldownModifySettings.Mode.ResetCooldown,
                        targetSourceId = id
                    }, 1, default);
                }
                var observations = hits;
                var go = new GameObject("Cast " + name);
                casts.Add(go);
                SceneManager.MoveGameObjectToScene(go, battle);
                var damage = go.AddComponent<CombatDamage>();
                damage.enabled = false;
                damage.PhysicsDetection = false;
                damage.mGraph = graph;
                damage.Init();
                damage.SetDynamicValue("skill.level", 1);
                var roster = SkillCastTargets.Resolve(graph, caster, targets[0], targets.Skip(1).ToArray());
                Check(SkillCooldownService.TryCast(catalog, damage, roster,
                    (segment, target, amount, _) => observations.Add((segment, target.RuntimeId, amount))), "cast " + name);
            }

            float Health(Entity entity) => entity.GetAttributeFloat("chp");
            void ExpectHeal(float points, string label) => Check(Near(Health(caster), 1000 + points),
                $"{label} heal {points}, actual {Health(caster) - 1000}");

            ulong EquipWindow(string name)
            {
                var path = "Assets/Resources/宗师之上/逻辑资源/被动技能/" + name + "_灼烧联动.asset";
                Check(GameSkillPaths.FindPassives("t:PassiveSkillGraph").Any(g => AssetDatabase.GUIDToAssetPath(g) == path), name + " indexed in passiveSkillFolder");
                var asset = AssetDatabase.LoadAssetAtPath<PassiveSkillGraph>(path);
                Check(asset && Near(asset.entry.procChance, .5f) && Near(asset.entry.cooldownSeconds, .5f), name + " passive settings");
                var copy = Object.Instantiate(asset);
                passives.Add(copy);
                copy.entry.procChance = 1;
                return Equip(actors[0], copy);
            }

            try
            {
                ResetHealth();
                targets[0].AddOverTimeEffect("zszs.yanghuo", caster);
                targets[1].AddOverTimeEffect(burn, caster);
                Cast("醉梦罗汉拳", 24040);
                yield return Wait(() => hits.Count >= 3, "醉梦罗汉拳 three contacts");
                ExpectHeal(12, "醉梦罗汉拳");
                Check(hits.Select(h => h.target).SequenceEqual(targets.Take(3).Select(t => t.RuntimeId)) &&
                    targets.Take(3).All(t => Health(t) < 10000) && Near(Health(targets[3]), 10000), "醉梦罗汉拳 ordered roster");
                targets[1].RemoveOverTimeEffect(burn);

                ResetHealth();
                Cast("达摩渡世拳", 25040);
                yield return Wait(() => hits.Count >= 3, "达摩渡世拳 two main contacts and bonus");
                yield return new WaitForSeconds(.3f);
                ExpectHeal(9, "达摩渡世拳");
                Check(hits.Count == 3 && Near(Health(targets[0]), 9956 - 11) &&
                    Near(Health(targets[1]), 9956) && Near(Health(targets[2]), 10000), $"达摩渡世拳 damage/no cosmetic duplicate ({hits.Count}, {Health(targets[0])}, {Health(targets[1])}, {Health(targets[2])})");
                targets[0].RemoveOverTimeEffect("zszs.yanghuo");

                ResetHealth();
                var nanming = EquipWindow("南明离火棍");
                Cast("南明离火棍", 25020);
                yield return Wait(() => hits.Count >= 3, "南明离火棍 three damage segments");
                var marker = caster.GetOverTimeEffect("zszs.nanming.window");
                Check(hits.Count == 3 && hits.All(h => h.target == targets[0].RuntimeId)
                    && marker != null && Near(marker.timer, 4) && targets[0].GetOverTimeEffect(burn) == null,
                    "南明离火棍 four-second window without self-proc");
                Cast("流风回雪扇", 26140);
                Check(targets[0].GetOverTimeEffect(burn) == null, "南明离火 excludes 逍遥");
                Cast("醉梦罗汉拳", 24040, true);
                yield return Wait(() => targets[0].GetOverTimeEffect(burn) != null, "南明离火 proc");
                var status = targets[0].GetOverTimeEffect(burn);
                Check(status.IndependentLayerCount == 1 && Near(status.timer, 2) &&
                    status.TryGetLayerVariable(0, "burnRatio", out var nanmingRatio) && Near(nanmingRatio, .6f) &&
                    Near(targets[0].GetAttributeFloat("atk"), 10), "南明离火 burn variables and attack");
                Cast("醉梦罗汉拳", 24040, true);
                Check(status.IndependentLayerCount == 1, "南明离火 0.5s proc cooldown");
                yield return new WaitForSeconds(2.6f);
                float before = Health(targets[0]);
                targets[0].UpdateOverTimeEffect(1);
                yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "南明离火 burn tick");
                Check(Near(Health(targets[0]), before - 5), "南明离火 60% snapshot tick");
                targets[0].UpdateOverTimeEffect(1);
                yield return Wait(() => targets[0].GetOverTimeEffect(burn) == null &&
                    !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "南明离火 burn expires");
                Check(Near(Health(targets[0]), before - 10), "南明离火 second snapshot tick");
                caster.UpdateOverTimeEffect(4);
                Check(caster.GetOverTimeEffect("zszs.nanming.window") == null, "南明离火 window expired");
                hits.Clear();
                Cast("醉梦罗汉拳", 24040, true);
                Check(targets[0].GetOverTimeEffect(burn) == null, "南明离火 no proc after expiry");
                Check(PassiveSkillRunner.Unequip(caster.RuntimeId, nanming), "unequip 南明离火棍");
                yield return null;
                ReplaceRoster(130);

                ResetHealth();
                var wuxiang = EquipWindow("无相劫指");
                Cast("无相劫指", 26010);
                yield return Wait(() => hits.Count >= 2, "无相劫指 dual-target hit");
                Check(hits.Count == 2 && Near(caster.GetOverTimeEffect("zszs.wuxiang.window")?.timer ?? 0f, 4f)
                    && targets[0].GetOverTimeEffect(burn) == null, "无相劫指 four-second window without self-proc");
                Cast("流风回雪扇", 26140, true);
                yield return Wait(() => targets[0].GetOverTimeEffect(burn) != null, "无相劫指 accepts 逍遥");
                status = targets[0].GetOverTimeEffect(burn);
                Check(status.IndependentLayerCount == 1 && Near(status.timer, 2) &&
                    status.TryGetLayerVariable(0, "burnRatio", out var wuxiangRatio) && Near(wuxiangRatio, .9f),
                    "无相劫指 90% burn variables");
                yield return new WaitForSeconds(2.6f);
                before = Health(targets[0]);
                targets[0].UpdateOverTimeEffect(1);
                yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "无相劫指 burn tick");
                Check(Near(Health(targets[0]), before - 8), "无相劫指 90% snapshot tick");
                targets[0].UpdateOverTimeEffect(1);
                yield return Wait(() => targets[0].GetOverTimeEffect(burn) == null &&
                    !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "无相劫指 burn expires");
                Check(Near(Health(targets[0]), before - 16), "无相劫指 second snapshot tick");
                Check(PassiveSkillRunner.Unequip(caster.RuntimeId, wuxiang), "unequip 无相劫指");

                ReplaceRoster(160);
                foreach (var scenario in new[] { (uid: "", hp: 0f), (uid: "zszs.bleed", hp: 12f), (uid: "poison", hp: 24f) })
                {
                    ResetHealth();
                    if (scenario.uid.Length > 0) targets[0].AddOverTimeEffect(scenario.uid, caster);
                    Cast("流风回雪扇", 26140, true);
                    yield return Wait(() => hits.Count >= 2, "流风回雪扇 two direct contacts " + scenario.uid);
                    Check(hits.Count == 2 && Near(Health(targets[0]), 9936) && Near(Health(targets[1]), 9936), $"流风回雪扇 direct damage {scenario.uid}: {hits.Count} hits, HP {Health(targets[0])}/{Health(targets[1])}, amounts {string.Join(",", hits.Select(h => h.amount))}");
                    ExpectHeal(scenario.hp, "流风回雪扇 " + scenario.uid);
                    if (scenario.uid.Length > 0) targets[0].RemoveOverTimeEffect(scenario.uid);
                }
            }
            finally
            {
                PassiveSkillRunner.ClearEquipped(caster.RuntimeId);
                foreach (var cast in casts) if (cast) Object.Destroy(cast);
                foreach (var actor in actors) if (actor) Object.Destroy(actor.gameObject);
                foreach (var passive in passives) if (passive) Object.Destroy(passive);
            }
            yield return null;
            yield return Wait(() => SkillWorldEffectPlayback.ActiveNodeCount(battle) == 0 &&
                SkillSoundPlayback.ActiveNodeCount(battle) == 0 &&
                !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "drain five skills presentation and ticks");
        }

        private static IEnumerator CheckTwoPurpleSwordSkills()
        {
            const string root = "Assets/Resources/宗师之上/逻辑资源/";
            const string slowUid = "zszs.canglang.slow";
            var catalog = AssetDatabase.LoadAssetAtPath<SkillCooldownCatalog>(root + "技能/共用/技能冷却配置.asset");
            var canglang = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(root + "技能/沧浪剑法/沧浪剑法.asset");
            var huanying = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(root + "技能/幻影剑诀/幻影剑诀.asset");
            var taiji = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(root + "技能/太极剑法/太极剑法.asset");
            var kuangfeng = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(root + "技能/狂风快剑/狂风快剑.asset");
            var xuantie = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(root + "技能/玄铁剑法/玄铁剑法.asset");
            var zuimeng = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(root + "技能/醉梦罗汉拳/醉梦罗汉拳.asset");
            Check(catalog && canglang && huanying && taiji && kuangfeng && xuantie && zuimeng, "purple sword regression fixtures");

            var actors = new[] { Actor("friendly", 300), Actor("hostile", 304), Actor("hostile", 306),
                Actor("hostile", 308), Actor("hostile", 310) };
            var caster = actors[0].mData;
            var targets = actors.Skip(1).Select(a => a.mData).ToArray();
            var casts = new List<GameObject>();
            var hits = new List<(ulong target, float amount)>();
            float Health(Entity entity) => entity.GetAttributeFloat("chp");
            float Speed(Entity entity) => entity.GetAttributeFloat("speed");

            foreach (var actor in actors)
            {
                actor.mData.GetAttributeData("hp").SetValue(100000);
                actor.mData.GetAttributeData("chp").SetValue(100000);
                actor.mData.GetAttributeData("atk").SetValue(100);
                actor.mData.GetAttributeData("def").SetValue(0);
                actor.mData.GetAttributeData("speed").SetValue(100);
            }
            actors[2].SetPosition(new Vector3(1.4f, 0, 306), false);
            actors[3].SetPosition(new Vector3(-1.4f, 0, 308), false);
            Physics.SyncTransforms();

            void ResetTargets()
            {
                caster.GetAttributeData("chp").SetValue(1000);
                foreach (var target in targets)
                {
                    target.RemoveOverTimeEffect(slowUid);
                    target.GetAttributeData("chp").SetValue(100000);
                }
                hits = new List<(ulong target, float amount)>();
            }

            void SetCooldown(int sourceId, float seconds)
            {
                SkillCooldownService.ModifyCooldown(catalog, caster, new SkillCooldownModifySettings
                {
                    scope = SkillCooldownModifySettings.Scope.SpecificSkill,
                    mode = SkillCooldownModifySettings.Mode.ResetCooldown,
                    targetSourceId = sourceId
                }, 1, default);
                if (seconds > 0f)
                {
                    SkillCooldownService.ModifyCooldown(catalog, caster, new SkillCooldownModifySettings
                    {
                        scope = SkillCooldownModifySettings.Scope.SpecificSkill,
                        mode = SkillCooldownModifySettings.Mode.ExtendFlatSeconds,
                        targetSourceId = sourceId
                    }, seconds, default);
                }
            }

            void CastGraph(OriginalSkillGraph graph, int level)
            {
                SetCooldown(graph.sourceId, 0f);
                var go = new GameObject($"SwordCast_{graph.name}_Lv{level}");
                casts.Add(go);
                SceneManager.MoveGameObjectToScene(go, battle);
                var damage = go.AddComponent<CombatDamage>();
                damage.enabled = false;
                damage.PhysicsDetection = false;
                damage.mGraph = graph;
                damage.Init();
                damage.SetDynamicValue("skill.level", level);
                var observations = hits;
                var roster = SkillCastTargets.Resolve(graph, caster, targets[0], targets.Skip(1).ToArray());
                Check(SkillCooldownService.TryCast(catalog, damage, roster,
                    (_, target, amount, _) => observations.Add((target.RuntimeId, amount))), $"cast {graph.name} Lv.{level}");
            }

            try
            {
                var dummyTransient = new AnimationClip { name = "dummy_transient_preview" };
                try
                {
                    foreach (var graph in new[] { canglang, huanying })
                    {
                        var trial = Object.Instantiate(graph);
                        trial.hideFlags = HideFlags.DontSave;
                        try
                        {
                            foreach (var action in trial.RootSet.Actions)
                                if (SkillMotion.UsesBinding(action))
                                {
                                    action.motion ??= SkillMotion.For(action, trial);
                                    action.motion.transientClip = dummyTransient;
                                }
                            var launches = trial.RootSet.Actions.Where(SkillProjectile.IsLaunch).ToArray();
                            Check(launches.Length == 2, graph.name + " two projectile launches");
                            foreach (var launch in launches)
                                Check(launch.socketBake?.enabled == true && launch.socketBake.tracks?.Length > 0 &&
                                      launch.socketBake.sourceHash == SkillWorkbench.SocketStamp(trial, launch),
                                      graph.name + " transientClip preview preserves valid socket stamp");
                        }
                        finally
                        {
                            Object.Destroy(trial);
                        }
                    }
                }
                finally
                {
                    Object.Destroy(dummyTransient);
                }

                foreach (var tier in new[] {
                    (level: 1, loss: 270f, speed: 85f, minTimer: 3.1f, maxTimer: 4.01f),
                    (level: 6, loss: 2083.5f, speed: 80f, minTimer: 3.1f, maxTimer: 4.01f),
                    (level: 11, loss: 3897f, speed: 80f, minTimer: 4.1f, maxTimer: 5.01f),
                    (level: 16, loss: 5724f, speed: 75f, minTimer: 4.1f, maxTimer: 5.01f)
                })
                {
                    ResetTargets();
                    CastGraph(canglang, tier.level);
                    yield return Wait(() => hits.Count == 6, $"沧浪剑法 Lv.{tier.level} six contacts");
                    for (int i = 0; i < 3; i++)
                    {
                        var slow = targets[i].GetOverTimeEffect(slowUid);
                        Check(Near(100000f - Health(targets[i]), tier.loss) &&
                              slow != null && slow.timer >= tier.minTimer && slow.timer <= tier.maxTimer &&
                              Near(Speed(targets[i]), tier.speed),
                              $"沧浪剑法 Lv.{tier.level} target {i} loss={100000f - Health(targets[i])}, speed={Speed(targets[i])}, timer={slow?.timer}");
                    }
                    Check(Near(Health(targets[3]), 100000f) && targets[3].GetOverTimeEffect(slowUid) == null && Near(Speed(targets[3]), 100f),
                        $"沧浪剑法 Lv.{tier.level} excludes 4th target");
                }

                foreach (var target in targets.Take(3)) target.UpdateOverTimeEffect(5f);
                Check(targets.Take(3).All(t => t.GetOverTimeEffect(slowUid) == null && Near(Speed(t), 100f)),
                    "沧浪减速 Lv.16 expires at 5s and restores speed to 100");

                foreach (var tier in new[] {
                    (level: 1, loss: 300f, taijiLeft: 8f, kuangfengLeft: 8f, xuantieLeft: 8f, canglangLeft: 8f),
                    (level: 6, loss: 2315f, taijiLeft: 8f, kuangfengLeft: 7f, xuantieLeft: 8f, canglangLeft: 8f),
                    (level: 11, loss: 4330f, taijiLeft: 8f, kuangfengLeft: 7f, xuantieLeft: 7f, canglangLeft: 8f),
                    (level: 16, loss: 6360f, taijiLeft: 8f, kuangfengLeft: 7f, xuantieLeft: 7f, canglangLeft: 7f)
                })
                {
                    ResetTargets();
                    foreach (int id in new[] { 24040, 24080, 24090, 24100, 24110 }) SetCooldown(id, 9f);
                    float castTime = Time.time;
                    CastGraph(huanying, tier.level);
                    yield return null;
                    float dt = Time.time - castTime;

                    Check(Mathf.Abs(SkillCooldownService.Remaining(catalog, caster, huanying) - (9f - dt)) < .08f &&
                          Mathf.Abs(SkillCooldownService.Remaining(catalog, caster, zuimeng) - (9f - dt)) < .08f &&
                          Mathf.Abs(SkillCooldownService.Remaining(catalog, caster, taiji) - (tier.taijiLeft - dt)) < .08f &&
                          Mathf.Abs(SkillCooldownService.Remaining(catalog, caster, kuangfeng) - (tier.kuangfengLeft - dt)) < .08f &&
                          Mathf.Abs(SkillCooldownService.Remaining(catalog, caster, xuantie) - (tier.xuantieLeft - dt)) < .08f &&
                          Mathf.Abs(SkillCooldownService.Remaining(catalog, caster, canglang) - (tier.canglangLeft - dt)) < .08f,
                          $"幻影剑诀 Lv.{tier.level} cooldown reductions");

                    yield return Wait(() => hits.Count == 4, $"幻影剑诀 Lv.{tier.level} four contacts");
                    Check(Near(100000f - Health(targets[0]), tier.loss) &&
                          Near(100000f - Health(targets[1]), tier.loss) &&
                          Near(Health(targets[2]), 100000f) && Near(Health(targets[3]), 100000f),
                          $"幻影剑诀 Lv.{tier.level} dual-target damage");
                }
            }
            finally
            {
                foreach (var cast in casts) if (cast) Object.Destroy(cast);
                foreach (var actor in actors) if (actor) Object.Destroy(actor.gameObject);
            }

            yield return null;
            yield return Wait(() =>
                SkillWorldEffectPlayback.ActiveNodeCount(battle) == 0 &&
                SkillSoundPlayback.ActiveNodeCount(battle) == 0 &&
                !Object.FindObjectsOfType<SkillOwnedPrefabSlot>(true).Any(s => s && !s.IsDisposed && s.gameObject.name != "原作怪物模型") &&
                !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(),
                "drain purple sword world VFX, trail slots and sounds");
        }

        private static IEnumerator CheckYiyangzhiAndYanghuo()
        {
            const string skillPath = "Assets/Resources/宗师之上/逻辑资源/技能/一阳指/一阳指.asset";
            const string yanghuoUid = "zszs.yanghuo";
            var yiyangzhi = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(skillPath);
            var yanghuoDef = GameManager.GetOverTimeEffect(yanghuoUid);
            Check(yiyangzhi && yiyangzhi.castTargetLimit == 1 && yiyangzhi.sourceId == 25010, "一阳指 asset metadata");
            Check(yanghuoDef != null && yanghuoDef.UsesIndependentLayers && yanghuoDef.durationVariableUid == "duration",
                "阳火 independent layer config");

            var caster1 = Actor("friendly", 50f);
            var caster2 = Actor("friendly", 48f);
            var foeA = Actor("hostile", 54f);
            var foeB = Actor("hostile", 55.5f);
            foeA.SetPosition(new Vector3(-1f, 0f, 54f), false);
            foeB.SetPosition(new Vector3(1.2f, 0f, 55.5f), false);
            Physics.SyncTransforms();

            caster1.mData.GetAttributeData("atk").SetValue(10f);
            caster2.mData.GetAttributeData("atk").SetValue(20f);
            foreach (var foe in new[] { foeA, foeB })
            {
                foe.mData.GetAttributeData("hp").SetValue(100000f);
                foe.mData.GetAttributeData("chp").SetValue(100000f);
                foe.mData.GetAttributeData("atk").SetValue(100f);
                foe.mData.GetAttributeData("def").SetValue(1f);
            }

            CombatDamage CastYiyangzhi(EntityComponent caster, int level, EntityComponent primary, params Entity[] extra)
            {
                var go = new GameObject($"CastYiyangzhi_Lv{level}");
                SceneManager.MoveGameObjectToScene(go, battle);
                var dmg = go.AddComponent<CombatDamage>();
                dmg.enabled = false;
                dmg.PhysicsDetection = false;
                dmg.mGraph = yiyangzhi;
                dmg.Init();
                dmg.SetDynamicValue("skill.level", level);
                var targets = extra != null && extra.Length > 0
                    ? SkillCastTargets.Resolve(yiyangzhi, caster.mData, primary.mData, extra)
                    : SkillCastTargets.Direct(yiyangzhi, caster.mData, primary.mData);
                Check(dmg.TryCastSkill(targets), $"cast 一阳指 Lv.{level}");
                return dmg;
            }

            CombatDamage cast1 = null, cast2 = null;
            try
            {
                // Cast 1: Lv.1 (25010, ratio=4.5, flat=0 -> 10*4.5 - 1 = 44; Tier 101: burnRatio=1.2, attackRatio=0.90, duration=2s)
                // Cast entry locks 1 primary target (foeA); on 1st hit, target-centered 5m rule bounces to foeB (2.66m away).
                var resolvedCast1 = SkillCastTargets.Resolve(yiyangzhi, caster1.mData, foeA.mData, new[] { foeB.mData });
                Check(resolvedCast1.Ordered.Count == 1 && resolvedCast1.Primary == foeA.mData && resolvedCast1.PrimaryDistance > 0f,
                    "一阳指 cast entry selects exactly 1 target and records PrimaryDistance");
                cast1 = CastYiyangzhi(caster1, 1, foeA);
                yield return Wait(() =>
                    foeA.mData.GetOverTimeEffect(yanghuoUid) != null &&
                    foeB.mData.GetOverTimeEffect(yanghuoUid) != null,
                    "一阳指 Lv.1 continuous projectile hits foeA and bounces within 5m to foeB");

                var stateA = foeA.mData.GetOverTimeEffect(yanghuoUid);
                var stateB = foeB.mData.GetOverTimeEffect(yanghuoUid);
                Check(enemy.mData.GetOverTimeEffect(yanghuoUid) == null, "3rd scene enemy beyond 5m / 1-bounce cap excluded");
                Check(Near(foeA.mData.GetAttributeFloat("chp"), 99956f) && Near(foeB.mData.GetAttributeFloat("chp"), 99956f),
                    $"一阳指 Lv.1 dual-target direct damage (A={foeA.mData.GetAttributeFloat("chp")}, B={foeB.mData.GetAttributeFloat("chp")})");
                Check(stateA.IndependentLayerCount == 1 && stateB.IndependentLayerCount == 1 && Near(stateA.timer, 2f),
                    "一阳指 Lv.1 applies 2s Tier-101 阳火 to both targets");
                Check(Near(foeA.mData.GetAttributeFloat("atk"), 90f) && Near(foeB.mData.GetAttributeFloat("atk"), 90f),
                    "Tier-101 阳火 reduces target atk by 10%");

                // Move foeB beyond 5m from foeA (7.33m) -> Cast 2 hits foeA ONLY and does NOT bounce to foeB!
                foeB.SetPosition(new Vector3(1.2f, 0f, 61f), false);
                Physics.SyncTransforms();

                // Cast 2: Lv.26 (25015, ratio=5.625, flat=40000 -> 20*5.625 + 40000 - 1 = 40111.5; Tier 120: burnRatio=1.5, attackRatio=0.85, duration=3s)
                cast2 = CastYiyangzhi(caster2, 26, foeA);
                yield return Wait(() => stateA.IndependentLayerCount == 2,
                    "一阳指 Lv.26 adds second independent 阳火 layer onto foeA");

                Check(Near(foeA.mData.GetAttributeFloat("chp"), 59844.5f) && Near(foeB.mData.GetAttributeFloat("chp"), 99956f),
                    $"一阳指 Lv.26 single-target direct damage on foeA ({foeA.mData.GetAttributeFloat("chp")})");
                Check(Near(stateA.timer, 3f) && Near(foeA.mData.GetAttributeFloat("atk"), 76.5f),
                    $"stacked Tier-101 + Tier-120 atk modifier (100 * 0.90 * 0.85 = 76.5, got {foeA.mData.GetAttributeFloat("atk")})");

                // Retire caster1 and mutate caster2 live atk to prove both layers settle from cast-time snapshots
                ulong retiredCaster1 = caster1.mData.RuntimeId;
                Object.DestroyImmediate(caster1.gameObject);
                caster1 = null;
                Check(GameManager.GetEntityByRuntimeId(retiredCaster1) == null, "caster1 retired before burn ticks");
                caster2.mData.GetAttributeData("atk").SetValue(999f);

                // Tick 1 (+1s): Layer0=(10*1.2 - 1)=11, Layer1=(20*1.5 - 1)=29 => total 40 -> 59844.5 - 40 = 59804.5
                foeA.mData.UpdateOverTimeEffect(1f);
                yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "阳火 tick 1 settles");
                Check(Near(foeA.mData.GetAttributeFloat("chp"), 59804.5f),
                    $"阳火 tick 1 snapshot burn 11+29=40 (chp={foeA.mData.GetAttributeFloat("chp")})");

                // Tick 2 (+1s -> 2s): settles 11+29=40 -> 59764.5, and Tier-101 (2s) expires leaving Tier-120 (atk=85, 1s left)
                foeA.mData.UpdateOverTimeEffect(1f);
                yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "阳火 tick 2 settles");
                Check(Near(foeA.mData.GetAttributeFloat("chp"), 59764.5f) && stateA.layer == 1 && Near(stateA.timer, 1f) &&
                      Near(foeA.mData.GetAttributeFloat("atk"), 85f),
                    $"阳火 2s layer expires independently (chp={foeA.mData.GetAttributeFloat("chp")}, layer={stateA.layer}, atk={foeA.mData.GetAttributeFloat("atk")})");

                // Tick 3 (+1s -> 3s): remaining Tier-120 settles 29 -> 59735.5 and expires (atk restored to 100)
                foeA.mData.UpdateOverTimeEffect(1f);
                yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "阳火 tick 3 settles");
                Check(Near(foeA.mData.GetAttributeFloat("chp"), 59735.5f) &&
                      foeA.mData.GetOverTimeEffect(yanghuoUid) == null &&
                      Near(foeA.mData.GetAttributeFloat("atk"), 100f),
                    $"阳火 3s layer expires and restores atk=100 (chp={foeA.mData.GetAttributeFloat("chp")}, atk={foeA.mData.GetAttributeFloat("atk")})");

                foeB.mData.RemoveOverTimeEffect(yanghuoUid);
            }
            finally
            {
                foreach (var obj in new GameObject[] {
                    cast1 ? cast1.gameObject : null,
                    cast2 ? cast2.gameObject : null,
                    caster1 ? caster1.gameObject : null,
                    caster2 ? caster2.gameObject : null,
                    foeA ? foeA.gameObject : null,
                    foeB ? foeB.gameObject : null
                })
                {
                    if (obj) Object.Destroy(obj);
                }
            }

            yield return null;
            yield return null;
            yield return Wait(() =>
                SkillWorldEffectPlayback.ActiveNodeCount(battle) == 0 &&
                SkillSoundPlayback.ActiveNodeCount(battle) == 0 &&
                !Object.FindObjectsOfType<SkillOwnedPrefabSlot>(true).Any(s => s && !s.IsDisposed && s.gameObject.name != "原作怪物模型") &&
                !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(),
                "drain 一阳指 world VFX, trail slots and sounds");
        }
    }
}
