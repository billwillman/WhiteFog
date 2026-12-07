using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using SoftKitty;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SoftKitty.Tests
{
    public static class AreaWarningRegression
    {
        private const string PendingKey = "SoftKitty.Tests.AreaWarning.Pending";
        private const string CommonDir = "Assets/Resources/表现资源/Common/Indicators";

        [Serializable]
        private sealed class CompactMesh
        {
            public string name;
            public Vector3[] positions;
            public Vector3[] normals;
            public Vector2[] uvs;
            public int[] indices;
        }

        [Serializable]
        private sealed class CompactManifest
        {
            public CompactMesh plane001;
            public CompactMesh tube001;
            public Quaternion base01Rot;
            public Vector3 base01Scale;
        }

        private static string GetArg(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            int idx = Array.IndexOf(args, flag);
            if (idx < 0 || idx + 1 >= args.Length) throw new ArgumentException("Missing argument: " + flag);
            return args[idx + 1];
        }

        public static void BuildCommonIndicators()
        {
            string jsonPath = GetArg("-indicatorManifest");
            var manifest = JsonUtility.FromJson<CompactManifest>(File.ReadAllText(jsonPath));
            if (manifest?.plane001 == null || manifest.tube001 == null)
                throw new InvalidOperationException("Invalid compact indicator manifest.");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 1) Configure texture importers
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { CommonDir + "/Textures" }))
            {
                string texPath = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(texPath) is TextureImporter ti)
                {
                    bool dirty = false;
                    if (ti.textureType != TextureImporterType.Default) { ti.textureType = TextureImporterType.Default; dirty = true; }
                    if (!ti.sRGBTexture) { ti.sRGBTexture = true; dirty = true; }
                    if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; dirty = true; }
                    if (ti.wrapMode != TextureWrapMode.Repeat) { ti.wrapMode = TextureWrapMode.Repeat; dirty = true; }
                    if (ti.filterMode != FilterMode.Bilinear) { ti.filterMode = FilterMode.Bilinear; dirty = true; }
                    if (dirty) ti.SaveAndReimport();
                }
            }

            // 2) Verify all 4 shaders compile cleanly
            Shader shBasic = LoadVerifiedShader(CommonDir + "/Shaders/IndicatorBasic.shader");
            Shader shLinear = LoadVerifiedShader(CommonDir + "/Shaders/IndicatorFillLinear.shader");
            Shader shCone = LoadVerifiedShader(CommonDir + "/Shaders/IndicatorFillCone.shader");
            Shader shRing = LoadVerifiedShader(CommonDir + "/Shaders/IndicatorRingFlow.shader");

            // 3) Build Plane001 & Tube001 meshes
            Mesh planeMesh = BuildOrUpdateMesh(CommonDir + "/Meshes/Plane001.asset", manifest.plane001);
            Mesh tubeMesh = BuildOrUpdateMesh(CommonDir + "/Meshes/Tube001.asset", manifest.tube001);
            Mesh quadMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            if (!quadMesh) throw new InvalidOperationException("Missing Unity built-in Quad.fbx mesh.");

            Texture2D Tex(string name)
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"{CommonDir}/Textures/{name}.png");
                if (!t) throw new InvalidOperationException("Missing indicator texture: " + name);
                return t;
            }

            // 4) Build all 11 materials with exact 1.3.0 colors & queues
            Material matConeRed = BuildFillMat("fx_m_Indicators_Fill", shCone, Tex("fx_t_Indicators_Fill"), Tex("fx_t_Indicators_Fill01"),
                new Color(1f, 0.45822102f, 0.45822102f, 1f), new Color(0.99056596f, 0.30437872f, 0.30437872f, 0.8f), 0f, 0.33333334f, 3005);
            Material matConeGold = BuildFillMat("fx_m_Indicators_Fill05", shCone, Tex("fx_t_Indicators_Fill02"), Tex("fx_t_Indicators_Fill03"),
                new Color(0.25098038f, 0.72939634f, 1f, 1f), new Color(0.09019607f, 0.49681988f, 1f, 0.85882354f), 0f, 0.33333334f, 3005);
            Material matCircRed = BuildFillMat("fx_m_Indicators_Fil02", shCone, Tex("fx_t_Indicators_Fill"), Tex("fx_t_Indicators_Fill01"),
                new Color(1f, 0.45822102f, 0.45822102f, 1f), new Color(1f, 0.06199461f, 0.06199461f, 0.8f), 0f, 1f, 3005);
            Material matCircGold = BuildFillMat("fx_m_Indicators_Fil03", shCone, Tex("fx_t_Indicators_Fill02"), Tex("fx_t_Indicators_Fill03"),
                new Color(0.25098038f, 0.78329295f, 1f, 1f), new Color(0.09019607f, 0.68509853f, 1f, 0.85882354f), 0f, 1f, 3005);

            Material matLinearRed = BuildFillMat("fx_m_Indicators_FillLinear", shLinear, Tex("fx_t_Indicators_FillLinear"), Tex("fx_t_Indicators_FillLinear01"),
                new Color(1f, 0.42048514f, 0.42048514f, 1f), new Color(0.8f, 0.16f, 0.16f, 0.6509804f), 0f, -1f, -1);
            Material matLinearGold = BuildFillMat("fx_m_Indicators_FillLinear01", shLinear, Tex("fx_t_Indicators_FillLinear"), Tex("fx_t_Indicators_FillLinear01"),
                new Color(0.23137254f, 0.53326309f, 1f, 1f), new Color(0f, 0.46848679f, 1f, 0.6509804f), 0f, -1f, -1);

            Material matLBorderRed = BuildBorderMat("fx_m_Indicators_LBorder", shBasic, Tex("fx_t_Indicators_LBorder"),
                new Color(1f, 0.4f, 0.4f, 1f), false);
            Material matRBorderRed = BuildBorderMat("fx_m_Indicators_RBorder", shBasic, Tex("fx_t_Indicators_LBorder"),
                new Color(1f, 0.4f, 0.4f, 1f), true);
            Material matLBorderGold = BuildBorderMat("fx_m_Indicators_LBorder01", shBasic, Tex("fx_t_Indicators_LBorder"),
                new Color(0.09019607f, 0.49206731f, 1f, 0.85882354f), false);
            Material matRBorderGold = BuildBorderMat("fx_m_Indicators_RBorder01", shBasic, Tex("fx_t_Indicators_LBorder"),
                new Color(0.09019607f, 0.45277569f, 1f, 0.85882354f), true);

            Material matRingFlow = LoadOrCreateMat("fx_m_Indicators_Fil04", shRing);
            matRingFlow.renderQueue = 3006;
            matRingFlow.SetTexture("_Texture", Tex("vfx_t_line_22"));
            matRingFlow.SetTextureScale("_Texture", new Vector2(3f, 1f));
            matRingFlow.SetTexture("_DetailTex", Tex("vfx_t_noise_m_24_01_uv_d"));
            matRingFlow.SetTextureScale("_DetailTex", new Vector2(5f, 1f));
            matRingFlow.SetColor("_Color", new Color(1.5078523f, 20.658016f, 31.999996f, 1f));
            matRingFlow.SetFloat("_Uscroll", 0.2f);
            matRingFlow.SetFloat("_Vscroll", 0f);
            matRingFlow.SetFloat("_DetailTexSpeed_U", -0.3f);
            matRingFlow.SetFloat("_DetailTexSpeed_V", 0f);
            matRingFlow.SetFloat("_DetailTexStrength", 1f);
            matRingFlow.SetFloat("_MainTexStrength", 1f);
            matRingFlow.SetFloat("_AlphaAdjust", 1f);
            matRingFlow.SetFloat("_Brightness", 1f);
            EditorUtility.SetDirty(matRingFlow);

            // 5) Build 6 canonical Indicator prefabs (root scale normalized to (1,1,1))
            SaveConeOrCirclePrefab("ConeIndicator", quadMesh, matConeRed, matLBorderRed, matRBorderRed,
                isCircle: false, ringMesh: null, ringMat: null, default, default);
            SaveConeOrCirclePrefab("ConeIndicator_Gold", quadMesh, matConeGold, matLBorderGold, matRBorderGold,
                isCircle: false, ringMesh: null, ringMat: null, default, default);
            SaveConeOrCirclePrefab("CircularIndicator", quadMesh, matCircRed, matLBorderRed, matRBorderRed,
                isCircle: true, ringMesh: null, ringMat: null, default, default);
            SaveConeOrCirclePrefab("CircularIndicator_Gold", quadMesh, matCircGold, matLBorderRed, matRBorderRed,
                isCircle: true, ringMesh: tubeMesh, ringMat: matRingFlow, manifest.base01Rot, manifest.base01Scale);
            SaveDirectionPrefab("DirectionIndicator", planeMesh, matLinearRed);
            SaveDirectionPrefab("DirectionIndicator_Gold", planeMesh, matLinearGold);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            SkillPrefabField.CheckBuild();
            Debug.Log("INDICATOR_BUILD PASS prefabs=6 materials=11 meshes=2 shaders=4");
        }

        private static Shader LoadVerifiedShader(string path)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (!shader) throw new InvalidOperationException("Failed to load shader: " + path);
            if (ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("Shader has compile error: " + path);
            return shader;
        }

        private static Mesh BuildOrUpdateMesh(string assetPath, CompactMesh data)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            bool create = !mesh;
            if (create) mesh = new Mesh();
            mesh.Clear();
            mesh.name = data.name;
            mesh.vertices = data.positions;
            if (data.normals != null && data.normals.Length == data.positions.Length)
                mesh.normals = data.normals;
            mesh.uv = data.uvs;
            mesh.triangles = data.indices;
            if (data.normals == null || data.normals.Length != data.positions.Length)
                mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            if (create) AssetDatabase.CreateAsset(mesh, assetPath);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        private static Material LoadOrCreateMat(string name, Shader shader)
        {
            string path = $"{CommonDir}/Materials/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }
            return mat;
        }

        private static Material BuildFillMat(string name, Shader shader, Texture2D mainTex, Texture2D fillTex,
            Color mainColor, Color fillColor, float fill, float expand, int renderQueue)
        {
            var mat = LoadOrCreateMat(name, shader);
            mat.renderQueue = renderQueue;
            mat.SetTexture("_MainTex", mainTex);
            mat.SetTexture("_FillTex", fillTex);
            mat.SetFloat("_UseFillTex", 1f);
            mat.SetColor("_MainColor", mainColor);
            mat.SetColor("_FillColor", fillColor);
            mat.SetFloat("_Fill", fill);
            if (expand >= 0f && mat.HasProperty("_Expand"))
                mat.SetFloat("_Expand", expand);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material BuildBorderMat(string name, Shader shader, Texture2D tex, Color color, bool mirrorU)
        {
            var mat = LoadOrCreateMat(name, shader);
            mat.renderQueue = -1;
            mat.SetTexture("_MainTex", tex);
            mat.SetColor("_MainColor", color);
            mat.SetFloat("_MirrorU", mirrorU ? 1f : 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject CreateMeshNode(string name, Transform parent, Mesh mesh, Material mat, Quaternion localRot, Vector3 localScale, bool active = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            go.SetActive(active);
            return go;
        }

        private static void SaveConeOrCirclePrefab(string name, Mesh quad, Material baseMat, Material lMat, Material rMat,
            bool isCircle, Mesh ringMesh, Material ringMat, Quaternion ringRot, Vector3 ringScale)
        {
            var root = new GameObject(name);
            try
            {
                root.transform.localScale = Vector3.one;
                var baseNode = CreateMeshNode("Base", root.transform, quad, baseMat,
                    Quaternion.Euler(90f, 0f, 0f), isCircle ? new Vector3(1f, 1f, 5f) : Vector3.one);

                if (ringMesh && ringMat)
                    CreateMeshNode("base01", baseNode.transform, ringMesh, ringMat, ringRot, ringScale);

                float half = isCircle ? 180f : 60f;
                Vector3 borderScale = isCircle ? Vector3.one * 10f : Vector3.one;
                CreateMeshNode("LBorder", root.transform, quad, lMat, Quaternion.Euler(90f, -half, 0f), borderScale, active: !isCircle);
                CreateMeshNode("RBorder", root.transform, quad, rMat, Quaternion.Euler(90f, half, 0f), borderScale, active: !isCircle);

                PrefabUtility.SaveAsPrefabAsset(root, $"{CommonDir}/{name}.prefab");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void SaveDirectionPrefab(string name, Mesh plane001, Material linearMat)
        {
            var root = new GameObject(name);
            try
            {
                root.transform.localScale = Vector3.one;
                // Plane001 spans X=[-0.5, 0.5] (1m), Z=[0, 2] (2m). Scale (1, 1, 0.5) normalizes root (1,1,1) to 1m width x 1m length.
                CreateMeshNode("Base", root.transform, plane001, linearMat, Quaternion.identity, new Vector3(1f, 1f, 0.5f));
                PrefabUtility.SaveAsPrefabAsset(root, $"{CommonDir}/{name}.prefab");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // ======================== ISOLATED REGRESSION SUITE ========================
        private static int assertions;

        public static void RunFromCommandLine()
        {
            var project = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
            if (!Application.isBatchMode || !string.Equals(project, Path.GetFullPath(Path.Combine(Path.GetTempPath(), "AreaWarningGate")), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请在隔离镜像 %TEMP%\\AreaWarningGate 中运行 AreaWarningRegression。");

            assertions = 0;
            VerifyEditorPathGuidPipeline();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetBool(PendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        private static void RegisterPlayModeHook() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("断言失败：" + message);
            assertions++;
        }

        private static void VerifyEditorPathGuidPipeline()
        {
            const string tempRoot = "Assets/Resources/_AreaWarningPipelineCheck";
            AssetDatabase.DeleteAsset(tempRoot);
            AssetDatabase.CreateFolder("Assets/Resources", "_AreaWarningPipelineCheck");
            AssetDatabase.CreateFolder(tempRoot, "Sub");
            try
            {
                string srcCone = CommonDir + "/ConeIndicator_Gold.prefab";
                string srcCirc = CommonDir + "/CircularIndicator.prefab";
                string copiedA = tempRoot + "/Sub/WarnA.prefab";
                string copiedB = tempRoot + "/WarnB.prefab";
                Require(AssetDatabase.CopyAsset(srcCone, copiedA) && AssetDatabase.CopyAsset(srcCirc, copiedB), "复制测试预警 Prefab 失败");

                var prefabA = AssetDatabase.LoadAssetAtPath<GameObject>(copiedA);
                Require(SkillPrefabField.TryBuildBinding(prefabA, out var bindingA, out string err) && !string.IsNullOrEmpty(bindingA.guid), "构建 PATH+guid 绑定失败：" + err);

                var graph = ScriptableObject.CreateInstance<OriginalSkillGraph>();
                graph.castWithoutTarget = true;
                graph.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                var warnNode = SkillWorkbench.AddConfiguredAction(graph.RootSet, "AreaWarning", 0, 0f);
                SkillPrefabField.ApplyInstantiateBinding(warnNode, bindingA);
                warnNode.FloatValues[4] = 20f;
                warnNode.FloatValues[5] = 120f;
                warnNode.FloatValues[8] = 6f;

                // Precondition visibility convergence checks
                var aimField = warnNode.CustomInterface.Elements.First(e => e.Uid == "aimTarget");
                var rangeField = warnNode.CustomInterface.Elements.First(e => e.Uid == "range");
                var coneField = warnNode.CustomInterface.Elements.First(e => e.Uid == "coneAngle");
                var rectField = warnNode.CustomInterface.Elements.First(e => e.Uid == "rectWidth");
                var scaleField = warnNode.CustomInterface.Elements.First(e => e.Uid == "customScale");

                Require(SkillWorkbench.Visible(warnNode, aimField.VisibleBind), "水平朝向参考对象时应显示朝向参考对象");
                warnNode.IntValues[0] = (int)AreaWarningAction.FacingMode.OriginForward;
                Require(!SkillWorkbench.Visible(warnNode, aimField.VisibleBind), "沿起点自身朝向时应收敛隐藏朝向参考对象");
                warnNode.IntValues[0] = (int)AreaWarningAction.FacingMode.LookAtTarget;

                Require(SkillWorkbench.Visible(warnNode, rangeField.VisibleBind) && SkillWorkbench.Visible(warnNode, coneField.VisibleBind) &&
                        !SkillWorkbench.Visible(warnNode, rectField.VisibleBind) && !SkillWorkbench.Visible(warnNode, scaleField.VisibleBind),
                        "扇形模式字段收敛异常");
                warnNode.IntValues[1] = (int)AreaWarningAction.ShapeMode.Rectangle;
                Require(SkillWorkbench.Visible(warnNode, rangeField.VisibleBind) && !SkillWorkbench.Visible(warnNode, coneField.VisibleBind) &&
                        SkillWorkbench.Visible(warnNode, rectField.VisibleBind) && !SkillWorkbench.Visible(warnNode, scaleField.VisibleBind),
                        "矩形模式字段收敛异常");
                warnNode.IntValues[1] = (int)AreaWarningAction.ShapeMode.KeepPrefabScale;
                Require(!SkillWorkbench.Visible(warnNode, rangeField.VisibleBind) && !SkillWorkbench.Visible(warnNode, coneField.VisibleBind) &&
                        !SkillWorkbench.Visible(warnNode, rectField.VisibleBind) && SkillWorkbench.Visible(warnNode, scaleField.VisibleBind),
                        "保持原尺寸模式字段收敛异常");
                warnNode.IntValues[1] = (int)AreaWarningAction.ShapeMode.Cone;

                Require(SkillWorkbench.ActionName(warnNode) == "显示范围预警", "ActionName 未返回『显示范围预警』");
                Require(SkillPrefabField.TimelineInfo(warnNode, graph, out string tlName, out float tlSec) &&
                        tlName == "WarnA" && Mathf.Abs(tlSec - 6f) < 0.001f, "TimelineInfo 未正确返回预警名称和时长");

                // Existing skill local-edit & reload compatibility check
                string existingGuid = GameSkillPaths.FindSkills("t:OriginalSkillGraph").FirstOrDefault();
                if (!string.IsNullOrEmpty(existingGuid))
                {
                    string srcExistingPath = AssetDatabase.GUIDToAssetPath(existingGuid);
                    string copyExistingPath = tempRoot + "/CopiedExistingSkill.asset";
                    Require(AssetDatabase.CopyAsset(srcExistingPath, copyExistingPath), "复制已有技能基线资产失败");
                    var copiedExisting = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(copyExistingPath);
                    int origActionCount = copiedExisting.RootSet.Actions.Count;
                    var addedWarn = SkillWorkbench.AddConfiguredAction(copiedExisting.RootSet, "AreaWarning", 0, 0f);
                    SkillPrefabField.ApplyInstantiateBinding(addedWarn, bindingA);
                    addedWarn.FloatValues[8] = 2.5f;
                    EditorUtility.SetDirty(copiedExisting);
                    AssetDatabase.SaveAssets();
                    Resources.UnloadAsset(copiedExisting);
                    var reloadedExisting = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(copyExistingPath);
                    Require(reloadedExisting.RootSet.Actions.Count == origActionCount + 1 &&
                            reloadedExisting.RootSet.Actions.Last().ClassName == "AreaWarning" &&
                            reloadedExisting.RootSet.Actions.Last().prefabBinding?.guid == bindingA.guid,
                            "已有技能局部添加 AreaWarning 保存重开后丢失原有配置或新节点绑定");
                    AssetDatabase.DeleteAsset(copyExistingPath);
                }

                string graphPath = tempRoot + "/TempAreaWarningSkill.asset";
                AssetDatabase.CreateAsset(graph, graphPath);
                AssetDatabase.SaveAssets();

                // Zero direct PPtr presentation dependencies on logic graph
                string[] deps = AssetDatabase.GetDependencies(graphPath, recursive: true);
                Require(!deps.Any(d => d.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || d.EndsWith(".png", StringComparison.OrdinalIgnoreCase)),
                    "技能逻辑图不应产生对表现 Prefab/贴图的直接序列化引用");

                // Move & rename -> unopened graph auto-updates path + StringValues[0] by GUID
                string renamedPath = tempRoot + "/Sub/WarnA_Renamed.prefab";
                Require(string.IsNullOrEmpty(AssetDatabase.MoveAsset(copiedA, renamedPath)), "重命名预警 Prefab 失败");
                string movedFolder = tempRoot + "/MovedSub";
                Require(string.IsNullOrEmpty(AssetDatabase.MoveAsset(tempRoot + "/Sub", movedFolder)), "移动预警父目录失败");
                AssetDatabase.SaveAssets();

                string expectedMovedPath = movedFolder + "/WarnA_Renamed.prefab";
                Resources.UnloadAsset(graph);
                var reloaded = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(graphPath);
                var reloadedNode = reloaded.RootSet.Actions[0];
                Require(reloadedNode.prefabBinding?.path == expectedMovedPath &&
                        reloadedNode.StringValues[0] == expectedMovedPath &&
                        reloadedNode.prefabBinding.guid == bindingA.guid,
                        "移动目录或重命名后未同步修正 AreaWarning 的 PATH+guid");

                SkillPrefabField.CheckBuild();

                // Delete & place imposter with different GUID at exact old path -> must reject!
                AssetDatabase.DeleteAsset(expectedMovedPath);
                Require(AssetDatabase.CopyAsset(copiedB, expectedMovedPath), "放置同名伪造 Prefab 失败");
                var resolvedImposter = SkillPrefabField.Resolve(reloadedNode.prefabBinding, out bool missingImposter, out _);
                Require(resolvedImposter == null && missingImposter, "原 GUID 失效时误绑了旧路径同名新 Prefab");

                bool blockedBuild = false;
                try { SkillPrefabField.CheckBuild(); }
                catch (BuildFailedException) { blockedBuild = true; }
                Require(blockedBuild, "CheckBuild 未拦截 AreaWarning 失效 GUID");
            }
            finally
            {
                AssetDatabase.DeleteAsset(tempRoot);
                AssetDatabase.SaveAssets();
            }
        }

        private static async void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(PendingKey, false)) return;
            SessionState.EraseBool(PendingKey);

            var profile = GameSkillPaths.Current;
            var savedMode = profile ? profile.presentationLoadMode : SkillPresentationLoadMode.Sync;
            try
            {
                await Task.Yield();
                SkillPreviewResources.EnsureInitialized();
                await WaitUntil(() => !SkillPreviewResources.IsLoading, "初始化资源索引");

                Require(profile != null, "缺少当前游戏技能路径总配置");
                string friendlyUid = !string.IsNullOrEmpty(profile.friendlyUid)
                    ? profile.friendlyUid
                    : GameManager.EntityManagerData.EntityList.First(e => e.hasMatchingTag("friendly")).uid;
                string enemyUid = !string.IsNullOrEmpty(profile.enemyUid)
                    ? profile.enemyUid
                    : GameManager.EntityManagerData.EntityList.First(e => e.hasMatchingTag("hostile")).uid;
                GameManager.GetEntity(friendlyUid).MultipleInstances = true;
                GameManager.GetEntity(enemyUid).MultipleInstances = true;

                var casterActor = SpawnActor(friendlyUid, new Vector3(2f, 1.5f, -3f), "WarnCaster");
                var enemyA = SpawnActor(enemyUid, new Vector3(2f, 5.0f, 7f), "WarnEnemyA"); // +Z direction, elevated Y to verify zero pitch tilt!
                var enemyB = SpawnActor(enemyUid, new Vector3(8f, 1.5f, -3f), "WarnEnemyB");
                await Task.Yield();
                Require(casterActor != null && casterActor.mData != null, "缺少施法者 EntityComponent");
                Require(enemyA.mData != enemyB.mData, "敌方测试目标必须拥有独立实体实例");

                int baselineLoaderRefs = TotalLoaderResMapEntries();

                // 1) Synchronous ConeIndicator_Gold verification
                profile.presentationLoadMode = SkillPresentationLoadMode.Sync;
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Sync);
                var conePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CommonDir + "/ConeIndicator_Gold.prefab");
                SkillPrefabBinding coneBinding = null;
                Require(conePrefab != null && SkillPrefabField.TryBuildBinding(conePrefab, out coneBinding, out _), "加载 ConeIndicator_Gold 失败");
                var baseSharedMat = conePrefab.transform.Find("Base").GetComponent<Renderer>().sharedMaterial;
                float origSharedFill = baseSharedMat.GetFloat("_Fill");

                var coneRoot = SkillWorkbench.CreateSkillRoot(0, false);
                var coneData = SkillWorkbench.AddConfiguredAction(coneRoot, "AreaWarning", 0, 0f);
                SkillPrefabField.ApplyInstantiateBinding(coneData, coneBinding);
                coneData.IntValues[0] = (int)AreaWarningAction.FacingMode.LookAtTarget;
                coneData.IntValues[1] = (int)AreaWarningAction.ShapeMode.Cone;
                coneData.FloatValues[2] = 0.3f;  // offsetY
                coneData.FloatValues[4] = 20f;   // radius 20m -> scale 40
                coneData.FloatValues[5] = 120f;  // 120 deg -> _Expand = 1/3, borders +-60
                coneData.FloatValues[8] = 0.35f; // 0.35s duration

                ExecuteConfiguredWarning(coneRoot, coneData, casterActor.mData, enemyA.mData);

                var activeSlots = FindWarningSlots(coneData.Uid);
                Require(activeSlots.Length == 1, "同步模式应立即生成 1 个范围预警 Slot");
                var slot = activeSlots[0];
                Require(Vector3.Distance(slot.transform.position, new Vector3(2f, 1.8f, -3f)) < 0.001f, "预警位置未按起点角色 + 偏移 (0,0.3,0) 放置");
                Require(Mathf.Abs(slot.transform.eulerAngles.x) < 0.01f && Mathf.Abs(slot.transform.eulerAngles.z) < 0.01f, "水平朝向不应产生上下俯仰倾斜");
                Require(Vector3.Distance(slot.transform.forward, Vector3.forward) < 0.001f, "水平朝向未对准目标 XZ 方向");
                Require(Vector3.Distance(slot.transform.localScale, new Vector3(40f, 40f, 40f)) < 0.01f, "20m 扇形预警世界缩放应为 (40,40,40)");

                var spawnedCone = slot.transform.GetChild(0);
                Require(Vector3.Distance(spawnedCone.localScale, Vector3.one) < 0.001f, "子节点本地缩放应归一化为 (1,1,1)");
                var baseRenderer = spawnedCone.Find("Base").GetComponent<Renderer>();
                var block = new MaterialPropertyBlock();
                baseRenderer.GetPropertyBlock(block);
                Require(Mathf.Abs(block.GetFloat("_Expand") - (120f / 360f)) < 0.001f, "_Expand 未按 120/360 写入 MaterialPropertyBlock");
                float initialFill = block.GetFloat("_Fill");
                Require(initialFill >= 0f && initialFill < 0.2f, "首帧 _Fill 应从 ~0 起步，实际=" + initialFill);

                var lBorder = spawnedCone.Find("LBorder");
                var rBorder = spawnedCone.Find("RBorder");
                Require(lBorder.gameObject.activeSelf && rBorder.gameObject.activeSelf, "120 度扇形左右边线应处于激活状态");
                Require(Mathf.Abs(Mathf.DeltaAngle(lBorder.localEulerAngles.y, -60f)) < 0.1f &&
                        Mathf.Abs(Mathf.DeltaAngle(rBorder.localEulerAngles.y, 60f)) < 0.1f, "扇形左右边线未旋转至 +-60 度");

                await WaitUntil(() =>
                {
                    if (!slot || !baseRenderer) return false;
                    baseRenderer.GetPropertyBlock(block);
                    return block.GetFloat("_Fill") > 0.45f;
                }, "等待 _Fill 随时间推进过半");
                Require(Mathf.Abs(block.GetFloat("_Expand") - (120f / 360f)) < 0.001f, "更新 _Fill 时不应覆盖丢失同渲染器的 _Expand");
                Require(Mathf.Abs(baseSharedMat.GetFloat("_Fill") - origSharedFill) < 0.0001f, "不应直接污染 sharedMaterial._Fill");

                await WaitUntil(() => FindWarningSlots(coneData.Uid).Length == 0, "等待扇形预警到时自动销毁");

                // 2) Cast interruption immediate cleanup (RuntimeId only)
                var circPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CommonDir + "/CircularIndicator.prefab");
                SkillPrefabField.TryBuildBinding(circPrefab, out var circBinding, out _);
                var circRoot = SkillWorkbench.CreateSkillRoot(0, false);
                var circData = SkillWorkbench.AddConfiguredAction(circRoot, "AreaWarning", 0, 0f);
                SkillPrefabField.ApplyInstantiateBinding(circData, circBinding);
                circData.IntValues[1] = (int)AreaWarningAction.ShapeMode.Circle;
                circData.FloatValues[4] = 8f;
                circData.FloatValues[8] = 5.0f; // Long 5s warning
                circData.BoolValues[0] = true;  // cancelOnInterrupt
                ExecuteConfiguredWarning(circRoot, circData, casterActor.mData, enemyA.mData);
                Require(FindWarningSlots(circData.Uid).Length == 1, "打断测试预警未生成");

                casterActor.mData.OnEntityEvent(Entity.InterruptCastEvent, 0f, null, false);
                await WaitUntil(() => FindWarningSlots(circData.Uid).Length == 0, "施法打断后范围预警应在下一帧立即销毁并归还引用", 1.0d);

                // 3) Asynchronous mode + SkillPresentationTargets multi-recipient rule + DirectionIndicator rectangle
                profile.presentationLoadMode = SkillPresentationLoadMode.Async;
                GameSkillPaths.SetPresentationLoadModeOverride(SkillPresentationLoadMode.Async);
                var dirPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CommonDir + "/DirectionIndicator.prefab");
                SkillPrefabField.TryBuildBinding(dirPrefab, out var dirBinding, out _);
                var dirRoot = SkillWorkbench.CreateSkillRoot(0, false);
                var dirData = SkillWorkbench.AddConfiguredAction(dirRoot, "AreaWarning", 0, 0f);
                SkillPrefabField.ApplyInstantiateBinding(dirData, dirBinding);
                dirData.IntValues[0] = (int)AreaWarningAction.FacingMode.OriginForward;
                dirData.IntValues[1] = (int)AreaWarningAction.ShapeMode.Rectangle;
                dirData.FloatValues[4] = 12f;   // length 12m
                dirData.FloatValues[6] = 4f;    // width 4m
                dirData.FloatValues[8] = 0.35f; // 0.35s duration
                SkillPresentationTargets.SetRuleMode(dirData, true);
                dirData.selectionRules.sceneEnemies = true;
                dirData.selectionRules.maxTargets = 2;

                ExecuteConfiguredWarning(dirRoot, dirData, casterActor.mData, enemyA.mData);

                await WaitUntil(() =>
                {
                    var slots = FindWarningSlots(dirData.Uid);
                    return slots.Length == 2 && slots.All(s => s.transform.childCount > 0);
                }, "等待异步模式为 2 个规则目标完成预警加载与实例化");

                foreach (var rectSlot in FindWarningSlots(dirData.Uid))
                    Require(Vector3.Distance(rectSlot.transform.localScale, new Vector3(4f, 1f, 12f)) < 0.01f, "矩形预警世界缩放应为 (宽4, 1, 长12)");

                await WaitUntil(() => FindWarningSlots(dirData.Uid).Length == 0, "等待异步矩形预警到时自动销毁并归还引用");

                // 4) Full CombatDamage.TryCastSkill end-to-end blank skill trial (WaitTime > 0)
                var castSkill = ScriptableObject.CreateInstance<OriginalSkillGraph>();
                castSkill.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                var castWarnNode = SkillWorkbench.AddConfiguredAction(castSkill.RootSet, "AreaWarning", 0, 0.05f);
                SkillPrefabField.ApplyInstantiateBinding(castWarnNode, coneBinding);
                castWarnNode.FloatValues[4] = 10f;
                castWarnNode.FloatValues[5] = 90f;
                castWarnNode.FloatValues[8] = 0.25f;
                castSkill.InvalidateCompiledGraph();

                var emitterGo = new GameObject("AreaWarningCastEmitter");
                var emitter = emitterGo.AddComponent<CombatDamage>();
                emitter.mGraph = castSkill;
                Require(emitter.TryCastSkill(casterActor.mData, enemyA.mData), "CombatDamage.TryCastSkill 完整施放含 AreaWarning 的技能失败");
                await WaitUntil(() => FindWarningSlots(castWarnNode.Uid).Length == 1, "等待 TryCastSkill 延迟 0.05s 触发范围预警");
                await WaitUntil(() => FindWarningSlots(castWarnNode.Uid).Length == 0, "等待 TryCastSkill 范围预警自然到期归还");
                UnityEngine.Object.Destroy(emitterGo);
                UnityEngine.Object.Destroy(castSkill);
                await Task.Yield();

                int deltaLoaderRefs = Mathf.Max(0, TotalLoaderResMapEntries() - baselineLoaderRefs);
                int pendingAsync = PendingAsyncTargetCount();
                int activeWarningSlots = CountRemainingWarningSlots();
                int leakedRefs = deltaLoaderRefs + pendingAsync + activeWarningSlots;
                Require(leakedRefs == 0, $"存在未归还的预警 Prefab 引用计数：resMapDelta={deltaLoaderRefs}, pendingAsync={pendingAsync}, slots={activeWarningSlots}");

                Debug.Log($"AREA_WARNING_REGRESSION PASS assertions={assertions} leakedRefCounts={leakedRefs}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorApplication.Exit(1);
            }
            finally
            {
                GameSkillPaths.SetPresentationLoadModeOverride(null);
                if (profile) profile.presentationLoadMode = savedMode;
            }
        }

        private static void ExecuteConfiguredWarning(Root rootSet, Action authoredNode, Entity dealer, Entity target)
        {
            var compiledRoot = new CombatRoot().InitRoot(rootSet);
            var rt = new GraphRuntimeState();
            compiledRoot.InitRuntimeState(ref rt);
            rt.RootState.SetInvolvedEntity("Dealer", dealer);
            rt.RootState.SetInvolvedEntity("Target", target);
            rt = rt.ForCast(dealer);
            var compiledAction = compiledRoot.NodeDic[authoredNode.Uid];
            compiledRoot.ExecuteAction(compiledAction, rt);
        }

        private static int TotalLoaderResMapEntries()
        {
            var field = typeof(BaseResLoader).GetField("m_ResMap", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null) throw new InvalidOperationException("BaseResLoader.m_ResMap 反射失败。");
            int total = 0;
            foreach (var loader in UnityEngine.Object.FindObjectsOfType<BaseResLoaderAsyncMono>(true))
            {
                if (loader && field.GetValue(loader) is ICollection map)
                    total += map.Count;
            }
            return total;
        }

        private static int PendingAsyncTargetCount()
        {
            var field = typeof(BaseResLoaderAsyncMono).GetField("m_LoadingList", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null) throw new InvalidOperationException("BaseResLoaderAsyncMono.m_LoadingList 反射失败。");
            int total = 0;
            foreach (var loader in UnityEngine.Object.FindObjectsOfType<BaseResLoaderAsyncMono>(true))
            {
                if (loader && field.GetValue(loader) is ICollection list)
                    total += list.Count;
            }
            return total;
        }

        private static int CountRemainingWarningSlots() =>
            UnityEngine.Object.FindObjectsOfType<SkillOwnedPrefabSlot>(true)
                .Count(s => s && s.name.StartsWith("技能范围预警_", StringComparison.Ordinal));

        private static SkillOwnedPrefabSlot[] FindWarningSlots(string uid) =>
            UnityEngine.Object.FindObjectsOfType<SkillOwnedPrefabSlot>(false)
                .Where(s => s && s.name == "技能范围预警_" + uid)
                .ToArray();

        private static EntityComponent SpawnActor(string uid, Vector3 pos, string stableId)
        {
            var go = new GameObject(stableId);
            go.SetActive(false);
            go.transform.position = pos;
            var actor = go.AddComponent<EntityComponent>();
            actor.uid = uid;
            go.SetActive(true);
            actor.AvailableForInteraction = true;
            actor.mData.CombatInstanceId = stableId;
            actor.mData.SetAttributeValue("hp", 500);
            actor.mData.SetAttributeValue("chp", 500);
            return actor;
        }

        private static async Task WaitUntil(Func<bool> predicate, string detail, double timeoutSeconds = 8d)
        {
            double deadline = EditorApplication.timeSinceStartup + timeoutSeconds;
            while (!predicate())
            {
                if (EditorApplication.timeSinceStartup > deadline)
                    throw new TimeoutException("等待超时：" + detail);
                await Task.Yield();
            }
        }
    }
}
