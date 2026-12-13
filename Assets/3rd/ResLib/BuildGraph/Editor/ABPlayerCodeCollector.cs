using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;
using CompilationAssembly = UnityEditor.Compilation.Assembly;

namespace ResourceBuildGraph
{
    // Two passes over Unity's Player / Editor compilation graphs, without
    // guessing C# namespace dependencies. Preserve original platform boundaries.
    // Explicit exclusions may remove incidental sources, but never asset roots.
    internal sealed class ABPlayerCodeCollector
    {
        readonly string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        readonly CompilationAssembly[] assemblies;
        readonly bool editorCompilation;
        readonly PackageInfo[] packages = PackageInfo.GetAllRegisteredPackages();
        readonly Dictionary<string, CompilationAssembly> sources = new Dictionary<string, CompilationAssembly>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, CompilationAssembly> definitions = new Dictionary<string, CompilationAssembly>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Queue<CompilationAssembly> pending = new Queue<CompilationAssembly>();
        readonly HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> scopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Action<string, string> include;
        readonly Func<string, bool> excluded;
        readonly HashSet<string> roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<string> errors;
        readonly Dictionary<string, string> chains = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly List<string> RequiredAssemblies = new List<string>();
        internal readonly List<string> EditorOnlyAssemblies = new List<string>();
        internal readonly List<string> AssemblyReport = new List<string>();
        internal readonly List<string> ExcludedSources = new List<string>();
        internal readonly HashSet<string> ExcludedAutomaticAssemblies = new HashSet<string>(StringComparer.Ordinal);

