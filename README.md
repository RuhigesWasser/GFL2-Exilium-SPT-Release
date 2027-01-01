# 逃离塔科夫 · 追放 / GFL2 Exilium for SPT

**SPT 4.1.6 Demo R4** · Windows x64 · Unity Mono · BepInEx 5 · [MITNC-1.1](LICENSE)

[中文](#zh) · [English](#en) · [更新说明 / Changelog](CHANGELOG-R4.md) · [资产要求 / Assets](docs/assets.md) · [生成数据 / Generated data](docs/generated.md) · [第三方声明 / Notices](THIRD_PARTY.md)

<a id="zh"></a>
## 中文

本分支提供 SPT 4.1.6 Demo 的模组源码。舰桥、整备室、人形外观、战局渲染、表情语音、护航队伍和服务端逻辑均从源码构建。客户端使用 Mono 和 BepInEx 5。请使用同一版本的客户端和服务端。

### Demo R4

- 面向 SPT 4.1.6（Mono 客户端、BigBrain 1.5.0 与同版服务端）。支持 1–4 名护航可重复职业及 Lv.3 / Lv.5 全队等级切换，实装分职业战斗特性、专武弹道与操控加成、指挥官同职业去重被动、医疗战地救治与黑肢手术、脱战素体被动恢复及刀锋近战重做；主角默认外观回归男性指挥官并保留原版武器。
- 护航 AI 新增听觉感知与小队声源共享、失视重搜与分职业侧移绕行、多部位可见瞄准（躯干受阻时优先转打可见头部）、连续瞄准与近距响应、连续冲刺跟随与过门脱困、严格停火与单人指令锁定及按路径选人的互救系统，并修复空弹匣换弹后误判卡弹无法续射的问题。可选与匹配的 SAIN 4.5.1 协同适配，无 SAIN 时保留独立护航 AI，并兼容社区护航扩展模组。
- 舰桥新增原生 FXAA 抗锯齿与高画质档 1.25x 超采样（F12 即时开关），舰桥仓库下方新增「装备 / 任务 / 技能」独立快捷入口，整备室新增重播出场与人形检视按钮；联机队友外观本地选择器支持搜索、预览、换装以及「同步少前」/「原版外观」切换，仅在本机生效且不占用 AI 护航席位。
- 升级新版战局光照与配套 L1 光照包，改善各时段与室内外明暗及彩色灯光肤色，优化专武暗场光照对齐、舰桥视线、长发肩臂穿插、手部握持装填、倒地裁剪与舰桥特效清理；沿用 R3 艾莫号唱片机、曲库与默认音量。
- 战局指挥官语音跟随聊天音量，队友语音叠加 F12 倍率，新增 F12 自身脚步与队友脚步独立音量（不影响敌方脚步与 AI 听觉）；新增 13 套鞋靴声学配置与 15 条清音消耗品音效；保持中文界面与字幕并禁用中文配音，补全 Kaban / Reshala 英文语音字幕、局内语言切换同步及中英文界面/HUD/轮盘/F12 中文悬停提示。
- 服务端强化专武配装完整校验与安全回退，修复预装弹药重复、战后结算与英文结算邮件、Scav/转图/非房主联机大厅编队预览及跨图转移席位判定。完整条目请见[更新说明](CHANGELOG-R4.md)。
- 首次安装请保留 SPT 随附的 BepInEx 配置。若启动后仅显示原版主菜单，请检查 BepInEx 配置是否与当前 SPT 4.1.6 安装一致，确认 `BepInEx.cfg` 中的 `HideManagerGameObject` 与舰桥配置中的 `EnableBridgeOverhaul` 均为启用状态，并在 `BepInEx/LogOutput.log` 中核对是否同时出现 `Loaded Command Bridge` 与 `Command Bridge and HUD active` 两条记录（仅出现 `initialized` 只能说明插件已启动）。

**此前更新（R3 / P0–P3 与任务过滤）**

- 新生成的重复任务会排除已注册的护航专武及配件，避免要求上交或奖励玩家无法获取的物品。已有任务保持原样。
- 修复结算邮件重复、附件校验、互救遮挡和专武预览。调整装备显示、手影、战局亮度和自动喊话。整备室、敌方拟态和舰桥支持中英文人形检索。
- 外勤小队可选三级或五级，默认三级。更新队友走位和治疗、开局武器槽检查及清理指令的暂停与恢复。实验性离镜专武缓存默认关闭。
- 请配套构建客户端和服务端。下列 R3、R2 说明记录此前更新。

**Demo R3 · SAIN 视觉兼容修复**。当 SAIN 扫描期间敌人列表发生变化时，异常可能中断后续 AI 的视觉更新。[ExiliumVision416.dll](src/Vision/ExiliumVision416.cs) 只结束当前 AI 的本轮扫描，其他 AI 可以继续，受影响的 AI 在下一轮重试。阵营、视距和难度保持原样。

构建会将补丁放入 `BepInEx/plugins`，只保留一份。仅在追放、SPT 4.1.6 和已验证的 SAIN 4.5.1 构建同时加载时启用。查看 `BepInEx/LogOutput.log` 中的 `[Vision416] Ready` 或 `[Vision416] Inactive` 确认状态。没有安装 SAIN 的玩家可以跳过此 DLL，无需另装 SAIN。已有 R2 的玩家只需更新这一项，退出客户端后移除该 DLL 即可回退。

**Demo R2** 包含武器换槽及背包丢弃后的显示修复、男指挥官全装步态、第一人称手部接触、演出道具和武器投影处理，保留 RK-1 斜握检视与海伦 03 换装修复。进入商人界面时舰桥音乐可继续播放。F12 中的 `MusicLoudnessScale` 和 `CabinAmbienceScale` 分别调节唱片与舰桥环境音，仍受游戏音量设置控制。

**仓库只含源码、空接口、输入清单和使用说明。** 游戏与模组依赖、模型、贴图、动作、着色器、语音、音乐、字体、语言文件以及根据素材生成的数据均需自行准备。完整构建使用获授权且格式匹配的独立文件。只有原始素材、已安装的玩家版或其他版本的资源都不足以完成构建。

护航队伍由主机在进图期间预载，转移到新地图时重新核对出战席位。构建会把 [ExiliumTransit416.dll](src/Transit/ExiliumTransit416.cs) 放在 `BepInEx/plugins` 下。所有存活真人到齐后，未进入转移区域的追放护航人形不再阻止转移。已安装同名独立补丁时请原位替换，只保留一份。

### 选择模式

| 模式 | 用途 | 需要准备 |
| --- | --- | --- |
| `Check` | 编译九个引用程序集，检查类型及依赖 | 4.1.6 编译环境，无需模组资产 |
| `Assets` | 核对清单中的文件和部分配置字段 | 三组外部输入，无需游戏或 SDK |
| `Modules` | 构建八个客户端 DLL 和一个单独的服务端 DLL | 编译环境、28 份生成数据源码、492 项嵌入资源 |
| `Build` | 生成独立安装目录 | `Modules` 的全部输入及 10,082 份运行时文件 |

`Check` 使用空契约，输出带 `ReferenceAssembly` 标记，无法用于游戏。`Modules` 只编译组件。正常安装应使用 `Build`。请阅读[目录要求](docs/assets.md)和[数据接口](docs/generated.md)，尤其是生成表、骨架与音频索引之间的对应关系。

### 编译环境

- Windows x64、PowerShell 7.2 或以上、.NET 10 SDK，包含 .NET 和 ASP.NET Core 10.0.x 运行时。
- SPT 4.1.6，配套 EFT 0.16.9.5 build 40743、Unity 2022.3、BepInEx 5.4.23.5。需有 `EscapeFromTarkov_Data/Managed`、`BepInEx/core`、`BepInEx/plugins/spt` 和服务端程序集。
- 护航行为依赖 BigBrain 1.5.0，编译引用为 `BepInEx/plugins/DrakiaXYZ-BigBrain.dll`。建议配合 Waypoints 1.9.0，导航网格对整张地图生效。EngineFixes 0.33.3 可选。联机时另行配置匹配的 Fika。无需额外安装全局 SAIN。

### 构建与安装

在仓库根目录运行以下命令。按需选择模式，检查代码时只需前两条变量和 `Check` 命令。输出父目录要在源码、游戏、服务端和资产目录之外。每次构建指定一个尚不存在的输出子目录。

```powershell
$game = Read-Host 'SPT 4.1.6 root'
$work = Read-Host 'External output parent'
./Build.ps1 -Mode Check -GameRoot $game -Output "$work/check"

$assets = Read-Host 'External asset root'
./Build.ps1 -Mode Assets -AssetRoot $assets
./Build.ps1 -Mode Modules -GameRoot $game -AssetRoot $assets -Output "$work/modules"
./Build.ps1 -Mode Build -GameRoot $game -AssetRoot $assets -Output "$work/install"
```

编译脚本默认从 `dotnet --list-sdks` 选择 .NET 10 SDK。可用 `-Compiler` 指定其 Roslyn `csc.dll`。默认从游戏目录的 `SPT_Runtime` 或 `SPT` 查找服务端，也可用 `-ServerRoot` 指向包含 `SPTarkov.Server.Core.dll` 的目录。

`Check`、`Modules` 和 `Build` 可加 `-ForgeMetadata`。此选项为六个客户端插件的显示名添加 `pxfield-` 前缀，保持客户端 GUID 不变，服务端改用 `local.gfl2.destroyerappearance` 0.27.1。默认服务端为 `local.gfl2.demo.appearance` 1.0.0。两种配置的服务端署名均统一为 `GFL2 Exilium SPT contributors`，且均使用自备的独立文件，不含玩家版的加密容器读写工具。请勿混装两种构建。

请在干净的 SPT 4.1.6 安装上使用同一次完整构建。关闭客户端与服务端，合并输出中的 `BepInEx/` 到客户端根目录，将 `SPT_Runtime/user/mods/ExiliumDemo/` 放入对应服务端的 `user/mods/`。保留许可与第三方声明。脚本不会写入游戏目录或复制玩家配置。先启动服务端，确认模组加载，再启动客户端，检查舰桥、换装、试听和护航出击。

<a id="en"></a>
## English

### Demo R4

Use the matching SPT 4.1.6 server and Mono client with BigBrain 1.5.0. Squads support 1–4 escorts with duplicate classes and a shared Lv.3 or Lv.5 tier (default Lv.3), covering class traits, signature weapon ballistics and handling bonuses, deduplicated Commander passives, Medic field care with blacked-limb surgery, passive out-of-combat recovery, and reworked Blade melee combat, while restoring the male Commander and vanilla weapon setup as the default protagonist.

Escort AI adds hearing perception and squad sound sharing, post-sight-loss search and role-aware flanking, multi-part visibility targeting (switching to exposed heads when torsos are obstructed), continuous aim tracking, close-range responsiveness, an empty-reload false-malfunction fix, sustained sprint following and doorway unstuck recovery, strict hold-fire with per-member command locking, and path-aware downed rescue. SAIN 4.5.1 integration is optional, standalone escort AI remains complete without SAIN, and community escort extensions can coexist.

The Elmo Bridge adds native FXAA anti-aliasing and 1.25x high-tier supersampling (both live-toggleable in F12), standalone Gear/Tasks/Skills shortcuts beneath the Bridge Stash view, and entrance/inspection replay buttons in the Refitting Room. Co-op appearance overrides use a local picker with search, outfit switching, Sync, and Original modes without occupying an AI escort seat. Updated raid lighting and the matching L1 bundle, low-light weapon alignment, hair/gaze/grip/downed-clipping fixes, and Bridge effect cleanup require the matching runtime inputs; the R3 jukebox, music library, and default loudness are unchanged.

In-raid Commander voices follow Chat Volume, teammate voices stack Chat Volume with an F12 multiplier, and new F12 first-person and teammate footstep volume sliders adjust local playback without affecting enemy footsteps or AI hearing. R4 adds 13 footwear acoustic profiles, 15 cleaned consumable clips, Kaban/Reshala English voice subtitles with live language sync, and completed CJK/English UI, HUD, wheel, and F12 hover tips. Chinese text and subtitles remain enabled while Chinese voice playback is disabled in both the Refitting Room and raids. Server-side updates harden signature loadout validation and post-raid settlement, fix duplicate preloaded ammo and English settlement mail, and fix Scav, transit, and non-host lobby previews. See the full [Release Notes](CHANGELOG-R4.md).

Keep the SPT-provided BepInEx configuration. If the game falls back to the vanilla main menu, verify that your BepInEx configuration matches the SPT 4.1.6 installation (with `HideManagerGameObject` and `EnableBridgeOverhaul` enabled) and check `BepInEx/LogOutput.log` for both `Loaded Command Bridge` and `Command Bridge and HUD active`.

This branch builds the **SPT 4.1.6 Demo** for the Mono client and BepInEx 5. It includes the bridge, refit room, character rendering, expressions, audio integration, escort logic and server module.

**Earlier updates (R3 / P0–P3 and quest filtering)**

- New repeatable quests exclude registered escort weapons and their private parts from handovers and rewards. Existing quests stay unchanged.
- Fix duplicate settlement mail, attachment checks, rescue line of sight and weapon previews. Update gear visibility, hand shadows, raid lighting and automatic callouts. Search for Dolls in Chinese or English in the refit room, enemy appearance picker and bridge roster.
- Choose tier 3 (default) or 5. This revision updates support movement, healing, weapon readiness and how patrols pause and resume. The experimental offscreen weapon cache defaults to off.
- Build the client and server together. The R3 and R2 notes below describe earlier changes.

**Demo R3 · SAIN vision compatibility**. If the enemy list changes during a scan, an exception can interrupt vision updates for other bots. [ExiliumVision416.dll](src/Vision/ExiliumVision416.cs) ends only the current bot's pass. Other bots continue scanning and the affected bot retries on its next pass. Factions, sight range and difficulty stay unchanged.

Keep one copy in `BepInEx/plugins`. The plugin activates only when Exilium, SPT 4.1.6 and the tested SAIN 4.5.1 build are running. Look for `[Vision416] Ready` or `[Vision416] Inactive` in `BepInEx/LogOutput.log`. If you play without SAIN, skip this DLL. R2 users only need this file. To roll back, close the client and remove the DLL.

**Demo R2** restores weapon visibility after slot changes and backpack visibility after drops. It updates the equipped male commander's gait, first-person hand contact, scene props and weapon shadows. The RK-1 angled grip inspection and Helen 03 outfit fixes are retained. Bridge music can continue on trader screens. The F12 settings `MusicLoudnessScale` and `CabinAmbienceScale` adjust records and bridge ambience separately while respecting the game's volume controls.

**Source only.** Supply the game, dependencies and authorized matching data separately. Models, textures, animations, shaders, voices, music, fonts, language files and generated tables are external. Raw art, a player installation or assets from another version alone are insufficient. Read the [asset requirements](docs/assets.md) and [data interfaces](docs/generated.md).

The host preloads escorts while the raid loads and checks seats again after transit. The build places [ExiliumTransit416.dll](src/Transit/ExiliumTransit416.cs) under `BepInEx/plugins`. Once all living human squad members have checked in, absent Exilium escorts no longer block transit. Replace any standalone copy in place and keep only one copy.

### Requirements and modes

Use Windows x64, PowerShell 7.2+, the .NET 10 SDK and both .NET and ASP.NET Core 10.0.x runtimes. Supply SPT 4.1.6 with EFT 0.16.9.5 build 40743, Unity 2022.3, BepInEx 5.4.23.5, SPT client and server libraries and BigBrain 1.5.0 in `BepInEx/plugins/DrakiaXYZ-BigBrain.dll`. Waypoints 1.9.0 is recommended for map-wide navigation. EngineFixes 0.33.3 is optional. Co-op requires a separate matching Fika setup. Global SAIN is optional.

Run the PowerShell commands above from the source root. Use fresh output directories outside the input trees. Use `-Compiler` to specify an SDK 10 Roslyn `csc.dll` and `-ServerRoot` for a separate directory containing `SPTarkov.Server.Core.dll`. The default server search checks `SPT_Runtime` then `SPT`.

| Mode | Inputs and result |
| --- | --- |
| `Check` | Build environment only. Nine reference assemblies use empty contracts and cannot run in the game. |
| `Assets` | All three external input groups. Checks inventory and selected configuration fields without the game or SDK. |
| `Modules` | Build environment, 28 generated C# files and 492 embedded resources. Compiles eight client modules and one server module. |
| `Build` | All module inputs and 10,082 runtime files. Produces a separate install tree. |

Add `-ForgeMetadata` to `Check`, `Modules` or `Build` to prefix the six client plugin names with `pxfield-` while keeping their GUIDs. This selects server module `local.gfl2.destroyerappearance` 0.27.1 in place of the default `local.gfl2.demo.appearance` 1.0.0. Both profiles attribute the server module to `GFL2 Exilium SPT contributors` and use authorized loose files. The encrypted player package reader and packer are excluded. Install only one profile at a time.

### Installation

Start with a clean SPT 4.1.6 installation and stop both processes. Merge the output `BepInEx/` directory into the client root. Put `SPT_Runtime/user/mods/ExiliumDemo/` in the server's `user/mods/` directory. Keep the license and third-party notices. Use client and server files from the same build. Start the server first, confirm module loading, then test the bridge, outfits, audio and an escort raid. The build script leaves the game directory and player settings untouched.

## 许可 / License

[MIT + No Capture 1.1](LICENSE) · `LicenseRef-MITNC-1.1`。本许可属于源码可用许可，含使用限制，未经 OSI 认证。第三方组件和外部资产适用各自的条款。

This source-available license contains use restrictions and is not OSI approved. External dependencies and assets retain their own terms.
