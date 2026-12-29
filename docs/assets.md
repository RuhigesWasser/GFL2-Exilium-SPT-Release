# 资产缺口 / Asset requirements

[返回首页 / Overview](../README.md) · [生成数据接口 / Generated interfaces](generated.md)

## 中文

把自备的、已获授权且版本匹配的输入放在源码目录以外。清单记录相对路径和必要的逻辑名，不含资源内容或下载链接。保留大小写和扩展名。三个目录可以共用同一个 `-AssetRoot`。

| 相对目录 | 数量 | 用途 | 完整列表 |
| --- | ---: | --- | --- |
| `Generated/` | 14 | 作为 C# 源码编译的生成表，含面部与语音索引、手部接触标定、专武表面和舰桥轮廓 | [generated.txt](../build/generated.txt) |
| `Embedded/` | 492 | 整备室与武器面板的 490 张 PNG、1 份帧索引 TSV，以及 1 张唱片封面 PNG | [embedded.tsv](../build/embedded.tsv) |
| `Runtime/` | 10,231 | 模型、材质、动作、演出道具、语音、音乐、界面、语言表、字体及许可 | [runtime.txt](../build/runtime.txt) |

`Generated/` 中的文件会直接参与编译。应当审查提供者及代码内容。[接口目录](../build/contracts/) 只说明调用方式，无法生成真实数据。模型、骨架和动作的编号、骨骼顺序与网格标识需要互相匹配。详见[输入格式](generated.md)。

`Embedded/` 的清单按制表符分隔，第一列是文件名，第二列是编译后的资源名。保留相对目录 `Refit/Full/`，其中的帧索引与对应图像配套。无需另交编译器响应文件。

`Runtime/` 下直接放 `DestroyerAppearance/` 和 `Gfl2MainMenuOverhaul/` 两个目录。`Build` 按清单将这些文件原样复制到输出目录的 `BepInEx/plugins/` 下。插件直接从这些位置读取。请准备默认导出，排除玩家配置、存档、开发报告和带原始路径的策略字段。发布版安装包不能用作输入。

请保留本版的运行时文件格式。模型的 `.meshpack` 和语音的 `.vbank` 需要匹配的索引。`Soundtrack/Records.json` 中的编号、长度及 SHA-256 必须与对应的 `.eop` 和 `.pcm` 文件一致。战局光照会核对八个 Unity `.bundle` 的版本，详见 [BattleLighting.cs](../src/Wardrobe/Rendering/Lighting/BattleLighting.cs)。仅将原始素材改名无法生成这些文件。

## English

Keep authorized, version-matched inputs outside the source tree. The lists contain relative paths and resource identifiers only. Preserve filenames, case and extensions under one `-AssetRoot`.

| Directory | Files | Purpose | Full list |
| --- | ---: | --- | --- |
| `Generated/` | 14 | Generated C# tables for facial animation, voice cues, hand calibration, weapon surfaces and bridge UI geometry | [generated.txt](../build/generated.txt) |
| `Embedded/` | 492 | 490 panel images, one TSV frame index and one PNG record cover | [embedded.tsv](../build/embedded.tsv) |
| `Runtime/` | 10,231 | Models, materials, motion, performance props, audio, UI, language tables, fonts and notices | [runtime.txt](../build/runtime.txt) |

Review the source and provenance of every file in `Generated/`. These files compile directly into the plugins. The [compile contracts](../build/contracts/) describe the interfaces only. The real tables require matching model identifiers, bone order, animation indices and mesh identifiers. See [data formats](generated.md).

Each row in the embedded list pairs an input path with its logical resource name, separated by a tab. Keep `Refit/Full/` intact and pair the frame table with the matching images. The build supplies the compiler arguments.

Place `DestroyerAppearance/` and `Gfl2MainMenuOverhaul/` directly under `Runtime/`. The `Build` mode copies listed files unchanged into `BepInEx/plugins/` in the output tree. Plugins read them directly from there. Use default exports and exclude user settings, saves, internal reports and original source paths from policy files. A packaged player release cannot serve as input.

Keep the runtime formats for this version. Model `.meshpack` and voice `.vbank` files require matching indexes. IDs, sizes and SHA-256 values in `Soundtrack/Records.json` must match the corresponding `.eop` and `.pcm` files. Raid lighting checks eight Unity `.bundle` files against the expected versions in [BattleLighting.cs](../src/Wardrobe/Rendering/Lighting/BattleLighting.cs). Renaming raw media files will not convert them to these formats.

## 运行时文件分布 / Runtime inventory

| 相对路径 / Relative path | 文件数 / Files |
| --- | ---: |
| `DestroyerAppearance/` 根文件 / root files | 13 |
| `DestroyerAppearance/Audio/` | 290 |
| `DestroyerAppearance/Characters/` | 1,790 |
| `DestroyerAppearance/Enemies/` | 221 |
| `DestroyerAppearance/Materials/` | 13 |
| `DestroyerAppearance/SignatureCatalog/` | 1 |
| `DestroyerAppearance/SignatureMotion/`（含 165 项 `Props/` 演出道具 / incl. 165 `Props/` files） | 686 |
| `DestroyerAppearance/SignatureVisual/` | 4,229 |
| `DestroyerAppearance/WardrobeUI/` | 2,028 |
| `DestroyerAppearance/en/` | 25 |
| `Gfl2MainMenuOverhaul/Assets/`（含 `bridge-records.bundle` / incl. `bridge-records.bundle`） | 807 |
| `Gfl2MainMenuOverhaul/Soundtrack/Records.json` | 1 |
| `Gfl2MainMenuOverhaul/Soundtrack/Records/` | 109 |
| `Gfl2MainMenuOverhaul/Soundtrack/UI/` | 18 |
| **总计 / Total** | **10,231** |

完整构建包含 10,231 个独立运行时文件和 6 个 DLL，以及 14 份参与编译的生成数据源码和 492 项嵌入资源（其中 491 项位于衣柜 DLL，1 项位于音频 DLL）。两份字体和两份 OFL 许可计入运行时文件。按本版资产规模，建议在输出盘预留至少 12 GiB 可用空间。SPT 5.0 环境与安装路径见[构建说明](../README.md)。

The complete build contains 10,231 individual runtime files and six DLLs, built with 14 generated C# files and 492 embedded resources (491 in the wardrobe assembly and one in the audio assembly). The runtime file count includes two fonts and their two OFL notices. Allow at least 12 GiB of free space on the output drive for an asset set of this size. See the [build instructions](../README.md) for SPT 5.0 dependencies and installation paths.
