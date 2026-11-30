using System;
using System.Linq;
using System.Threading.Tasks;
using SoftKitty;
using SoftKitty.MasterCombatCore;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class RecipientRuleRegression
{
    private const string Pending = "RecipientRuleRegression.Pending";

    public static void Run()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetBool(Pending, true);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    private static void Install() => EditorApplication.playModeStateChanged += state =>
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Pending, false)) return;
        SessionState.EraseBool(Pending);
        Verify();
    };

    private static void Require(bool value, string why)
    {
        if (!value) throw new InvalidOperationException(why);
    }

    private static EntityComponent Actor(string uid, Vector3 position, string stableId)
    {
        var go = new GameObject(stableId);
        go.SetActive(false);
        go.transform.position = position;
        var actor = go.AddComponent<EntityComponent>();
        actor.uid = uid;
        go.AddComponent<BoxCollider>().center = Vector3.up;
        go.AddComponent<DamageReciever>();
        go.SetActive(true);
        actor.mData.CombatInstanceId = stableId;
        return actor;
    }

    private static async void Verify()
    {
        string path = null;
        try
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-recipientTemplate");
            Require(index >= 0 && index + 1 < args.Length, "Pass a skill with a projectile and a direct settlement as -recipientTemplate.");
            var template = AssetDatabase.LoadAssetAtPath<GraphObject>(args[index + 1]);
            var skill = ScriptableObject.CreateInstance<GraphObject>();
            var root = skill.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            var shot = SkillWorkbench.AddConfiguredAction(root, "Projectile", 0, .1f);
            shot.projectileSnap = template.RootSet.Actions.First(a => a.projectileSnap).projectileSnap;
            var damage = SkillWorkbench.AddConfiguredAction(root, "FormulaImpact", 0, 0, shot);
            damage.calculation = template.RootSet.Actions.First(a => a.ClassName == "FormulaImpact").calculation;
            var selector = SkillWorkbench.EnableRecipientRule(root, damage, 2);
            selector.selectionRules.maxTargets = 2;
            Require(shot.outputPort[0].uid.Contains(selector.Uid + "#0"), "Projectile contact lost its rule.");
            path = AssetDatabase.GenerateUniqueAssetPath("Assets/Tests/Editor/RecipientRuleTrial.asset");
            AssetDatabase.CreateAsset(skill, path);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            skill = AssetDatabase.LoadAssetAtPath<GraphObject>(path);
            root = skill.RootSet;
            damage = root.Actions.Single(a => a.ClassName == "FormulaImpact");
            selector = root.Actions.Single(a => a.ClassName == "SelectTarget");
            Require(selector.EffectiveSelection.Limit == 2 && damage.inputPort[0].uid.Contains(selector.Uid + "#0"), "Rule changed on reload.");
            var caster = Actor(GameSkillPaths.Current.friendlyUid, Vector3.zero, "caster");
            GameManager.GetEntity(GameSkillPaths.Current.enemyUid).MultipleInstances = true;
            var a = Actor(GameSkillPaths.Current.enemyUid, Vector3.forward * 6, "A");
            var b = Actor(GameSkillPaths.Current.enemyUid, new Vector3(-5, 0, 9), "B");
            var c = Actor(GameSkillPaths.Current.enemyUid, new Vector3(5, 0, 9), "C");
            await Task.Yield();
            Require(a.mData != b.mData && b.mData != c.mData, "Test targets must have independent entity data.");
            foreach (var actor in new[] { caster, a, b, c })
            {
                actor.mData.SetAttributeValue("hp", 500);
                actor.mData.SetAttributeValue("chp", 500);
                actor.mData.SetAttributeValue("def", 0);
            }
            caster.mData.SetAttributeValue("atk", 31);
            a.mData.SetAttributeValue("atk", 73);
            SkillWorkbench.BindEntityRole(root, damage, 1, EntityType.Target);
            skill.InvalidateCompiledGraph();
            var trace = new SkillCastTrace();
            var emitter = new GameObject("Recipient rule caster").AddComponent<CombatDamage>();
            emitter.mGraph = skill;
            Require(emitter.TryCastSkill(caster.mData, a.mData, null, new[] { b.mData, c.mData }, trace), "Could not cast.");
            double deadline = EditorApplication.timeSinceStartup + 12;
            while (trace.Marks.Count(m => m.kind == SkillCastTrace.Event.HealthLoss) < 2 && EditorApplication.timeSinceStartup < deadline)
                await Task.Yield();
            string marks = string.Join(", ", trace.Marks.Select(m => $"{m.kind}:{m.target}:{m.loss}"));
            Debug.Log("RECIPIENT_RULE_TRACE " + marks);
            Require(trace.Marks.Count(m => m.kind == SkillCastTrace.Event.Contact) == 1 &&
                trace.Marks.Single(m => m.kind == SkillCastTrace.Event.Contact).target == "A", "Expected one physical contact on A.");
            Require(a.mData.GetAttributeFloat("chp") == 500 && caster.mData.GetAttributeFloat("chp") == 500 &&
                b.mData.GetAttributeFloat("chp") < 500 && c.mData.GetAttributeFloat("chp") < 500, "Expected damage exclusively on B and C: " + marks);
            SkillWorkbench.DisableRecipientRule(root, damage, selector);
            SkillWorkbench.BindEntityRole(root, damage, 2, EntityType.Target);
            Require(!root.Actions.Contains(selector) && damage.selectionRules.Limit == 2 &&
                damage.inputPort[0].uid.Contains(shot.Uid + "#0"), "Direct binding did not restore original contact or saved rule.");
            SkillWorkbench.BindEntityRole(root, damage, 1, EntityType.Dealer);
            skill.InvalidateCompiledGraph();
            emitter = new GameObject("Direct recipient caster").AddComponent<CombatDamage>();
            emitter.mGraph = skill;
            var direct = new SkillCastTrace();
            Require(emitter.TryCastSkill(caster.mData, a.mData, null, null, direct), "Could not cast after restoring direct target.");
            deadline = EditorApplication.timeSinceStartup + 12;
            while (!direct.Marks.Any(m => m.kind == SkillCastTrace.Event.HealthLoss) && EditorApplication.timeSinceStartup < deadline)
                await Task.Yield();
            var loss = direct.Marks.Single(m => m.kind == SkillCastTrace.Event.HealthLoss);
            Require(loss.target == "A" && trace.Marks.First(m => m.kind == SkillCastTrace.Event.HealthLoss).loss > loss.loss,
                "Direct binding or damage-source attack was ignored.");
            Debug.Log($"RECIPIENT_RULE_PASS direct={loss.target}:{loss.loss}");
            AssetDatabase.DeleteAsset(path);
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            if (path != null) AssetDatabase.DeleteAsset(path);
            Debug.LogException(ex);
            EditorApplication.Exit(1);
        }
    }
}
