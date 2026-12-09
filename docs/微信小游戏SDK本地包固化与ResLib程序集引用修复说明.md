# 微信小游戏 SDK 本地包固化与 ResLib 程序集引用修复说明

## 1. 报错现象

切换目标平台到 `WeixinMiniGame`（激活 `UNITY_WEIXINMINIGAME` 宏）后，控制台出现 3 处 `CS0246` 编译错误：

- `Assets/3rd/ResLib/AssetLoader.cs(35,7): error CS0246: The type or namespace name 'WeChatWASM' could not be found`
- `Assets/3rd/ResLib/MiniGame/MiniGame_ResProxy.cs(12,7): error CS0246: The type or namespace name 'WeChatWASM' could not be found`
- `Assets/3rd/ResLib/TaskList.cs(14,7): error CS0246: The type or namespace name 'WeChatWASM' could not be found`

---

## 2. 三层根因定位

1. **团结引擎 `1.9.3` 小游戏子平台位掩码未开启导致 `com.qq.weixin.minigame` 被引擎底层屏蔽**：
   - `UnityEditor.PlayerSettings.MiniGame` 以位掩码形式在 `ProjectSettings/ProjectSettings.asset` 的 `activeSubplatform` 字段保存当前启用的小游戏子平台（`MiniGameBuildSubtarget.WeChat = 0` 对应位 `1 << 0 = 1`）。
   - 此前手工向 `Packages/manifest.json` 写入 `com.qq.weixin.minigame` 时，`ProjectSettings.asset` 中 `activeSubplatform` 仍为 `0`（即 `MiniGameBuildSubtarget.Unknown`），导致团结引擎 `PackageManager::PackageAssets::ResolveBlockedPackages` 在包解析完成后始终把 `com.qq.weixin.minigame` 拦截在编译链外（`Editor.log` 中已注册包从 30 个降为 29 个，`Wx.dll` 与 `wx-runtime-editor.dll` 均未挂载）。
2. **Git URL 包依赖外部 `git.exe` 与 GitHub 网络，不利于离线及 `BuildGraph` 独立发布工程（`outPath/Proj`）复用**：
   - 原 `Packages/manifest.json` 指向 `https://github.com/wechat-miniprogram/minigame-tuanjie-transform-sdk.git`，在无全局 `git.exe` 或离线构建 `Proj` 时存在解析风险。
3. **`ResLib.Runtime.asmdef` 缺少对微信 SDK 运行时程序集 `"Wx"` 的引用**：
   - 拆分三层 `.asmdef` 时在 `Win64` 平台下未激活 `UNITY_WEIXINMINIGAME`；`MiniGame_ResProxy.cs` 在真机 `#if UNITY_WEIXINMINIGAME && !UNITY_EDITOR` 分支调用了 `WX.GetCachePath` / `WX.RemoveFile` / `WX.CleanAllFileCache`（定义于 `WxWasmSDKRuntime.asmdef` 编译出的 `Wx` 程序集中），需在 `ResLib.Runtime.asmdef` 显式引用 `"Wx"`。

---

## 3. 修改内容

1. **内嵌固化微信小游戏 SDK**：
   - 将 `com.qq.weixin.minigame`（commit `915d4bf4f6`，共 650 个文件）固化到 `Packages/com.qq.weixin.minigame/`。
   - `Packages/manifest.json` 与 `Packages/packages-lock.json` 更新为 `"file:com.qq.weixin.minigame"`（`embedded`），摆脱对系统 `git.exe` 与外网的依赖，同时让 `ABProjectPublisher.PreparePackages` 发布 `outPath/Proj` 时自动离线复制该本地包。
2. **启用微信小游戏子平台位掩码**：
   - `ProjectSettings/ProjectSettings.asset` 第 785 行 `activeSubplatform: 0` 更新为 `activeSubplatform: 1`（`1 << MiniGameBuildSubtarget.WeChat`）。
3. **补齐 `ResLib.Runtime.asmdef` 程序集引用**：
   - `Assets/3rd/ResLib/ResLib.Runtime.asmdef` 的 `"references"` 增加 `"Wx"`（`0` 业务 `.cs` 代码改动）。

---

## 4. 隔离双平台编译验收与附带发现

在独立镜像工程 `%TEMP%\ABGraphValidation-WxSdkCheck` 中分别启动团结 `2022.3.62t11` 无头验收（验收后已清理临时目录）：

- **`WeixinMiniGame` 编辑器模式**：`Registered 30 packages`（`com.qq.weixin.minigame` 作为 `Embedded` 正常挂载，`activeSubplatform=WeChat`），`Wx`、`WxEditor`、`ResLib.Runtime`、`ResLib.Editor`、`ResLib.BuildGraph.Editor` 全部 `0 error` 编译加载通过。
- **`Win64` 编辑器模式**：`Registered 30 packages`，`WIN64_EXIT=0`，全工程编译 `0 error`。
- **微信小游戏真机 Player（非 Editor）脚本编译**：
  - 使用 `PlayerBuildInterface.CompilePlayerScripts(BuildTarget.WeixinMiniGame)` 验证真机非编辑器编译：已同步将 `Assets/CombatFramework/SkillWorkbench/Runtime/Preview/OriginalSkillWebBattle.cs` 第 88 行 `WebGLInput.captureAllKeyboardInput = false;` 的宏收紧为 `#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME`（避免微信小游戏真机编译找不到 `WebGLInput`），全量真机脚本（含 `ResLib.Runtime.dll` `_USE_WX` 分支与 `CombatFramework.Runtime.dll`）`0 error` 编译通过。
