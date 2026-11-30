using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static class ABTreePresentationReview
    {
        static readonly List<string> checks = new List<string>();
        static void Check(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); checks.Add("PASS\t" + message); }
        public static void Run()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (!Path.GetFileName(project).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            try
            {
                var plan = new BuildPlan();
                var group = new PlannedBundle { name = "abg_group.assets", label = "group:Antarctica" };
                for (int i = 0; i < 6; i++) { string asset = "Assets/Antarctica/part" + i + ".asset"; group.assets.Add(asset); plan.explicitAssets.Add(asset); }
                var a = new PlannedBundle { name = "abg_wind_a.assets", label = "asset:long/internal/path" };
                a.assets.Add("Assets/Resources/BigWorld/NativeRanges/Arctic/2849f9f4ced963579d696e49a6b8c018/Wind_3_8.prefab");
                var b = new PlannedBundle { name = "abg_wind_b.assets", label = "asset:other/internal/path" };
                b.assets.Add("Assets/Resources/BigWorld/NativeRanges/SouthAfrica/2849f9f4ced963579d696e49a6b8c018/Wind_3_8.prefab");
                var material = new PlannedBundle { name = "abg_shared.assets", label = "asset:assets/shared/wind.mat" }; material.assets.Add("Assets/Shared/Wind.mat");
                group.dependencies.Add(a.name); group.dependencies.Add(b.name); a.dependencies.Add(material.name); b.dependencies.Add(material.name);
                plan.bundles.AddRange(new[] { group, a, b, material });
                string original = string.Join("|", plan.bundles.Select(p => p.name + ";" + p.label + ";" + string.Join(",", p.assets)));
                Check(ABBundleDisplay.Title(group) == "Antarctica", "group title omits internal group prefix");
                Check(ABBundleDisplay.Title(a) == "Arctic / Wind_3_8.prefab", "file title keeps region and filename, omits GUID folder");
                Check(ABBundleDisplay.Title(a) != ABBundleDisplay.Title(b), "same filename in different regions is distinguishable");
                Check(ABBundleDisplay.Tooltip(a).Contains(a.assets[0]) && ABBundleDisplay.Tooltip(a).Contains(a.name), "tooltip preserves full source path and AB filename");
                Check(ABBundleDisplay.Kind(group, plan) == "集合包" && ABBundleDisplay.Kind(a, plan) == "依赖包", "group and automatic dependency package classified");
                var directory = new PlannedBundle { name = "directory", label = "dir:Antarctica:assets/antarctica/terrain" }; directory.assets.Add("Assets/Antarctica/Terrain/land.asset");
                Check(ABBundleDisplay.Title(directory) == "Antarctica / Terrain" && ABBundleDisplay.Kind(directory, plan) == "目录包", "directory grouping has readable group and leaf directory");
                var scene = new PlannedBundle { name = "scene", label = "asset:assets/scenes/main.unity", scene = true }; scene.assets.Add("Assets/Scenes/Main.unity"); plan.explicitAssets.Add(scene.assets[0]);
                Check(ABBundleDisplay.Kind(scene, plan) == "场景包", "explicit scene package classified");
                var tree = new ABDependencyTree(new TreeViewState()); tree.SetPlan(plan, false, null);
                Check(tree.multiColumnHeader.state.columns.Length == 5, "tree exposes five readable columns");
                Check(tree.VisibleRowCount == 3, "default expands exactly one dependency level");
                Check(tree.ReferenceCount(material.name) == 2 && tree.ReferenceCount(group.name) == 0, "direct incoming package counts correct");
                Check(tree.DisplayTitle(a.name) == "Arctic / Wind_3_8.prefab", "cached title matches readable presentation");
                tree.ExpandAll(); Check(tree.VisibleRowCount == 5, "shared dependency appears under both users without duplication in plan");
                tree.SetPlan(plan, false, null); Check(tree.VisibleRowCount == 5, "refresh preserves expanded state");
                tree.CollapseAll(); Check(tree.VisibleRowCount == 1, "collapse retains root only");
                tree.SetPlan(plan, true, material.name); Check(tree.VisibleRowCount == 3, "reverse tree reveals two direct users");
                tree.SetPlan(plan, false, a.name); Check(tree.VisibleRowCount == 2, "chosen root shows immediate dependency");
                Check(original == string.Join("|", plan.bundles.Select(p => p.name + ";" + p.label + ";" + string.Join(",", p.assets))), "presentation never changes AB keys, hashes or asset membership");
                var deep = new BuildPlan();
                for (int i = 0; i < 40; i++) { var p = new PlannedBundle { name = "deep" + i, label = "group:Level " + i }; if (i < 39) p.dependencies.Add("deep" + (i + 1)); deep.bundles.Add(p); }
                tree.SetPlan(deep, false, null); tree.ExpandAll(); Check(tree.VisibleRowCount <= 33, "depth limit preserved");
                var wide = new BuildPlan();
                for (int i = 0; i < 5002; i++) wide.bundles.Add(new PlannedBundle { name = "wide" + i, label = "group:Root " + i });
                tree.SetPlan(wide, false, null); Check(tree.VisibleRowCount <= 5001, "5000 row limit plus notice preserved");
                File.WriteAllLines("Logs/ABTreePresentationReview.tsv", checks); Debug.Log("ABTreePresentationReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABTreePresentationReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }
    }
}
