# 4.1.6 自备资产 / External inputs

[首页 / Overview](../README.md) · [生成数据 / Data interfaces](generated.md)

## 中文

在源码目录外建立一个资产根目录，传给 `-AssetRoot`。清单的路径相对于下表各自的目录。请保留大小写、扩展名和无扩展名文件。只使用获授权、与 4.1.6 Demo 接口一致的输入。

| 目录 | 数量 | 内容 |
| --- | ---: | --- |
| [Generated/](../build/generated.txt) | 28 | 平铺的 C# 数据实现。按[生成数据说明](generated.md)对照空契约提供 |
| [Embedded/](../build/embedded.tsv) | 492 | 490 张整备室及专武 PNG、1 份帧索引 TSV、1 张唱片封面 PNG |
| [Runtime/](../build/runtime.txt) | 10,082 | `DestroyerAppearance/` 与 `Gfl2MainMenuOverhaul/` 两个运行目录，含 `DestroyerAppearance/SignatureMotion/Props/` 下的 165 份演出道具数据 |

`Embedded/` 清单以制表符分列。第一列是输入路径，第二列是程序集里的资源名。保留 `Refit/Full/frames.tsv` 及其图像文件的对应关系，封面放在 `Embedded/TarkovDisc.png`。

`Runtime/` 下直接放两个插件子目录。`Build` 只将清单列出的文件复制到输出的 `BepInEx/plugins/`。保留模型和语音配套索引、字体 OFL 以及全部语言表。文件名带 `draft` 或 `provisional` 的字幕也被[语言组件](../src/Localization/ExiliumLanguage.cs)读取。请提供通用默认值，去掉安装路径、账号、个人选择、存档和骨架策略中的 `source` 字段。

### 可选衣装

`Build` 和 `Assets` 核对完整清单。若自行准备了精简衣装目录，可在 `DestroyerAppearance/wardrobe.json` 的顶层提供 `optionalOutfits` 对象。键为可选搭配的完整 ID，值为同一人形已安装的 `base` 搭配 ID。已安装的搭配优先。只有缺装且映射有效时才回退，保留原来的选择，补装后可重新使用。省略该字段即可沿用完整目录的行为。

### 资源匹配

- `.meshpack`、动作数据和配套材质必须引用同一组角色、骨架及网格。`.vbank` 需要配套的语音索引。改名无法转换格式。
- [场景光照](../src/Wardrobe/Rendering/BattleLighting.cs)会在运行时验证八个 Unity Bundle 的 SHA-256。请提供对应版本的光照、轮廓、材质和着色器文件。
- [唱片目录](../src/Audio/Catalog.cs)读取 `Soundtrack/Records.json`。曲目与界面音效的编号、长度、SHA-256 需和 `Records/*.eop`、`UI/*.pcm` 对应。播放使用游戏的 `EscapeFromTarkov_Data/Plugins/x86_64/opus.dll`。

`Assets` 检查清单、非空文件、空契约误用及部分个人配置字段。它无法判断所有资源之间的版本关系。生成表是可执行的 C# 源码，请先审查。仅在需要完整安装目录时使用 `Build`。

## English

Pass a separate, authorized 4.1.6 input directory to `-AssetRoot`. Each inventory is relative to its group. Preserve case, extensions and extensionless files.

- [Generated](../build/generated.txt) contains 28 C# implementations directly under `Generated/`. Review them before compiling. See the [interfaces](generated.md).
- [Embedded](../build/embedded.tsv) maps relative paths to logical names using a tab. Supply 490 panel images, `Refit/Full/frames.tsv` and `TarkovDisc.png`. Keep the frame index consistent with its images.
- [Runtime](../build/runtime.txt) lists 10,082 files under `Runtime/DestroyerAppearance/` and `Runtime/Gfl2MainMenuOverhaul/`, including 165 scene prop files under `DestroyerAppearance/SignatureMotion/Props/`. Only listed files are copied to `BepInEx/plugins/`. Include the matching indices, font notices and language files, including the subtitle tables marked `draft` or `provisional`. Remove local paths, account data, personal selections, saves and rig policy provenance fields.

`Build` and `Assets` check the full inventory. For a reduced outfit catalog, `DestroyerAppearance/wardrobe.json` can include a top-level `optionalOutfits` object mapping each optional choice ID to an installed `base` choice ID for the same Doll. Installed choices always take priority. A missing choice with a valid mapping falls back without overwriting the saved ID, so it can be restored when installed. Full catalogs can omit this field.

Use matching mesh packs, bones, animations, materials and voice banks. [Battle lighting](../src/Wardrobe/Rendering/BattleLighting.cs) verifies eight Unity bundles at runtime. The [audio catalog](../src/Audio/Catalog.cs) requires matching IDs, lengths and SHA-256 values for `Soundtrack/Records.json`, `Records/*.eop` and `UI/*.pcm`. Playback uses the game's `EscapeFromTarkov_Data/Plugins/x86_64/opus.dll`.

`Assets` checks the inventory, empty files, accidental use of compile contracts and selected local configuration fields. It cannot establish full runtime compatibility. Use `Build` for a complete installation.

## Demo R4 运行资源 / Runtime inputs

Demo R4 沿用 SPT 4.1.6 Demo R3 的唱片曲库。主包在原有路径中更新 `gfl2-raid-lighting-l1.bundle`，使用 Demo R4 配套战局光照 L1 包，SHA-256 为 `F2CFD0E15BF929695DA5FD59BA774FACD35170A0AE94B11A792A8CF186AFE658`。同时新增 15 个清音消耗品 WAV 与 `footwear-profiles.json`。升级时请勿混用旧版光照卷。

构建只使用清单列出的 10,082 个运行文件。保留中文界面与 `Audio/subtitles-zh.json`。整备室和战局均屏蔽中文配音，即使本地残留旧版中文音库或散装语音文件。

Demo R4 requires the Demo R4 battle lighting L1 bundle listed above (`SHA-256: F2CFD0E15BF929695DA5FD59BA774FACD35170A0AE94B11A792A8CF186AFE658`), 15 cleaned consumable WAV clips, and `footwear-profiles.json`. The 10,082-file runtime retains Chinese text and subtitles. Both the Refitting Room and raids ignore leftover Chinese voice banks and loose Chinese voice files. The Demo R3 music library is unchanged.
