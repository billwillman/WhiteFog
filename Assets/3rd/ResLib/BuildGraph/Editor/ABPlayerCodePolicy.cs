using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;

namespace ResourceBuildGraph
{
    // Metadata queries only, on the Editor thread. Do not load .asset objects or
    // decide Editor-only from folder names alone: asmdefs can change that meaning.
    internal static class ABPlayerCodePolicy
    {
        static int generation = -1;
        static HashSet<string> editorAssemblies;
        static HashSet<string> editorDefinitions;
        internal static bool IsCode(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".cs" || ext == ".dll" || ext == ".asmdef" || ext == ".asmref";
        }
        internal static string EditorOnlyReason(string path)
        {
            if (generation != ABPreviewChanges.Generation || editorAssemblies == null)
            {
                editorAssemblies = new HashSet<string>(CompilationPipeline.GetAssemblies(AssembliesType.Editor)
                    .Where(a => (a.flags & AssemblyFlags.EditorAssembly) != 0).Select(a => a.name), StringComparer.Ordinal);
                editorDefinitions = new HashSet<string>(editorAssemblies.Select(CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName).Where(p => !string.IsNullOrEmpty(p)), StringComparer.OrdinalIgnoreCase);
                generation = ABPreviewChanges.Generation;
            }
            if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                string assembly = Path.GetFileNameWithoutExtension(CompilationPipeline.GetAssemblyNameFromScriptPath(path) ?? "");
                return editorAssemblies.Contains(assembly) ? "Editor-only 程序集 " + assembly : "";
            }
            if (path.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase)) return editorDefinitions.Contains(path) ? "Editor-only 程序集定义" : "";
            if (path.EndsWith(".asmref", StringComparison.OrdinalIgnoreCase))
                return editorDefinitions.Contains(CompilationPipeline.GetAssemblyDefinitionFilePathFromScriptPath(path) ?? "") ? "Editor-only 程序集引用" : "";
            if (IsCode(path) || AssetDatabase.IsValidFolder(path)) return "";
            Type type = AssetDatabase.GetMainAssetTypeAtPath(path);
            if (type == null) return "";
            string name = type.Assembly.GetName().Name;
            // Imported runtime content can have an Editor-side representation
            // (notably SceneAsset). Only project compilation flags classify it.
            return editorAssemblies.Contains(name)
                ? "Editor-only 类型 " + type.FullName + "（" + name + "）" : "";
        }
    }
}
