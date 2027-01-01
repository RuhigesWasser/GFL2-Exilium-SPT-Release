# 4.1.6 生成数据接口 / Generated data interfaces

[清单 / Manifest](../build/generated.txt) · [接口 / Contracts](../build/contracts/) · [资产目录 / Assets](assets.md)

## 中文

把 28 份**真实实现**直接放在外部 `Generated/` 下。目录中的每个文件对应一份同名[编译契约](../build/contracts/)。契约按模块分组，外部输入平铺。保留命名空间、分部类型、方法和字段签名，以及枚举的数值与顺序。`CHECK_ONLY`、`#error` 及空返回值仅供检查使用。真实实现需要匹配同一次导出的角色、模型、骨架、武器和语音索引。这些 C# 输入会直接参与编译，请审查来源和内容。

### 角色与语音

[角色契约](../build/contracts/Wardrobe/)对应 24 个文件。下列名称均省略最后的 `.cs`。二进制编码、边界及回退规则以链接中的读取代码为准。

| 输入 | 内容和读取位置 |
| --- | --- |
| `RaidFaceData.g`、`RaidEyeData.g` | 按模型返回压缩的 RF04 表情数据及眼部顶点、关节权重和采样数据。保持形变通道的顺序。[脸部](../src/Wardrobe/Facial/RaidNativeFace.cs) · [眼部](../src/Wardrobe/Facial/RaidSignatureEyes.cs) |
| `RaidFaceDirections.g`、`RaidVoiceCues.g`、`RaidLineData.g` | 角色反应、口型范围、语音相对路径、说话者和 LV01 表情时序。标签按同表的枚举和索引解释。[台词](../src/Wardrobe/Facial/RaidLineBook.cs) |
| `RaidCadenceData.g`、`RaidCadenceData2.g`、`RaidLocalCues.g` | 两段说话节奏表和每套模型的本地动作。节奏表返回 DEFLATE 字节，动作表返回 Base64 字符串。数据头和读取顺序见[节奏读取](../src/Wardrobe/Facial/RaidCadence.cs)。 |
| `RaidRigProfile.g`、`RaidSkinResponse.g` | 按模型提供视线增益、表情时间包络及脸部表面顶点索引，须与顶点数和表面编号一致。[皮肤响应](../src/Wardrobe/Facial/RaidCheekTint.cs) |
| `VoiceArchiveData`、`JapaneseCommanderAddresses` | 到场语音、按角色排列的语音条目与称呼字幕映射。[语音条目](../src/Wardrobe/Audio/VoiceArchiveSupplement.cs) |
| `HandCalibration`、`HandGraspData`、`HandGloveFit` | 手臂和身体组合、手部尺寸、姿势和手套关节半径。保证手型、握姿及手套行序匹配。[握姿](../src/Wardrobe/Rigging/HandTwinGrip.cs) |
| `HandReceiverFit`、`HandSupportProfiles`、`HandSupportProfiles2` | 武器标识对应的握把锚点、左右手接触行、姿势修正和关节接触。[支撑手](../src/Wardrobe/Rigging/HandSupportGrip.cs) |
| `CommanderGearData`、`HipSeamData` | 躯干和头部轮廓、袖口参数、静态骨骼矩阵与服装网格校准。[装备映射](../src/Wardrobe/Rigging/CommanderReverseGearMapper.cs) · [服装接缝](../src/Wardrobe/Core/HipSeam.cs) |
| `HandSurfaceData`、`SignatureArtPalette`、`SignatureSectionData`、`SignatureWindowData` | 以外观 ID 或网格键匹配接触面、配色、区段范围与瞄具窗口。区段须落在对应网格内。[专武显示](../src/Wardrobe/Signature/SignatureVisual.cs) |

### 舰桥与服务端

- [BridgeWatchProfile.cs](../build/contracts/Menu/BridgeWatchProfile.cs) 定义头像与按钮在舰桥界面上的二维轮廓，两组控制点与界面图像配套。
- [ServerEscortTables.cs](../build/contracts/Gameplay/ServerEscortTables.cs) 为 [EchelonServerService](../src/Server/EchelonServerService.cs) 提供携具、角色、武器候选、敌方预览和装备槽位映射。
- [ServerVoiceTables.cs](../build/contracts/Gameplay/ServerVoiceTables.cs) 提供三组有效的原版 AI 语音标识，供[语音兼容处理](../src/Server/EnemyBotVoiceSanitizer.cs)使用。
- [ServerSignatureTables.cs](../build/contracts/Gameplay/ServerSignatureTables.cs) 定义武器骨架、组别和角色职业映射。每组保留六阶数据，Demo 支持全队等级在 Lv.3（默认）与 Lv.5 之间切换。键、记录类型和组别解析见[专武数据库](../src/Server/ExiliumSignatureWeaponDatabase.cs)。

## English

Supply 28 trusted, reviewed C# implementations **directly in `Generated/`**. Each filename matches one of the module-specific [contracts](../build/contracts/). Retain the namespaces, partial types, member signatures and numeric enum order. Never include the compile-only guard or empty stubs in a real implementation. The tables must belong to the same character, rig, weapon and audio export as your runtime content.

The table above links each of the 24 wardrobe inputs to its consumer. Names in that table omit the final `.cs`. Facial and eye channels must follow the mesh order. Keep the RF04 face tables, LV01 speech timelines, voice paths and per-model responses synchronized. Cadence returns raw DEFLATE bytes and local cues use Base64. Keep hand calibration, glove indices, poses and contact rows aligned. Clothing and weapon records must identify the exact mesh and valid ranges within it.

The remaining four inputs cover the bridge and server. `BridgeWatchProfile.cs` supplies portrait and button contours. `ServerEscortTables.cs` supplies equipment, roster, preview and slot mappings. `ServerVoiceTables.cs` supplies three pools of compatible native voices. `ServerSignatureTables.cs` maps characters to tactical and weapon classes and supplies skeletons and six tiers per group. The Demo supports a shared squad tier of Lv.3 (default) or Lv.5. Follow the linked declarations and readers for field order, units, keys and valid ranges.
