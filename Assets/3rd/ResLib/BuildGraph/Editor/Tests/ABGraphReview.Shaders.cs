using System;
using System.Collections.Generic;
using System.Linq;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABGraphReview
    {
        static void ShaderDependencyChecks()
        {
            var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                ["Assets/Arbitrary/FX/Test.shader"] = "/* #include \"bad.hlsl\" */\n// #include \"bad2.hlsl\"\n#include /* explanation */ \"../Library/First.hlsl\"\n#include_with_pragmas <Packages/com.example.shader/Library/Settings.hlsl>\n#include \"UnityCG.cginc\"\n#include \\\n\"../Library/First.hlsl\"\n",
                ["Assets/Arbitrary/Library/First.hlsl"] = "#ifndef FIRST_INCLUDED\n#define FIRST_INCLUDED\n#include \"../Shared/Second.inc\"\n#endif\n",
                ["Assets/Arbitrary/Shared/Second.inc"] = "#include \"../Library/First.hlsl\"\n#include \"Assets/Arbitrary/Shared/Constants.hlsl\"\n",
                ["Assets/Arbitrary/Shared/Constants.hlsl"] = "float x;",
                ["Packages/com.example.shader/Library/Settings.hlsl"] = "#include \"Detail.hlsl\"",
                ["Packages/com.example.shader/Library/Detail.hlsl"] = "// empty",
                ["Assets/BundleOnly/Effect.compute"] = "#include \"Private.hlsl\"",
                ["Assets/BundleOnly/Private.hlsl"] = "// AB-only",
                ["Assets/Unrelated/Decorative.png"] = "unused"
            };
            var reader = new ABShaderDependencies(sources.ContainsKey, p => sources[p], p => p == "UnityCG.cginc");
            var graph = new ABPublishDependencies(new Dictionary<string, string> { ["Assets/Arbitrary/FX/Test.shader"] = "Player fixture" },
                new Dictionary<string, string> { ["Assets/BundleOnly/Effect.compute"] = "AB fixture" }, reader.Direct);
            Check(reader.issues.Count == 0, "Shader literal include graph resolves without project-specific paths");
            Check(graph.PlayerPaths.Count() == 6, "nested / rooted / package / custom-extension include closure, dedup and cycle termination");
            Check(!graph.PlayerPaths.Any(p => p.Contains("BundleOnly") || p.EndsWith(".png")), "AB-only includes and neighboring art never become Player inputs");
            Check(graph.BundlePaths.Contains("Assets/BundleOnly/Private.hlsl"), "ComputeShader AB include chain is tracked independently");
            Check(reader.report.Any(r => r.Contains("\tinclude_with_pragmas\t")) && reader.report.Any(r => r.Contains("\tengine\tUnityCG.cginc")), "pragma includes resolved; verified engine includes not copied");
            Check(reader.Direct("Assets/Arbitrary/FX/Test.shader").Count() == 2, "comments / continuations / duplicate directives parsed correctly");
            graph.Classify(new Dictionary<string, string>(), p => false, p => p.Contains("/Shared/") ? "Assets/Arbitrary/Shared" : "");
            Check(graph.assets.Any(a => a.Conflict && a.path.EndsWith("Constants.hlsl")), "ignored necessary shader dependency remains a hard conflict");
            Check(graph.Explain("Assets/Arbitrary/Shared/Constants.hlsl").Contains("First.hlsl") && graph.Explain("Assets/Arbitrary/Shared/Constants.hlsl").Contains("Second.inc"), "full multi-hop include reference chain preserved");
            sources["Assets/Broken.shader"] = "#include \"Missing.hlsl\"\n#include DYNAMIC_FILE\n#include \"../../outside.hlsl\"\n";
            reader.Direct("Assets/Broken.shader").ToArray();
            Check(reader.issues.Count == 3 && reader.issues.Any(i => i.message.Contains("DYNAMIC_FILE")), "missing / macro / escaping include fails explicitly, never silently skipped");
            sources["Assets/Local/Test.shader"] = "#include \"UnityCG.cginc\"";
            sources["Assets/Local/UnityCG.cginc"] = "// project override";
            Check(reader.Direct("Assets/Local/Test.shader").Single() == "Assets/Local/UnityCG.cginc", "local include takes precedence over engine same-name include");
            sources["Assets/Conditional.shader"] = "#if defined(SOME_OPTIONAL_BACKEND)\n#include \"Packages/com.example.optional/Backend.hlsl\"\n#elif defined(ANOTHER_BACKEND)\n#include COMPUTED_PATH\n#else\n#include \"UnityCG.cginc\"\n#endif\n#include \"MissingAfterEndif.hlsl\"";
            reader.Direct("Assets/Conditional.shader").ToArray();
            Check(reader.issues.Count(i => i.conditional) == 2, "optional backend or macro includes deferred to actual compiler without hardcoded platform whitelist");
            Check(!reader.issues.Last().conditional && reader.issues.Last().message.Contains("MissingAfterEndif"), "unconditional include after conditional scope still blocks preview");
            Check(reader.report.Any(r => r.Contains("conditional-unresolved") && r.Contains("SOME_OPTIONAL_BACKEND")), "unresolved conditional include records expression and location, not silently omitted");
            sources["Assets/Spliced.shader"] = "#include \\\n\"Assets/Local/UnityCG.cginc\"\n#include \"MissingAtPhysicalLine3.hlsl\"";
            reader.Direct("Assets/Spliced.shader").ToArray();
            Check(reader.issues.Last().message.Contains("Assets/Spliced.shader:3"), "diagnostic line remains physical source line after continuation");
            sources["Assets/Absolute.shader"] = "#include \"/Local/UnityCG.cginc\"";
            Check(!reader.Direct("Assets/Absolute.shader").Any() && reader.issues.Last().message.Contains("绝对路径"), "absolute include cannot silently bind a same-named local file");
        }
    }
}
