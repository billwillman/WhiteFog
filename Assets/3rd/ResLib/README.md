# ResLib

从 DarkClient 的 `Assets/3rd/ResLib` 迁入。包含 Resources 与 AssetBundle 加载、缓存和引用释放、异步请求、版本更新、打包和运行时监视。

## 编辑器入口

- 打开 `Tools → ResourceManager → AB 节点打包配置`，或双击 `BuildGraph/Editor/ABBuildGraph.asset`。
- Windows 和 WebGL 各有一份起始配置，包含资源输入、分包规则和构建输出。选择项目自己的资源后，先点「预览 / 校验」，再点「构建 AB」。
- 需要发布 Player 时，在「发布工程 / Player 出包」选择场景与产物名称。两个预设均使用当前工程内的 `outPath` 作为发布目录。
- 运行时有 `ResourceMgrMonitor` 组件，可在 Inspector 查看资源管理状态。

## 运行时接入

`ResourceMgr.Instance` 提供同步与异步资源接口。AssetBundle 路径、依赖索引和版本更新按调用方的发布配置初始化，Resources 模式用作本地加载。团结使用内置编译宏 `TUANJIE_1_0_OR_NEWER` 切到 UnityWebRequest，保留 WWW 模块供兼容分支使用。可选的小游戏和界面适配由对应平台与依赖条件启用。当前工程的技能加载走原有入口，迁入的程序集可供其他模块按需接入。

[AB 节点说明](BuildGraph/README.md)中带日期的验收段落记录的是源工具的历史。
