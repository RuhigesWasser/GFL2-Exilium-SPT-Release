# 追放 Demo R2 分包方案 / Modular distribution

SPT **4.1.6** · EFT **0.16.9.5.40743** · Windows x64 · Demo R2 **0.27.1**

[中文](#zh) · [English](#en) · [组合 / Matrix](#matrix) · [工具 / Tools](#tools) · [R2 ZIP 清单 / ZIP reference](../tools/forge416/r2.json)

<a id="zh"></a>
## 中文

**只装 Core 就能进入舰桥、打开整备室并选择队友。** 要换装加 Appearance，要给队友换专武外观和配件加 Armory。两个扩展只依赖同批 Core，彼此独立。带队仍需单独安装 BigBrain 1.5.0。

这份方案记录已核验的 R2 候选包。三个 ZIP 各自可直接解压，没有分卷拼接步骤。仓库提供源码、分配规则和成品校验依据。发布候选的私有资产处理、密钥、两个配套读取组件和所有游戏资源均留在仓库外。分包通过体积检查仅说明符合本次构建预算，站点审核、内容与授权仍需单独确认。

<a id="matrix"></a>
### 选包与组合 / Packages and combinations

文件名统一为 `Exilium-SPT-4.1.6-R2-<模块>-0.27.1.zip`。每个 ZIP 的目标体积严格小于 5,000,000,000 字节，按十进制计算。

| 模块 / Module | 内容 / Contents | 文件数 / Files | ZIP 字节 / Bytes | 余量 / Spare |
| --- | --- | ---: | ---: | ---: |
| Core | 必装。客户端、服务端、舰桥、语音、默认装、队友默认专武 / Required client and server | 22 | 4,692,895,228 | 307,104,772 |
| Appearance | 104 套额外衣装、相关互动、38 组敌方外观 / Extra outfits, interactions and enemies | 3 | 3,901,032,142 | 1,098,967,858 |
| Armory | 队友专武外观与配件 / Additional squad weapon cosmetics and parts | 3 | 2,392,186,483 | 2,607,813,517 |

| 组合 / Selection | Appearance | Armory | 有效逻辑资源 / Entries | 衣装及配件组合 / Outfit variants | 武器及配件模型 / Weapon models |
| --- | --- | --- | ---: | ---: | ---: |
| Core | off | off | 3,619 | 73 | 67 |
| Core + Appearance | on | off | 6,108 | 1,225 | 67 |
| Core + Armory | off | on | 8,061 | 73 | 760 |
| Core + Appearance + Armory | on | on | 10,550 | 1,225 | 760 |

Core 包含 69 名可编队人形和男指挥官的 70 套默认装，计入配件变体后共 73 种。69 名队友共用 67 个默认专武模型。全量专武目录包含 406 项武器外观和 356 项配件，合计 760 个不同模型。玩家自己的武器外观保持原样。海伦 03 需要 Appearance。

<a id="install"></a>
### 安装、切换与回退

1. 首次测试使用独立的 SPT 4.1.6。退出游戏、启动器和服务端，备份 `BepInEx/config` 与实际服务端的 `user/profiles`。推荐配合 Waypoints 1.9.0 和 EngineFixes 0.33.3。Fika 供联机使用，护航无需全局 SAIN。
2. 从旧整包切换时，先把下列四项按原目录结构一起移到游戏外备份，保留其他模组和存档。不要叠加普通整包、旧分卷、累计补丁或 5.0 的文件。
3. 用支持 ZIP64 的解压工具将 Core 解压到 `EscapeFromTarkov.exe` 所在目录，再把需要的扩展解压到同一位置。服务端在别处时，将 `ExiliumDemo` 放到实际服务端的 `user/mods`。扩展仅装客户端。联机时保持版本和组合一致。
4. 先启服务端，再开启动器。检查 `BepInEx/LogOutput.log` 的 `[Exilium 4.1.6] R2 Core=on` 和两个扩展状态。进入角色页，确认“转生”右边出现“整备室”。
5. 切换扩展前退出客户端，整目录移出或放回 `Appearance/` 或 `Armory/`。保留 Core。回滚时先移出本套文件，再恢复同一份备份中的四项。缺装时先观察回退，另存新方案可能覆盖原选择。

```text
BepInEx/plugins/DestroyerAppearance/
BepInEx/plugins/Gfl2MainMenuOverhaul/
BepInEx/plugins/ExiliumTransit416.dll
SPT_Runtime/user/mods/ExiliumDemo/
```

### 分配规则

**物理路径互斥。** 核心拥有全部 DLL、字体、说明和许可。七个受保护的数据文件在 `BepInEx/plugins/DestroyerAppearance/Data/Forge416/` 下按模块分目录。Core 使用 `exilium_00.pak` 至 `exilium_02.pak`，两个扩展各自使用 `exilium_00.pak` 和 `exilium_01.pak`，并附一份说明。不要合并不同目录下的同名文件。

**共享依赖留在 Core。** 启动光照验证用的敌方共享着色器和纹理、角色选择器用的职业图标、默认装与扩展共用的动作、默认专武和共享特效引用的网格与贴图都随核心提供。额外衣装的专属模型、卡面、动作、舰桥互动与敌方外观归 Appearance。去掉默认专武与特效共享依赖后的武器模型、贴图和图标归 Armory。

**只有两个逻辑目录允许覆盖。** 下表的路径相对 `DestroyerAppearance/`。扩展完整且匹配时才使用完整目录，同名文件没有在磁盘上互相覆盖。

| 逻辑目录 | Core 中的精简视图 | 完整视图来源 |
| --- | --- | --- |
| `wardrobe.json` | 默认装和 `optionalOutfits` 回退表 | Appearance |
| `SignatureCatalog/signature-catalog.json` | 队友默认专武，清空扩展配件和槽位 | Armory |

[WardrobeCatalog.Find](../src/Wardrobe/UI/WardrobeCatalog.cs) 优先使用已安装的选择，只把已知的缺装组合回退到同一人形的默认装。保留原 ID 后可在复装时恢复，未知 ID 不会改配给别人。核心、外观、武器分别拥有 3,619、2,490、4,443 项逻辑资源，合并时扣除两个重叠的目录，得到 10,550 项。公开构建清单有 10,066 项运行时文件，除去单独处理的 4 个字体和 4 个许可输入，再计入 492 个嵌入资源，结果一致。公开输入按原有规则移除骨架策略的 `source` 来源字段，分配只依赖 `model` 等资源引用。

### 核验与故障定位

- **离线验证** 覆盖四种组合、1,040 种可回退衣装选择、四个队伍席位及 69 名队友的专武选择。全装逻辑资源合计 10,961,156,005 字节，与同批 R2 参考一致。缺一份 Appearance 数据或 Armory 版本不符时，只有对应扩展显示 `invalid`。缺少 Core 数据时挂载失败。
- **实机记录** 仅核心已确认舰桥与整备室可见。隔离副本曾出现 `Core=on` 但只有原版菜单的情形。先确认启动了正确的副本，检查插件加载日志，再核对测试副本 `BepInEx/config/BepInEx.cfg` 的 `[Chainloader]` 下 `HideManagerGameObject = true`。备份后再调，保留玩家其他设置。`Core=on` 本身只表示核心资源已挂载。
- **回归顺序** 仅核心 → 核心加衣装 → 三包全装 → 核心加武器 → 仅核心。沿用同一测试档，每轮检查舰桥、整备室、外观、四名队友的默认专武与出击。复装后核对旧选择恢复。额外检查海伦 03、斜握检视、切枪和丢包显示、商人音乐及转移。四种组合的完整战局还需逐轮确认。

<a id="tools"></a>
## 工具 / Tools

Python 3.12 · 仅标准库 / Standard library only. 在仓库根目录运行 / Run at the repository root.

```powershell
# Authorized external inputs as described in docs/assets.md
python tools/forge416/plan.py "<AssetRoot>"

# Directory containing the three independent, unchanged candidate ZIPs
python tools/forge416/archives.py verify "<ZipDirectory>"

# Optional, only with the exact 28 already prepared R2 distribution files
python tools/forge416/archives.py pack "<PreparedStage>" "<NewDirectory>"

# No assets, game or private build inputs required
python -m unittest discover -s tools/forge416 -p "test_*.py"
```

- [plan.py](../tools/forge416/plan.py) 按[公开输入清单](assets.md)读取自备的 `Runtime/`、`Embedded/` 和目录引用，在内存中计算分配与回退，输出四种组合的数量。不写资源，也不读取玩家版 PAK。各项内容和版本仍需用授权的原始输入单独核对。
- [archives.py](../tools/forge416/archives.py) 的 `verify` 核对三个 ZIP 的独立路径、大小预算和[固定 SHA-256](../tools/forge416/r2.json)。只查分发文件，不按玩家安装目录里的 DLL 大小判断版本。
- `pack` 仅复现本批 ZIP 封装层，并输出 `SHA256SUMS.txt`。输入是已备好的 28 个成品文件，包含配套读取器与七个已封装 PAK。输出目录必须是源码和输入目录外尚不存在的子目录，父目录须已存在。结果与参考哈希不符则不保留输出。不能直接拿 `Build.ps1` 的独立文件输出或旧整包来拆。`-ForgeMetadata` 只切换插件显示名和服务端元数据。公开源码构建的八个模块与候选包的十个 DLL 有不同的交付要求。

<a id="en"></a>
## English

**Core runs independently.** It includes the client and server, bridge, refit room, audio, 69 squad Dolls, a male commander and default squad weapons. Appearance adds 104 outfits, their interactions and 38 enemy appearances. Armory expands squad cosmetics and parts. Either add-on works with Core alone. See the [matrix](#matrix) for exact archive sizes, headroom and effective counts. The size budget is a packaging target. Publication and rights review remain separate.

### Install and test

1. Use a separate SPT 4.1.6 installation. Quit the client, launcher and server. Back up settings and profiles. Move the [four old components](#install) outside the game together. Keep this release separate from the regular Demo, cumulative patches, split volumes, the full mod and 5.0.
2. Install BigBrain 1.5.0 for escorts. Waypoints 1.9.0 and EngineFixes 0.33.3 are recommended. Fika is for co-op. Global SAIN is optional.
3. Extract Core and the desired add-ons into the game root with a ZIP64 extractor. Only Core installs `SPT_Runtime/user/mods/ExiliumDemo/`. On a separate server place that folder under the active server's `user/mods/`. Keep matching clients. Start the server before the launcher.
4. Inspect `BepInEx/LogOutput.log` for `[Exilium 4.1.6] R2 Core=on` and the two add-on states. When the client is closed, move entire add-on directories in or out of `BepInEx/plugins/DestroyerAppearance/Data/Forge416/`. Keep Core. Replace any `invalid` add-on as a unit with the matching release. Missing Core data prevents mounting.
5. Test Core → Core + Appearance → all → Core + Armory → Core with one test profile. Check outfit fallback and weapon selections before saving anything new. Reinstalling the matching add-on restores retained choices. Verify the bridge, refit room and raid behavior separately. The Core-only UI was confirmed in game. Full raids for all combinations are still pending. If only the vanilla menu appears despite `Core=on`, check the launched copy and plugin logs. The isolated test copy required `HideManagerGameObject = true` under `[Chainloader]` in `BepInEx/config/BepInEx.cfg`.

### Reproduce the checks

The [tools](#tools) keep all assets external. The planner reads authorized loose inputs and computes both reduced catalogs in memory. Shared lighting, default animations, stock weapon dependencies and effect data stay in Core. Only Appearance can replace the logical `wardrobe.json` and only Armory can replace `SignatureCatalog/signature-catalog.json`. The physical ZIP paths are disjoint. All four catalogs were tested offline with 1,040 saved outfit choices, four squad slots and 69 weapon selections.

The verifier reads the three ZIPs, checks their paths and individual 5,000,000,000-byte budgets, and validates the reference SHA-256 values. It does not scan installed DLL sizes. The optional packer only reproduces the final ZIP layer from the exact pre-sealed staging tree, using a new destination outside the repository and staging tree. Its parent must exist. `Build.ps1 -ForgeMetadata` changes metadata only. The public build uses loose assets and eight modules. The protected candidate also requires two private readers and seven sealed PAKs. No keys, readers, assets or player binaries are supplied here. The [source license](../LICENSE) and [third-party notices](../THIRD_PARTY.md) do not grant rights to external assets.
