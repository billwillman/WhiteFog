using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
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
                uid = VariableBuff, name = "Independent burn test", DesignGraph = periodic, layered = true,
                maxLayer = 2, stackingMode = BuffStackingMode.IndependentInstances, duration = 2f,
                durationVariableUid = "duration",
                DeclaredVariables = { Def("burnRatio", 1.2f), Def("attackRatio", .9f), Def("duration", 2f) },
                attributeModifiers = { new BuffAttributeModifier { attributeUid = "atk", variableUid = "attackRatio" } }
            });
            db.overTimeEffects.Add(new OverTimeEffect
            {
                uid = SyncBuff, name = "Synchronous tick test", DesignGraph = sync, duration = 4f,
                DeclaredVariables = { Def("amount", 12f) }
            });
            db.GetId(VariableBuff);
            db.GetId(SyncBuff);
            EditorUtility.SetDirty(db);
            AssetDatabase.SaveAssets();
        }

        private static IEnumerator VariableRuntimeChecks()
        {
            battle = SceneManager.GetActiveScene();
            GameManager.OverTimeEffectData.OverTimeEffectInterval = 100f;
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
            CheckBuffRefreshAndMutation(target);
            CheckLegacyBuffs(target, ally.mData);
            yield return CheckPassiveVariableSlots();
            yield return Wait(() => !Object.FindObjectsOfType<OverTimeEffectTickHost>().Any(), "retire tick hosts");
            foreach (var file in new[] { "Periodic.asset", "BurnFlow.asset", "PassiveFlow.asset" })
                Check((AssetCacheManager.Instance.FindOrgObjCache(Load<ScriptableObject>(file))?.RefCount ?? 0) == 0, "leaked " + file);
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
            if (db.overTimeEffects.RemoveAll(effect => effect.uid == VariableBuff || effect.uid == SyncBuff) == 0) return;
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
    }
}
