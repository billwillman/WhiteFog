using System;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    internal sealed class ABFieldHelpWindow : EditorWindow
    {
        static ABFieldHelpWindow current;
        [SerializeField] string fieldTitle;
        [SerializeField] string explanation;
        Vector2 scroll;
        double copiedFeedbackUntil;
        GUIStyle selectableBodyStyle;

        internal static string LastOpenedTitle { get; private set; }
        internal static string LastOpenedText { get; private set; }

        internal static void Open(string title, string text)
        {
            LastOpenedTitle = title ?? "";
            LastOpenedText = text ?? "";
            if (Application.isBatchMode) return;

            bool create = !current;
            var window = create ? CreateInstance<ABFieldHelpWindow>() : current;
            window.fieldTitle = title;
            window.explanation = text;
            window.scroll = Vector2.zero;
            window.copiedFeedbackUntil = 0;
            bool longText = text != null && text.Length > 160;
            float width = longText ? 580f : 440f;
            float height = longText ? 430f : 230f;
            if (create)
            {
                window.titleContent = new GUIContent("AB 打包设置说明");
                window.minSize = new Vector2(380, 190);
                var center = focusedWindow ? focusedWindow.position.center : new Vector2(460, 340);
                window.position = new Rect(center.x - width * 0.5f, center.y - height * 0.5f, width, height);
                window.ShowUtility();
            }
            else if (longText && (window.position.width < 540f || window.position.height < 380f))
            {
                var pos = window.position;
                window.position = new Rect(pos.x, pos.y, Mathf.Max(pos.width, width), Mathf.Max(pos.height, height));
                window.Focus();
            }
            else
            {
                window.Focus();
            }
            window.Repaint();
        }

        void OnEnable() => current = this;

        void OnGUI()
        {
            string body = explanation ?? "";
            if (selectableBodyStyle == null)
            {
                selectableBodyStyle = new GUIStyle(EditorStyles.textArea)
                {
                    wordWrap = true,
                    richText = false,
                    padding = new RectOffset(8, 8, 8, 8)
                };
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.inspectorDefaultMargins))
            {
                EditorGUILayout.Space(4);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(fieldTitle ?? "", EditorStyles.boldLabel);
                    bool showCopied = EditorApplication.timeSinceStartup < copiedFeedbackUntil;
                    if (GUILayout.Button(showCopied ? "✓ 已复制" : "复制全文", EditorStyles.miniButton, GUILayout.Width(72)))
                    {
                        EditorGUIUtility.systemCopyBuffer = body;
                        copiedFeedbackUntil = EditorApplication.timeSinceStartup + 1.5;
                    }
                }
                EditorGUILayout.LabelField("只读说明：可直接鼠标划选网址或任意文字按 Ctrl+C 复制（内容不可修改）。", EditorStyles.miniLabel);
                EditorGUILayout.Space(4);

                using (var view = new EditorGUILayout.ScrollViewScope(scroll))
                {
                    scroll = view.scrollPosition;
                    float availWidth = Mathf.Max(200f, position.width - 42f);
                    float bodyHeight = Mathf.Max(80f, selectableBodyStyle.CalcHeight(new GUIContent(body), availWidth) + 14f);
                    EditorGUILayout.SelectableLabel(body, selectableBodyStyle, GUILayout.Height(bodyHeight));
                }
                EditorGUILayout.Space(4);
            }
        }
    }

    internal static class ABFieldHelp
    {
        public const float ButtonWidth = 22f;
        static readonly GUIContent Icon = new GUIContent("?", "点击查看此项规则与设置的详细中文说明");
        static readonly GUILayoutOption WidthOpt = GUILayout.Width(ButtonWidth);

        internal static void Button(string title, string text)
        {
            var rect = GUILayoutUtility.GetRect(ButtonWidth, EditorGUIUtility.singleLineHeight, WidthOpt);
            Button(rect, title, text);
        }

        internal static void Button(Rect rect, string title, string text)
        {
            bool prevEnabled = GUI.enabled;
            bool prevChanged = GUI.changed;
            GUI.enabled = true;
            bool clicked = GUI.Button(rect, Icon, EditorStyles.miniButton);
            GUI.enabled = prevEnabled;
            GUI.changed = prevChanged;
            if (clicked)
                EditorApplication.delayCall += () => ABFieldHelpWindow.Open(title, text);
        }

        internal static void HeaderWithHelp(string title, string helpTitle, string helpText)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                Button(helpTitle ?? title, helpText);
            }
        }

        internal static void LabelWithHelp(string label, string helpTitle, string helpText)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label);
                Button(helpTitle ?? label, helpText);
            }
        }

        internal static int Popup(string label, int selectedIndex, string[] displayedOptions, string helpText)
        {
            using (new Row(label, helpText))
                return EditorGUILayout.Popup(label, selectedIndex, displayedOptions);
        }

        internal static int PopupNoLabel(int selectedIndex, string[] displayedOptions, string helpTitle, string helpText)
        {
            using (new Row(helpTitle, helpText))
                return EditorGUILayout.Popup(selectedIndex, displayedOptions);
        }

        internal static Enum EnumPopup(string label, Enum selected, string helpText)
        {
            using (new Row(label, helpText))
                return EditorGUILayout.EnumPopup(label, selected);
        }

        internal static bool Toggle(string label, bool value, string helpText)
        {
            using (new Row(label, helpText))
                return EditorGUILayout.Toggle(label, value);
        }

        internal static string TextField(string label, string value, string helpText)
        {
            using (new Row(label, helpText))
                return EditorGUILayout.TextField(label, value);
        }

        internal static int IntField(string label, int value, string helpText)
        {
            using (new Row(label, helpText))
                return EditorGUILayout.IntField(label, value);
        }

        internal static int IntFieldNoLabel(int value, string helpTitle, string helpText)
        {
            using (new Row(helpTitle, helpText))
                return EditorGUILayout.IntField(value);
        }

        internal static int IntSlider(string label, int value, int leftValue, int rightValue, string helpText)
        {
            using (new Row(label, helpText))
                return EditorGUILayout.IntSlider(label, value, leftValue, rightValue);
        }

        internal static float FloatField(string label, float value, string helpText)
        {
            using (new Row(label, helpText))
                return EditorGUILayout.FloatField(label, value);
        }

        internal static UnityEngine.Object ObjectField(string label, UnityEngine.Object obj, Type objType, bool allowSceneObjects, string helpText)
        {
            using (new Row(label, helpText))
                return EditorGUILayout.ObjectField(label, obj, objType, allowSceneObjects);
        }

        internal readonly struct Row : IDisposable
        {
            readonly string title;
            readonly string text;

            internal Row(string title, string text)
            {
                this.title = title;
                this.text = text;
                EditorGUILayout.BeginHorizontal();
            }

            public void Dispose()
            {
                Button(title, text);
                EditorGUILayout.EndHorizontal();
            }
        }
    }

    internal static class ABHelpTexts
    {
        internal const string DeliveryMode =
            "决定工程 AssetBundle 的本地随包范围与远端 CDN 热更结构：\n\n" +
            "1. 单包全量模式（FullLocal）\n" +
            "• 画布只有 1 个输出节点；全部 AB 与完整 AssetBundles.xml 均放入本地 StreamingAssets/<Platform>/。\n" +
            "• 适合离线 Demo、单机全量整包验证。\n\n" +
            "2. App 二段式（首包 + 二次下载，适用于 APK / IPA / PC）\n" +
            "• 画布固定 2 个角色输出节点：【首包输出 (StreamingAssets)】与【二次下载输出 (CDN热更)】。\n" +
            "• 本地 StreamingAssets/<Platform>/ 包含：完整 AssetBundles.xml + 首包 AB（含被首包引用的共享依赖自动提权）+ 固定文件名 fileList.txt + version.txt。\n" +
            "• 远端 CDN（outPath/<版本号>/）包含：完整 AssetBundles.xml + 全部 AB + 权威总表 <masterFileListMd5>.txt + version.txt。\n" +
            "• 进入游戏登录完调用 AutoUpdateMgr.Instance.StartAutoUpdate(cdnUrl) 即可完成二次差量热更与过期缓存淘汰。\n\n" +
            "3. 微信小游戏三段式（首包 + 二次下载 + 边玩边下，强绑定 WeixinMiniGame）\n" +
            "• 画布固定 3 个角色输出节点：【首包输出 (首次进入)】【二次下载输出 (登录/章节)】【边玩边下输出 (CDN按需)】。\n" +
            "• 本地 StreamingAssets/MiniGame/ 内 AB 全部置空，不占微信代码包体积。\n" +
            "• 【CDN 上传只需顶层 version.txt + ab/】：全部 AB、AssetBundles.xml 索引以及单张权威总表 <masterFileListMd5>.txt 均按内容 MD5 统一放入不带版本号的公共目录 outPath/ab/（跨版本未改动的 AB 100% 命中微信本地 __GAME_FILE_CACHE 零重下），顶层仅需 1 个 outPath/version.txt 指向当前版本与总表 MD5，不再生成也不需要上传 outPath/<版本号>/ 子目录。\n" +
            "• 支持任意 AB 在后续版本跨三段随时挪动连线，并支持按章节（如 chapter2）分时机触发二次下载。";

        internal const string TargetPlatform =
            "指定本次构建 AssetBundle 的目标运行平台：\n\n" +
            "• 平台对应子目录：Windows / Mac / Linux / Android / IOS / WebGL / MiniGame。\n" +
            "• 微信小游戏三段式模式下该项会自动锁定为 WeixinMiniGame，防止误用其他平台格式出包。\n" +
            "• 正式点击构建前，需保证 Unity Build Settings 当前激活平台与此处一致（工具不会偷偷后台切工程平台，面板提供一键切换按钮）。";

        internal const string OnDemandWarnMB =
            "微信小游戏【边玩边下（Tier 3）】单包黄色告警阈值（单位 MiB，默认 2.0 MiB）：\n\n" +
            "• 边玩边下的 AB 是在玩家战斗、切界面或触发特效瞬间实时走网络拉取的。\n" +
            "• 单个 AB 若超过 2 MiB，在 4G / 弱网环境下极易造成明显掉帧、技能特效晚到或界面卡顿。\n" +
            "• 触发后会在：① 画布对应【分包规则】节点显示黄色徽标、②【资源明细 / 校验】页顶部汇总并支持一键定位节点、③ 正式构建后按真实压缩字节再次核对并写入 Warnings.txt 与 DeliveryTiers.tsv。";

        internal const string OnDemandErrorMB =
            "微信小游戏【边玩边下（Tier 3）】单包严重超限阈值（单位 MiB，默认 5.0 MiB）：\n\n" +
            "• 单个按需下载 AB 达到或超过该体积时升级为红色严重超限告警，列出包内体积最大的前 3 个源资源文件。\n" +
            "• 建议处理方式：将该分包规则改为【单文件一个 AB】/【每目录一个 AB】/【每 N 个资源一个 AB】拆细颗粒度，或将重型公共包移入【二次下载输出】。";

        internal const string BlockOversizeOnDemand =
            "开启后，只要【边玩边下输出】中存在达到或超过【严重超限阈值】的超大 AB 包，预览校验会标记为阻断错误，正式构建将直接拦截报错，防止误把几十兆的大合包发到线上导致小游戏卡死。";

        internal const string Compression =
            "AssetBundle 压缩算法选择：\n\n" +
            "• Lz4（推荐默认）：按块压缩（Chunk-based），支持流式随机解压加载，内存占用低、解压快，APK / IPA / PC / WebGL / 微信小游戏全平台通用。\n" +
            "• Lzma：整包高压缩率，但加载时必须整包解压到内存，WebGL 与微信小游戏平台明确禁止使用 Lzma。\n" +
            "• Uncompressed：不压缩，包体最大，仅特殊调试场景使用。";

        internal const string IncrementalBundles =
            "复用 Library/ABBuild 下的 Unity 增量 AB 缓存与 outPath/.manifest_<版本> 历史 Manifest：\n\n" +
            "• 开启（推荐）：仅重新打包内容或依赖发生变化的 AB，大幅缩短日常迭代构建耗时；当 outPath 已存在同版本产物时，会弹窗提醒并支持直接在该版本上继续做增量 AB 打包（同时自动更新 .manifest_<版本>）；即使清理过 Library，也会自动从 outPath/.manifest_<版本> 与已有 AB 目录回填增量基线。\n" +
            "• 关闭：每次在全新临时目录从零全量构建全部 AB（若目标版本目录已存在则会拦截防误覆盖）。";

        internal const string FileIoConcurrency =
            "文件复制与 MD5 哈希计算阶段的最大并行线程数（1 ~ 8）：\n\n" +
            "• Unity 的 AssetDatabase 查询与 BuildPipeline.BuildAssetBundles 始终严格运行在主线程；此滑条仅控制纯磁盘文件拷贝与哈希校验并发度。\n" +
            "• NVMe / SSD 建议保持 2 ~ 4；机械硬盘或网络盘建议设为 1。";

        internal const string OutputRoot =
            "AB 构建与 CDN 产物的输出根目录（相对工程根目录）：\n\n" +
            "• 为保护工程资产安全，仅允许填写 outPath、BuildOutput 或它们的子目录（绝不允许指向 Assets/ 内部或包含符号链接跳转）。\n" +
            "• App 二段式产物结构：outPath/version.txt + outPath/<版本号>/<contentMd5>。\n" +
            "• 微信小游戏三段式产物结构（极简 CDN）：只需上传顶层 outPath/version.txt + outPath/ab/ 目录（内含全部 <contentMd5> AB 包、AssetBundles.xml 索引与 <masterFileListMd5>.txt 资源总表，不生成也无需上传 <版本号>/ 子目录；.manifest_<版本号> 仅本地增量对比留存，无需上传）。";

        internal const string UseProjectVersion =
            "是否直接从工程根目录的 buildVersion.cfg 读取版本号：\n\n" +
            "• 开启：自动读取工程根目录 buildVersion.cfg（格式为「当前版本;上一版本」，如 1.002;1.001；文件不存在时默认 1.000）。\n" +
            "• 关闭：由下方【资源版本】输入框手工指定本次构建输出的版本号（如 1.100）。";

        internal const string ReleaseVersion =
            "本次发布输出的资源版本号（例如 1.000、1.100、2026.12.09）：\n\n" +
            "• 仅允许字母、数字、点号、下划线与短横线，且不能以点号结尾，也不能使用 ab、StreamingAssets、Proj 等保留目录名。\n" +
            "• 若目标版本已存在：开启【复用 AB 增量缓存】时会弹窗提醒并允许直接在该版本上增量更新 AB 与 .manifest_<版本号>；未开启增量缓存或生成独立 Proj 工程时，则需修改版本号或在发布面板执行归档重发。";

        internal const string LoginCollection =
            "PlayMode 登录界面必需 AB 自动收集与防误删锁定机制：\n\n" +
            "1. 为什么锁定到【首包输出】？\n" +
            "• 无论是 App 离线装包启动，还是微信小游戏跑完首包 Loading 条后打开登录界面，登录界面本身用到的 UI、图集、字体、配置与音效都必须在【首包输出】就位，否则打开登录界面时会出现缺包报错或黑屏（登录完点进入游戏后才跑二次下载）。\n\n" +
            "2. 如何使用？\n" +
            "• 点击【▶ 运行登录界面收集必需 AB】（工具会自动进入 PlayMode 或在当前运行态开始采样），在 Game 窗口正常走完登录界面展示，退出 PlayMode 或点【⏹ 立即写入锁定节点】。\n" +
            "• 工具会自动生成带金色锁定标识的【登录收集·首包必需】输入与分包节点，固定连入【首包输出】。\n\n" +
            "3. 自动去重与防误删保护：\n" +
            "• 若收集到的某个文件同时位于你配置的其他大目录节点（如整个 UI 目录连在边玩边下）中，预览与打包会自动让【登录收集锁定节点】优先接管该文件，并从普通目录包中自动去重跳过，绝不会报重复命中错误。\n" +
            "• 你可以自由添加其他自定义首包节点，但收集锁定的节点、连线和资源条目禁止手动删除、断连或降级到二次下载/边玩边下；若登录界面改版剔除了旧资源，点击【▶ 重新运行登录收集（刷新锁定列表）】即可自动更新。";

        internal const string NodeTitle =
            "画布与列表里显示的节点备注名称：\n\n" +
            "• 仅用于可视化阅读与搜索定位，不会改变资源路径或单文件 AB 的加载地址（合包模式的包名由【逻辑分组名】控制）。\n" +
            "• 系统固定的阶段输出节点（首包 / 二次下载 / 边玩边下）与登录收集锁定节点名称受保护只读。";

        internal const string SourceRecursive =
            "控制【资源输入】节点收集目录时的扫描深度（注意：仅决定“收集哪些文件”，不决定“怎么合包”）：\n\n" +
            "• 开启（默认）：扫描所选目录及其底下所有层级的子目录资源。\n" +
            "• 关闭：只收集所选目录第一层的直属资源文件，忽略所有子文件夹里的内容。\n" +
            "• 单独拖入的具体文件不受此开关影响，始终会被收集。";

        internal const string SourceAddObject =
            "向当前【资源输入】节点添加 Assets/ 下的文件夹或具体资源文件：\n\n" +
            "• 自动跳过脚本（.cs / .dll / .asmdef）、Editor 目录下的编辑器专用资产及 StreamingAssets。\n" +
            "• 也可以在 Unity Project 窗口多选多个目录/文件后，点击下方【加入 Project 当前选择】一键批量填入。";

        internal const string FilterExtensions =
            "按文件后缀白名单筛选上游流入的资源（逗号、分号或空格分隔，不区分大小写，可带或不带点号）：\n\n" +
            "• 示例：prefab, mat, png 或 .playable,.asset\n" +
            "• 留空表示不限制文件扩展名。\n" +
            "• 注意：筛选只针对显式入口资源；如果某个保留下来的 Prefab 引用了一张被排除的贴图，该贴图仍会按依赖规则自动独立补包，保证运行时绝不丢材质/贴图。";

        internal const string FilterInclude =
            "按完整项目路径（Assets/...）做通配符白名单匹配：\n\n" +
            "• 支持 *（任意字符，含斜杠）与 ?（单个字符），多条规则用分号 ; 分隔。\n" +
            "• 默认 * 表示保留全部。\n" +
            "• 示例：Assets/Resources/宗师之上/逻辑资源/*;Assets/Resources/逻辑资源/Common/*";

        internal const string FilterExclude =
            "按完整项目路径（Assets/...）做通配符黑名单剔除（优先级高于【包含路径】）：\n\n" +
            "• 支持 * 与 ?，多条规则用分号 ; 分隔。\n" +
            "• 示例：*/Test/*;*/Preview/*;*.unity;*.scene\n" +
            "• 常用于把某个大目录里的测试子目录、废弃备份或场景文件从当前分包分支里剔除出去。";

        internal const string PackOutputTarget =
            "指定该【分包规则】产出的 AB 归属到哪个交付阶段输出节点：\n\n" +
            "• 首包输出：首屏启动 / 登录界面即需就位的核心资源。\n" +
            "• 二次下载输出：登录完成后（或指定章节触发时）通过 AutoUpdate 批量预下载的资源。\n" +
            "• 边玩边下输出（小游戏三段式）：游戏运行过程中按需从 CDN 拉取并缓存的资源。\n\n" +
            "【自动依赖提权保护】：如果连接在【边玩边下】或【二次下载】的某个包，被【首包】里的资源直接或间接依赖，工具会在预览与打包时自动将它提权到【首包】（并在校验页提示提权原因），绝不会出现首包启动缺依赖的情况。";

        internal const string PackDownloadGroup =
            "小游戏三段式下【二次下载输出】的分阶段/分章节标签（仅允许字母、数字、下划线和短横线）：\n\n" +
            "• 留空或填 base（默认）：玩家登录完成后调用 AutoUpdateMgr.Instance.StartAutoUpdate(cdnUrl) 时立即下载。\n" +
            "• 填写自定义章节名（例如 chapter2、chapter3、raid_boss）：首次登录完不会下载这些包，从而大幅降低首次进主城的等待体积；当游戏推进到对应时机在外部调用 AutoUpdateMgr.Instance.StartGroupAutoUpdate(\"chapter2\", cdnUrl) 时才触发下载。\n" +
            "• 【自动热更记忆】：一旦玩家触发解锁过 chapter2，本地会自动持久化记录；后续发新版本（如 v1.2）时，该玩家登录跑普通 StartAutoUpdate 就会自动把已解锁的 chapter2 纳入差异更新，而未解锁的 chapter3 继续跳过！";

        internal const string PackModeAll =
            "决定上游流入的资源如何划分成具体的 AssetBundle 文件（共 5 种规则）：\n\n" +
            "1. 单文件一个 AB（PerAsset）\n" +
            "• 每个资源独立打成 1 个 AB，包名严格由资源自身路径决定。\n" +
            "• 优点：热更颗粒度最细；在三段式下把节点从【首包】改连到【边玩边下】时，AB 包名与内容 MD5 100% 不变。\n\n" +
            "2. 每目录一个 AB（仅直属资源，子目录独立）（PerDirectory）\n" +
            "• 按资源所在的“最深层直接父文件夹”分包：同一个文件夹下的直属文件合为 1 个 AB，但它的子文件夹不会混进来，而是各自独立打成子文件夹自己的 AB。\n\n" +
            "3. 集合合为一个 AB（Together）\n" +
            "• 把流入当前分包节点的全部资源（无论来自多少个子目录）统统合并打成 1 个 AB 包（包名由【逻辑分组名】决定）。\n\n" +
            "4. 每 N 个资源一个 AB（ByCount）\n" +
            "• 将流入的全部资源按完整路径字母升序排列，每满 N 个打成 1 个 AB（__batch_0001、__batch_0002…，尾包可少于 N 个）。\n\n" +
            "5. 每个一级子目录一个 AB（省节点）（PerSubdirectory）\n" +
            "• 【强烈推荐用于多子模块大目录】：只需 1 个父目录输入节点 →（可选 1 个过滤节点）→ 1 个分包节点！\n" +
            "• 父目录（如 Assets/Resources/逻辑资源）下的每个一级子目录（如 Common、Demo、Presets、选目标规则）各自独立打成 1 个 AB 包：\n" +
            "  - 开启【递归包含子目录内资产】（默认）：Common 底下的所有二、三级子孙文件夹资产全部归入 Common 这 1 个 AB 包，不再拆碎！后续在父目录下新增一级子文件夹也会自动独立出包，无需再改打包图。\n" +
            "  - 关闭【递归包含子目录内资产】：每个一级子目录只打其第一层的直属资产为 1 个 AB，跳过更深层的二、三级孙子目录。\n" +
            "  - 若父目录根下自身也有散落的直属文件，会单独打成父目录直属包，不会与任何一级子目录混包。";

        internal const string PackSubdirectoryRecursive =
            "仅在【每个一级子目录一个 AB（省节点）】模式下生效：\n\n" +
            "• 开启（默认）：每个一级子文件夹（例如 Root/Demo）连同它内部所有二、三级子孙文件夹（如 Root/Demo/Data/Hero.asset）统统合并打进 Root/Demo 这 1 个 AB 包。\n" +
            "• 关闭：每个一级子文件夹只打包它自己第一层的直属文件（如 Root/Demo/Config.asset），跳过更深层孙子文件夹里的资产。\n" +
            "• 注意：上游【资源输入】节点需保持开启【递归扫描子目录】，才能把子文件夹里的资产送入当前分包节点（若上游未开启，面板会提供一键开启按钮）。";

        internal const string PackAssetsPerBundle =
            "【每 N 个资源一个 AB】模式下每个分包容纳的资源数量上限 N（必须 > 0）：\n\n" +
            "• 上游资源按完整路径升序固定排序后每 N 个切一包，保证相同目录内容多次打包切分结果稳定。\n" +
            "• 尾包允许少于 N 个；自动提取的外部公共依赖独立成包，不占用这里的 N 名额。";

        internal const string PackUpstreamScan =
            "汇总显示当前【分包规则】上游连接的所有【资源输入】节点的【递归扫描子目录】开关状态：\n\n" +
            "• 很多人容易把“输入节点的递归收集”和“分包节点的按目录分包”搞混，这里直接把上游所有输入的递归状态列出来方便核对。\n" +
            "• 如需修改某个目录是否递归包含子文件夹，请点击画布上对应的上游【资源输入】节点修改其【递归扫描子目录】开关。";

        internal const string PackBundleName =
            "合包模式下的逻辑分组名 / 包名标识：\n\n" +
            "• 默认自动取上游第一个所选目录的名称，无需手填。\n" +
            "• 在【集合合为一个 AB】与【每 N 个资源一个 AB】下，它决定生成的 AB 包名；两个不同的分包节点不能使用相同的逻辑分组名（否则预览会提示冲突）。\n" +
            "• 在【每目录一个 AB】下，每个子目录依然按各自目录路径独立出包，不会因为共用一个逻辑分组名而被合并成一包；但如果两个不同分包节点都选了按目录分包且扫到了同一个目录，可通过不同逻辑分组名区分校验。\n" +
            "• 手动修改后会锁定为自定义名称；点击【恢复使用所选目录名】即可恢复自动跟随。";

        internal const string OutputNodeRole =
            "【校验 / 构建输出】节点用于汇集各条分包分支并决定它们的交付阶段：\n\n" +
            "• 单包全量模式：唯一输出，全量进本地 StreamingAssets。\n" +
            "• App 二段式：2 个固定角色输出（首包 StreamingAssets + 二次下载 CDN）。\n" +
            "• 微信小游戏三段式：3 个固定角色输出（首包首次进入 + 二次下载登录/章节 + 边玩边下 CDN 按需）。\n" +
            "• 点击下方【批量断开 / 删除接入路径…】可在列表中勾选多条分支一键断开或清理无用节点（不会删除工程里的源资源资产，且登录收集锁定分支受防误删保护）。";

        internal const string DirImportParent =
            "选择一个父级文件夹（例如 Assets/Resources/宗师之上/表现资源/特效），工具会扫描其下的子目录并批量生成【资源输入 →（可选过滤）→ 分包规则 → 阶段输出】节点连线，省去几十个子文件夹逐个手拖建节点的重复劳动。";

        internal const string DirImportRule =
            "选择批量导入的建图模板：\n\n" +
            "1. 每目录一个 AB（仅直属资源）\n" +
            "• 为每个含有直属有效资源的目录生成一条独立的「非递归输入 → 集合合为一包 → 目标输出」分支。\n" +
            "• 配合下方【递归扫描子目录】开关，可以把多级目录树里的每一层目录都拆成各自独立的单目录 AB，父目录绝不会把子目录文件吞进去。\n\n" +
            "2. 一级子目录分支（自定义规则）\n" +
            "• 只按父目录下的一级子文件夹拆分分支，并允许你自由指定每个一级子目录采用【单文件 / 每目录 / 整个一级子目录合为一包 / 每 N 个一包】，或者把所有新建输入统一连到画布上已有的某个过滤/分包节点。";

        internal const string DirImportOutputStage =
            "在二段式或三段式模式下，指定本次批量导入生成的所有分包分支默认连入哪个阶段输出节点（例如把所有角色皮肤/战斗特效子目录批量导入并连到【边玩边下输出】，或把公共 UI 子目录批量导入到【二次下载输出】）。";

        internal const string CommentBoxHelp =
            "UE 蓝图风格的 Comment 备注分组框（100% 视图组织元数据，绝不改变任何 AB 包名、哈希或增量缓存）：\n\n" +
            "1. 创建方式\n" +
            "• 在画布空白处按住鼠标左键拉框多选一批节点（或按住 Shift / Ctrl 点选多个节点），然后按快捷键【C】（或点击画布左上角【+ 备注框 (C)】、右键菜单），自动贴合所选节点外围生成备注框。\n" +
            "• 未选中任何节点时按【C】或右键【添加 / 备注分组框】，在鼠标位置创建空白备注框。\n" +
            "• 使用【导入目录规则】批量导入子目录时，勾选【自动生成备注分组框包裹】会自动将整批新节点框为一组。\n\n" +
            "2. 整组联动拖动与动态归组\n" +
            "• 按住备注框顶部【标题栏】拖动，所有中心点位于框内的节点（以及嵌套的小备注框）都会跟着整组平移。\n" +
            "• 拖动备注框【右下角斜纹手柄】可自由缩放尺寸；随时把其他节点拖进框内即自动加入联动，拖出框外即脱离该组。\n" +
            "• 若想单独微调框的位置而不移动内部节点，可在右侧或右键菜单临时关闭【拖动时带动框内节点】。\n\n" +
            "3. 安全删除与重新布局\n" +
            "• 选中备注框按【Delete】只删除备注框本身，框内的业务节点与连线 100% 保留。\n" +
            "• 点击左上角【重新布局】时，同一备注框内的分支会保持相邻聚拢，并自动重新贴合备注框包围盒。";
    }
}
