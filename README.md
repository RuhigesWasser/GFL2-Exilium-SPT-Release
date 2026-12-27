# 逃离塔科夫 · 追放 / GFL2 Exilium for SPT

**SPT 4.1.6 Demo** · Windows x64 · Unity Mono · BepInEx 5 · [MITNC-1.1](LICENSE)

[中文](#zh) · [English](#en) · [资产要求 / Assets](docs/assets.md) · [生成数据 / Generated data](docs/generated.md) · [第三方声明 / Notices](THIRD_PARTY.md)

<a id="zh"></a>
## 中文

**[4.1.6 Demo R2 分包方案](docs/forge416.md#zh)** · Core 可独立使用，Appearance 和 Armory 分别扩展衣装和队友专武。见[四种组合](docs/forge416.md#matrix)、[安装与排查](docs/forge416.md#install)及[规划和验包工具](docs/forge416.md#tools)。本分支沿用 R2 源码与许可，不附带游戏资产、玩家包或私有读取器。

本分支提供 SPT 4.1.6 Demo 的模组源码。舰桥、整备室、人形外观、战局渲染、表情语音、护航队伍和服务端逻辑均从源码构建。客户端使用 Mono 和 BepInEx 5。请使用同一版本的客户端和服务端。

**Demo R2** 包含武器换槽及背包丢弃后的显示修复、男指挥官全装步态、第一人称手部接触、演出道具和武器投影处理，保留 RK-1 斜握检视与海伦 03 换装修复。进入商人界面时舰桥音乐可继续播放。F12 中的 `MusicLoudnessScale` 和 `CabinAmbienceScale` 分别调节唱片与舰桥环境音，仍受游戏音量设置控制。

**仓库只含源码、空接口、输入清单和使用说明。** 游戏与模组依赖、模型、贴图、动作、着色器、语音、音乐、字体、语言文件以及根据素材生成的数据均需自行准备。完整构建使用获授权且格式匹配的独立文件。只有原始素材、已安装的玩家版或其他版本的资源都不足以完成构建。

护航队伍由主机在进图期间预载，转移到新地图时重新核对出战席位。构建会把 [ExiliumTransit416.dll](src/Transit/ExiliumTransit416.cs) 放在 `BepInEx/plugins` 下。所有存活真人到齐后，未进入转移区域的追放护航人形不再阻止转移。已安装同名独立补丁时请原位替换，只保留一份。

### 选择模式

| 模式 | 用途 | 需要准备 |
| --- | --- | --- |
| `Check` | 编译八个引用程序集，检查类型及依赖 | 4.1.6 编译环境，无需模组资产 |
| `Assets` | 核对清单中的文件和部分配置字段 | 三组外部输入，无需游戏或 SDK |
| `Modules` | 构建七个客户端 DLL 和一个单独的服务端 DLL | 编译环境、28 份生成数据源码、492 项嵌入资源 |
| `Build` | 生成独立安装目录 | `Modules` 的全部输入及 10,066 份运行时文件 |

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

`Check`、`Modules` 和 `Build` 可加 `-ForgeMetadata`。此选项为五个客户端插件的显示名添加 `pxfield-` 前缀，保持客户端 GUID 不变，服务端改用 `local.gfl2.destroyerappearance` 0.27.1。默认服务端为 `local.gfl2.demo.appearance` 1.0.0。两种构建均使用自备的独立文件，不含玩家版的加密容器读写工具。请勿混装两种构建。

请在干净的测试安装上使用同一次完整构建。关闭客户端与服务端，合并输出中的 `BepInEx/` 到客户端根目录，将 `SPT_Runtime/user/mods/ExiliumDemo/` 放入对应服务端的 `user/mods/`。保留许可与第三方声明。脚本不会写入游戏目录或复制玩家配置。先启动服务端，确认模组加载，再启动客户端，检查舰桥、换装、试听和护航出击。

<a id="en"></a>
## English

**[4.1.6 Demo R2 modular distribution](docs/forge416.md#en)** · Core works on its own. Appearance and Armory are independent optional add-ons. See the [combination matrix](docs/forge416.md#matrix) and [release tools](docs/forge416.md#tools). This branch retains the R2 source and license. Assets, player archives and private readers are excluded.

This branch builds the **SPT 4.1.6 Demo** for the Mono client and BepInEx 5. It includes the bridge, refit room, character rendering, expressions, audio integration, escort logic and server module.

**Demo R2** restores weapon visibility after slot changes and backpack visibility after drops. It updates the equipped male commander's gait, first-person hand contact, scene props and weapon shadows. The RK-1 angled grip inspection and Helen 03 outfit fixes are retained. Bridge music can continue on trader screens. The F12 settings `MusicLoudnessScale` and `CabinAmbienceScale` adjust records and bridge ambience separately while respecting the game's volume controls.

**Source only.** Supply the game, dependencies and authorized matching data separately. Models, textures, animations, shaders, voices, music, fonts, language files and generated tables are external. Raw art, a player installation or assets from another version alone are insufficient. Read the [asset requirements](docs/assets.md) and [data interfaces](docs/generated.md).

The host preloads escorts while the raid loads and checks seats again after transit. The build places [ExiliumTransit416.dll](src/Transit/ExiliumTransit416.cs) under `BepInEx/plugins`. Once all living human squad members have checked in, absent Exilium escorts no longer block transit. Replace any standalone copy in place and keep only one copy.

### Requirements and modes

Use Windows x64, PowerShell 7.2+, the .NET 10 SDK and both .NET and ASP.NET Core 10.0.x runtimes. Supply SPT 4.1.6 with EFT 0.16.9.5 build 40743, Unity 2022.3, BepInEx 5.4.23.5, SPT client and server libraries and BigBrain 1.5.0 in `BepInEx/plugins/DrakiaXYZ-BigBrain.dll`. Waypoints 1.9.0 is recommended for map-wide navigation. EngineFixes 0.33.3 is optional. Co-op requires a separate matching Fika setup. Global SAIN is optional.

Run the PowerShell commands above from the source root. Use fresh output directories outside the input trees. Use `-Compiler` to specify an SDK 10 Roslyn `csc.dll` and `-ServerRoot` for a separate directory containing `SPTarkov.Server.Core.dll`. The default server search checks `SPT_Runtime` then `SPT`.

| Mode | Inputs and result |
| --- | --- |
| `Check` | Build environment only. Eight reference assemblies use empty contracts and cannot run in the game. |
| `Assets` | All three external input groups. Checks inventory and selected configuration fields without the game or SDK. |
| `Modules` | Build environment, 28 generated C# files and 492 embedded resources. Compiles seven client modules and one server module. |
| `Build` | All module inputs and 10,066 runtime files. Produces a separate install tree. |

Add `-ForgeMetadata` to `Check`, `Modules` or `Build` to prefix the five client plugin names with `pxfield-` while keeping their GUIDs. This selects server module `local.gfl2.destroyerappearance` 0.27.1 in place of the default `local.gfl2.demo.appearance` 1.0.0. Both profiles use authorized loose files. The encrypted player package reader and packer are excluded. Install only one profile at a time.

### Installation

Start with a clean test installation and stop both processes. Merge the output `BepInEx/` directory into the client root. Put `SPT_Runtime/user/mods/ExiliumDemo/` in the server's `user/mods/` directory. Keep the license and third-party notices. Use client and server files from the same build. Start the server first, confirm module loading, then test the bridge, outfits, audio and an escort raid. The build script leaves the game directory and player settings untouched.

## 许可 / License

[MIT + No Capture 1.1](LICENSE) · `LicenseRef-MITNC-1.1`。本许可属于源码可用许可，含使用限制，未经 OSI 认证。第三方组件和外部资产适用各自的条款。

This source-available license contains use restrictions and is not OSI approved. External dependencies and assets retain their own terms.
