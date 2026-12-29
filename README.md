# 逃离塔科夫 · 追放  /  GFL2 Exilium for SPT

**SPT 5.0 Demo RC1** · SPT 5.0.0 / 5.0.1 · Windows x64 · Unity IL2CPP · BepInEx 6 · [MITNC-1.1](LICENSE)

[中文](#zh) · [English](#en) · [更新说明 / Release Notes (RC1)](CHANGELOG-RC1.md) · [资产清单 / Assets](docs/assets.md) · [生成数据 / Generated data](docs/generated.md) · [第三方声明 / Notices](THIRD_PARTY.md)

<a id="zh"></a>
## 中文

这是一套面向 SPT 5.0.0 / 5.0.1 的《少女前线 2：追放》主题模组源码。玩家可以从艾莫号舰桥进入整备室，为指挥官和人形选择外观、切换全队等级、搭配专武并编组护航队伍。进入战局后，角色渲染会根据场景的光照、阴影和室内环境调整，护航 AI 同时支持独立运行以及与可选的 SAIN / BigBrain 模组协同工作。舰桥、商人和仓库共享音乐播放状态。

**本目录仅提供源码，与自备资产完全分离。** 模型、贴图、动画、语音、音乐、界面图像、字体、语言资源和由资产生成的数据表均需自行准备，放在源码目录以外。游戏、SPT 和第三方依赖也需另备。

**源码构建版与发布版**  
即使备齐全部资产，使用本源码构建的仍是未打包版。插件从安装目录直接读取独立的运行时文件，界面所需的嵌入资源随程序集加载。面向玩家的发布版在此构建基础上另行打包。请使用同一版本的完整文件，避免混用两种版本的插件和资产。

### 从哪里开始

| 目标 | 使用的模式 | 需要准备什么 |
| --- | --- | --- |
| 检查六个程序集的源码及类型引用 | `Check` | SPT 5.0 编译环境，无需模组资产 |
| 核对自备文件是否齐全 | `Assets` | 外部资产根目录，无需启动游戏 |
| 编译六个业务程序集 | `Modules` | 编译环境、14 份生成数据源码和 492 项嵌入资源 |
| 生成可直接安装的未打包版 | `Build` | 编译环境、生成数据、嵌入资源和 10,231 项运行时文件 |

`Check` 使用空数据契约，输出带有 `ReferenceAssembly` 标记的检查文件，无法在游戏中运行。`Modules` 只编译 DLL。完整安装请使用 `Build`，它会重新编译全部六个模块并复制清单中的运行时文件。若缺少输入，构建会停止并列出部分缺失路径。文件齐全后仍需确认模型、动作和语音的版本相互匹配。

### 环境与构建

- 在 Windows x64 上使用 PowerShell 7.2 或更高版本及 .NET 10 SDK。
- 准备匹配的 SPT 5.0.0 或 5.0.1 安装。首次运行后应有 `dotnet/`、`BepInEx/core/`、`BepInEx/interop/`、`BepInEx/plugins/sptushonka/` 和 `SPT_Runtime/`。音频功能使用游戏自带的 `EscapeFromTarkov_Data/Plugins/x86_64/opus.dll`。
- 服务端程序集默认引用 `$GameRoot/SPT_Runtime/` 中的核心程序集；如需在 SPT 5.0.1 环境下编译同时兼容 5.0.0 与 5.0.1 的服务端 DLL，可另传 `-ServerReferenceRoot` 指向 SPT 5.0.0 核心参考目录。
- 完整构建会复制运行时文件。按本版资产规模，建议在输出盘预留至少 12 GiB 可用空间。

在源码根目录打开 PowerShell。将下方变量指向自己的目录。每次构建使用新的输出目录，放在源码、游戏及资产目录以外。

```powershell
$game = Read-Host 'SPT 5.0 根目录'
$work = Read-Host '独立输出目录的上级目录'
./Build.ps1 -Mode Check -GameRoot $game -Output "$work/check"
```

准备好[外部资产](docs/assets.md)后，可按需选择以下命令。可以直接运行 `Build`，其余模式均为可选。

```powershell
$assets = Read-Host '包含 Generated、Embedded 和 Runtime 的目录'
./Build.ps1 -Mode Assets -AssetRoot $assets
./Build.ps1 -Mode Modules -GameRoot $game -AssetRoot $assets -Output "$work/modules"
./Build.ps1 -Mode Build -GameRoot $game -AssetRoot $assets -Output "$work/install"
```

### 安装源码构建版

1. 退出游戏和 SPT 服务端，备份存档。如已安装此模组，将下方列出的四个旧目录移出 SPT，保留玩家配置。
2. 将 `install/` 中的 `BepInEx/` 和 `SPT_Runtime/` 合并到与 `EscapeFromTarkov.exe` 同级的目录，保留子目录结构。
3. 先启动 SPT 服务端，加载完成后再启动游戏。进入舰桥后可打开整备室和唱片播放器，检查模型、界面与音频是否正常加载。

下表列出安装目录。输入路径见[资产清单](docs/assets.md)。构建结果包含自备资产，分发前请确认相应授权。

### 许可

项目原创代码采用 [MIT + No Capture 1.1](LICENSE)（`LicenseRef-MITNC-1.1`）。该协议属于源码可用许可，对许可对象设有限制。NC 指 No Capture，符合许可条件的使用者可以进行商业使用。第三方代码、游戏和外部资产的权利归各自权利人所有。详见[第三方声明](THIRD_PARTY.md)。

---

<a id="en"></a>
## English

GFL2 Exilium brings the Elmo bridge, the refitting room, squad tier selection and escort squads to SPT 5.0.0 / 5.0.1. Players can choose commander and doll outfits, pair dolls with signature weapon appearances and take an escort team into a raid. Character rendering responds to scene lighting, shadows and indoor ambience, and escort AI works both standalone and alongside optional SAIN / BigBrain installations. The bridge, traders and inventory share music playback state.

**This distribution contains source code only, cleanly separated from user-supplied assets.** A playable installation requires separately supplied models, textures, animations, voices, music, UI artwork, fonts, language resources and tables derived from those assets kept outside the source tree. The game, SPT and third-party dependencies are also separate.

**Source builds and player releases**  
Even with all assets supplied, this source tree produces an unpackaged build. Plugins read runtime files directly from the installation folders and load embedded UI resources from the assemblies. The player release adds a separate packaging step to this build. Keep the plugins and assets from each build together. Mixing the two editions can prevent assets from loading.

### Choose a build mode

| Goal | Mode | Inputs |
| --- | --- | --- |
| Compile all six assemblies and check type references | `Check` | SPT 5.0 build environment, no mod assets |
| Check the supplied files against the manifests | `Assets` | External asset directory, no game launch |
| Build the six application assemblies | `Modules` | Build environment, 14 generated C# inputs and 492 embedded resources |
| Create an installable, unpackaged build | `Build` | Build environment, generated inputs, embedded resources and 10,231 runtime files |

`Check` uses data-free contracts. Its outputs carry the `ReferenceAssembly` attribute and cannot execute in the game. `Modules` produces DLLs only. For a complete installation, use `Build` to compile all six modules and copy the listed runtime files. Missing inputs stop the build and the script prints a sample of the missing paths. Models, animations and voice data must also match one another.

### Requirements and commands

- Windows x64, PowerShell 7.2 or later and the .NET 10 SDK.
- A matching SPT 5.0.0 or 5.0.1 installation. Start it once to generate the interop assemblies. Check for `dotnet/`, `BepInEx/core/`, `BepInEx/interop/`, `BepInEx/plugins/sptushonka/` and `SPT_Runtime/`. Audio playback uses the game's `EscapeFromTarkov_Data/Plugins/x86_64/opus.dll`.
- Server modules reference `$GameRoot/SPT_Runtime/` by default. To build server DLLs compatible with both SPT 5.0.0 and 5.0.1 from a 5.0.1 installation, pass `-ServerReferenceRoot` pointing to an SPT 5.0.0 server reference directory.
- The full build copies the runtime files. Allow at least 12 GiB of free space on the output drive for an asset set of this size.

Open PowerShell in the source root. Choose a fresh output directory outside the source, game and asset directories for each build.

```powershell
$game = Read-Host 'SPT 5.0 root'
$work = Read-Host 'Parent directory for build outputs'
./Build.ps1 -Mode Check -GameRoot $game -Output "$work/check"
```

After preparing the [external inputs](docs/assets.md), choose the command for your goal. You can run `Build` directly. The other modes are optional.

```powershell
$assets = Read-Host 'Directory containing Generated, Embedded and Runtime'
./Build.ps1 -Mode Assets -AssetRoot $assets
./Build.ps1 -Mode Modules -GameRoot $game -AssetRoot $assets -Output "$work/modules"
./Build.ps1 -Mode Build -GameRoot $game -AssetRoot $assets -Output "$work/install"
```

### Install a source build

1. Close the game and SPT server and back up your profile. If upgrading, move the four existing mod folders listed below outside SPT. Keep your player settings.
2. Merge `BepInEx/` and `SPT_Runtime/` from `install/` into the folder containing `EscapeFromTarkov.exe`. Preserve the directory structure.
3. Start the SPT server, wait for it to finish loading and launch the game. Open the refitting room and jukebox from the bridge to check models, UI and audio.

The table below shows the installation folders. See the [asset requirements](docs/assets.md) for input paths. Build output includes your assets. Check redistribution rights before sharing it.

### License

Original project code is distributed under the [MIT + No Capture License 1.1](LICENSE) (`LicenseRef-MITNC-1.1`). This source-available license excludes certain parties. NC stands for No Capture. Commercial use is permitted for eligible recipients under the license terms. Third-party code, games and external assets retain their own terms. See [Third-party notices](THIRD_PARTY.md).

## 安装目录 / Installed folders

| 相对 SPT 根目录 / Relative to the SPT root | 程序集相对路径 / Assembly paths within the folder |
| --- | --- |
| `BepInEx/plugins/DestroyerAppearance/` | `DestroyerAppearance.dll`, `Tarkov.CharacterRendering.dll` |
| `BepInEx/plugins/Gfl2MainMenuOverhaul/` | `Gfl2MainMenuOverhaul.dll`, `Soundtrack/Gfl2ElmoAudio.dll` |
| `SPT_Runtime/user/mods/CharacterAppearance/` | `CharacterAppearance.Server.dll` |
| `SPT_Runtime/user/mods/Exilium.MatchCancel50/` | `Exilium.MatchCancel50.dll` |

## 源码导览 / Source map

| 目录 / Directory | 职责 / Responsibility |
| --- | --- |
| [src/Wardrobe](src/Wardrobe/) | 角色外观、骨架、整备室、护航与 Demo 战斗系统 / Appearance, rigging, refitting UI, escorts and Demo combat |
| [src/Rendering](src/Rendering/) | 场景光照与合成 / Scene lighting and compositing |
| [src/Menu](src/Menu/) | 舰桥场景和菜单交互 / Bridge scene and menu controls |
| [src/Audio](src/Audio/) | 唱片、音乐与混音 / Records, playback and mixing |
| [src/Server](src/Server/) | 服务端外观、独立专武与护航配装 / Server-side appearance, signature weapons and escort items |
| [src/MatchCancel50](src/MatchCancel50/) | 战局准备与取消路由兼容模块 / Raid ready and match-cancel route compatibility |
| [src/Localization](src/Localization/) | 客户端共用的语言与字体排版逻辑 / Language and typography handling shared across client modules |
| [build](build/) | 引用解析、输入清单与编译契约 / References, manifests and compile contracts |