        internal ABPlayerCodeCollector(Action<string, string> include, List<string> errors, Func<string, bool> excluded = null, bool editorCompilation = false)
        {
            this.include = include; this.errors = errors; this.excluded = excluded;
            this.editorCompilation = editorCompilation;
            assemblies = CompilationPipeline.GetAssemblies(editorCompilation ? AssembliesType.Editor : AssembliesType.PlayerWithoutTestAssemblies);
            foreach (var assembly in assemblies)
            {
                foreach (string source in assembly.sourceFiles) sources[AssetPath(source)] = assembly;
                outputs[Full(assembly.outputPath)] = assembly.name;
                string definition = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(assembly.name);
                if (!string.IsNullOrEmpty(definition)) definitions[AssetPath(definition)] = assembly;
            }
        }
        string Full(string path) => Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(project, path)).Replace('\\', '/');
        bool EnginePath(string path) => Full(path).StartsWith(Path.GetDirectoryName(EditorApplication.applicationPath).Replace('\\', '/') + "/", StringComparison.OrdinalIgnoreCase);
        string AssetPath(string path)
        {
            string normalized = path.Replace('\\', '/');
            if (normalized.StartsWith("Assets/", StringComparison.Ordinal) || normalized.StartsWith("Packages/", StringComparison.Ordinal)) return normalized;
            string full = Full(path), assets = project.Replace('\\', '/') + "/Assets/";
            if (full.StartsWith(assets, StringComparison.OrdinalIgnoreCase)) return "Assets/" + full.Substring(assets.Length);
            foreach (var package in packages)
            {
                string root = package.resolvedPath.Replace('\\', '/').TrimEnd('/') + "/";
                if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return "Packages/" + package.name + "/" + full.Substring(root.Length);
            }
            return "";
        }
        void Emit(string path, string reason)
        {
            string asset = AssetPath(path);
            if (string.IsNullOrEmpty(asset))
            {
                if (!EnginePath(path)) errors.Add("编译依赖位于 Assets / Packages 之外，无法移植：" + path + "（" + reason + "）");
                return; // Same-version Editor supplies its own framework/analyzers.
            }
            if (emitted.Add(asset)) include(asset, reason);
        }
        internal void Collect(IEnumerable<string> seeds)
        {
            // Emscripten links enabled JavaScript plugins independently of C# assembly references.
            var pluginTarget = EditorUserBuildSettings.activeBuildTarget;
            if (!editorCompilation && (pluginTarget == BuildTarget.WebGL || ABBuildGraph.IsWeixinMiniGameTarget(pluginTarget)))
                foreach (var plugin in PluginImporter.GetImporters(pluginTarget))
                {
                    string path = plugin.assetPath;
                    if (path.StartsWith("Assets/", StringComparison.Ordinal) &&
                        (path.EndsWith(".jslib", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jspre", StringComparison.OrdinalIgnoreCase)))
                        Emit(path, pluginTarget + " 链接插件");
                }
            var orderedSeeds = seeds.OrderBy(p => p, StringComparer.Ordinal).ToArray();
            foreach (string path in orderedSeeds) roots.Add(AssetPath(path));
            foreach (string path in orderedSeeds)
            {
                string asset = AssetPath(path), ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".cs")
                {
                    if (sources.TryGetValue(asset, out var owner)) pending.Enqueue(owner);
                    else errors.Add("所引用脚本不在当前 Player 编译集合中（Editor-only / 平台或条件限制）：" + path);
                }
                else if (ext == ".asmdef")
                {
                    if (definitions.TryGetValue(asset, out var definition)) pending.Enqueue(definition);
                    else errors.Add("程序集定义不在当前 Player 编译集合中：" + path);
                }
                else if (ext == ".asmref")
                {
                    string definitionPath = CompilationPipeline.GetAssemblyDefinitionFilePathFromScriptPath(asset);
                    if (!string.IsNullOrEmpty(definitionPath) && definitions.TryGetValue(AssetPath(definitionPath), out var reference)) { pending.Enqueue(reference); Emit(asset, "显式程序集引用"); }
                    else errors.Add("无法解析 Player 程序集引用：" + path);
                }
                else if (ext == ".dll") Plugin(asset, "场景 / AB / 显式输入引用");
            }
            Drain();
        }
        // Revisit retained Player assemblies in the Editor compilation graph.
        // Their UNITY_EDITOR branches can reference assemblies absent from Player.
        internal void CollectEditor(IEnumerable<string> playerAssemblies)
        {
            if (!editorCompilation) throw new InvalidOperationException("Editor compilation collector required.");
            var byName = assemblies.ToDictionary(a => a.name, StringComparer.Ordinal);
            var playerNames = new HashSet<string>(CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies).Select(a => a.name), StringComparer.Ordinal);
            foreach (string name in playerAssemblies.OrderBy(n => n, StringComparer.Ordinal))
            {
                if (!byName.TryGetValue(name, out var assembly))
                {
                    // An asmdef may intentionally exclude Editor. It remains a
                    // valid Player dependency, but has no Editor variant to visit.
                    if (playerNames.Contains(name)) AssemblyReport.Add("Player-only\t" + name + "\t当前 Editor 平台 / 条件不编译此程序集");
                    else errors.Add("保留的程序集已不在当前编译集合中，请重新预检：" + name);
                    continue;
                }
                chains[name] = name; pending.Enqueue(assembly);
            }
            Drain();
        }
        void Drain()
        {
            while (pending.Count > 0)
            {
                var assembly = pending.Dequeue(); if (!visited.Add(assembly.name)) continue;
                RequiredAssemblies.Add(assembly.name);
                bool editorOnly = (assembly.flags & AssemblyFlags.EditorAssembly) != 0;
                if (editorOnly) EditorOnlyAssemblies.Add(assembly.name);
                string chain = chains.TryGetValue(assembly.name, out var via) ? via : assembly.name;
                string reason = (editorCompilation ? "Proj Editor 编译链 " : "Player 程序集 ") + chain;
                AssemblyReport.Add((editorOnly ? "Editor-only" : "Player-compatible") + "\t" + assembly.name + "\t" + chain);
                foreach (string source in assembly.sourceFiles)
                {
                    string asset = AssetPath(source);
                    // Sharing Assembly-CSharp is not proof that a file is a dependency.
                    // Keep hard conflicts for scene/AB/explicit roots; respect user's
                    // exclusions for incidental members. Proj compilation must validate
                    // C# references after exclusion; preview is not a compile result.
                    if (!editorOnly && !roots.Contains(asset) && excluded != null && excluded(asset))
                    { ExcludedSources.Add(asset); continue; }
                    Emit(source, reason); Scope(source, reason);
                }
                string definition = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(assembly.name);
                if (!string.IsNullOrEmpty(definition)) Emit(definition, reason);
                foreach (var reference in assembly.assemblyReferences)
                {
                    if (CanOmitAutomaticReference(definition, reference)) ExcludedAutomaticAssemblies.Add(reference.name);
                    else if (!UnusedImplicitEditorReference(assembly, definition, reference))
                    {
                        if (!chains.ContainsKey(reference.name)) chains[reference.name] = chain + " → " + reference.name;
                        pending.Enqueue(reference);
                    }
                }
                foreach (string reference in assembly.compiledAssemblyReferences)
                {
                    if (outputs.ContainsKey(Full(reference))) continue;
                    string asset = AssetPath(reference);
                    if (!string.IsNullOrEmpty(asset)) Plugin(asset, reason);
                    else if (!EnginePath(reference))
                        errors.Add("程序集依赖不可移植的外部 DLL：" + reference + "（" + reason + "）");
                }
                if (assembly.compilerOptions?.ResponseFiles != null)
                    foreach (string response in assembly.compilerOptions.ResponseFiles) Emit(response, reason + " 编译参数");
                if (assembly.compilerOptions?.RoslynAnalyzerDllPaths != null)
                    foreach (string analyzer in assembly.compilerOptions.RoslynAnalyzerDllPaths) Emit(analyzer, reason + " 编译分析器");
                if (assembly.compilerOptions?.RoslynAdditionalFilePaths != null)
                    foreach (string additional in assembly.compilerOptions.RoslynAdditionalFilePaths) Emit(additional, reason + " 编译附加文件");
                if (!string.IsNullOrEmpty(assembly.compilerOptions?.RoslynAnalyzerRulesetPath)) Emit(assembly.compilerOptions.RoslynAnalyzerRulesetPath, reason + " 编译规则");
            }
            ExcludedAutomaticAssemblies.ExceptWith(RequiredAssemblies); // Another explicit path may require it after all.
        }
        bool UnusedImplicitEditorReference(CompilationAssembly from, string definition, CompilationAssembly reference)
        {
            // Predefined assemblies implicitly reference every autoReferenced asmdef.
            // Do not copy all editor tools just because that edge exists. For these
            // implicit Editor-only edges, use the successfully compiled assembly's
            // metadata, not a regex guess at namespaces/using directives. Explicit
            // asmdef references are always retained, even when their types are unused.
            if (!editorCompilation || !string.IsNullOrEmpty(definition) || (reference.flags & AssemblyFlags.EditorAssembly) == 0) return false;
            var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == from.name);
            if (loaded == null)
            {
                errors.Add("无法核验默认程序集的隐式 Editor 引用，请等待源工程编译成功：" + from.name + " → " + reference.name);
                return true;
            }
            return !loaded.GetReferencedAssemblies().Any(a => a.Name == reference.name);
        }
        bool CanOmitAutomaticReference(string fromDefinition, CompilationAssembly reference)
        {
            // Actual Editor uses from predefined assemblies are resolved below via
            // metadata. Excluding one must surface a hard conflict, not hide it.
            if (editorCompilation && (reference.flags & AssemblyFlags.EditorAssembly) != 0) return false;
            // Only predefined assemblies acquire implicit autoReferenced edges.
            // An asmdef's explicit references, asset roots and partially retained
            // assemblies remain hard requirements. Final Proj compilation validates
            // any actual C# use hidden behind an automatic edge.
            if (!string.IsNullOrEmpty(fromDefinition) || excluded == null) return false;
            string definition = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(reference.name);
            if (string.IsNullOrEmpty(definition)) return false;
            string path = AssetPath(definition);
            if (roots.Contains(path) || !excluded(path) || reference.sourceFiles.Length == 0) return false;
            if (reference.sourceFiles.Any(s => roots.Contains(AssetPath(s)) || !excluded(AssetPath(s)))) return false;
            var asset = AssetDatabase.LoadAssetAtPath<UnityEditorInternal.AssemblyDefinitionAsset>(path);
            if (asset == null) return false;
            var options = new DefinitionOptions(); JsonUtility.FromJsonOverwrite(asset.text, options);
            return options.autoReferenced;
        }
        [Serializable] sealed class DefinitionOptions { public bool autoReferenced = true; }
        void Plugin(string asset, string reason)
        {
            var importer = AssetImporter.GetAtPath(asset) as PluginImporter;
            var target = EditorUserBuildSettings.activeBuildTarget;
            bool compatible = importer != null && (editorCompilation ?
                (importer.GetCompatibleWithAnyPlatform() ? !importer.GetExcludeEditorFromAnyPlatform() : importer.GetCompatibleWithEditor()) :
                (importer.GetCompatibleWithAnyPlatform() ? !importer.GetExcludeFromAnyPlatform(target) : importer.GetCompatibleWithPlatform(target)));
            if (!compatible)
            { errors.Add("引用的插件不兼容当前 " + (editorCompilation ? "Editor" : "Player") + " 平台：" + asset + "（" + reason + "）"); return; }
            bool playerCompatible = importer.GetCompatibleWithAnyPlatform() ? !importer.GetExcludeFromAnyPlatform(target) : importer.GetCompatibleWithPlatform(target);
            if (editorCompilation && !playerCompatible && !importer.isNativePlugin)
            {
                string name = Path.GetFileNameWithoutExtension(asset);
                if (!EditorOnlyAssemblies.Contains(name))
                {
                    EditorOnlyAssemblies.Add(name);
                    AssemblyReport.Add("Editor-only plugin\t" + name + "\t" + reason + " → " + asset);
                }
            }
            Emit(asset, reason + " 插件");
        }
        void Scope(string source, string reason)
        {
            string asset = AssetPath(source);
            if (!asset.StartsWith("Assets/", StringComparison.Ordinal)) return; // Package contents are retained by PreparePackages.
            for (string dir = Path.GetDirectoryName(asset).Replace('\\', '/'); dir == "Assets" || dir.StartsWith("Assets/", StringComparison.Ordinal); dir = Path.GetDirectoryName(dir)?.Replace('\\', '/') ?? "")
            {
                if (!scopes.Add(dir)) continue;
                // Preserve assembly boundaries, asmref membership, linker and compiler
                // configuration. Enumerate this directory only, never its artwork.
                foreach (string file in Directory.GetFiles(Path.Combine(project, dir)))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext == ".asmdef" || ext == ".asmref" || ext == ".rsp" || Path.GetFileName(file).Equals("link.xml", StringComparison.OrdinalIgnoreCase)) Emit(file, reason + " 编译配置");
                }
            }
        }
    }
}
