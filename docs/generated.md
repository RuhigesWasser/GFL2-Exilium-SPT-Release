# 生成数据接口 / Generated data interfaces

[文件清单 / File list](../build/generated.txt) · [编译契约 / Compile-time contracts](../build/contracts/)

## 中文

在外部资产根目录下创建 `Generated/`，按清单的大小写和相对路径提供 14 个 C# 文件。例如，`Generated/Wardrobe/Facial/RaidFaceData.g.cs` 需要实现同路径契约中的方法。只使用来自可信来源且有权使用的代码和数据。这些文件会作为源码编译进插件。

`Check` 模式使用空契约检查类型和调用关系。完整构建使用外部实现，不能把空契约当作真实数据。每个分部类型必须与宿主保持相同的命名空间、类型和成员签名。枚举的声明顺序决定二进制编号。

### 面部与语音

以下文件均位于 `Wardrobe/Facial/`。编码字符串按 Base64 解码，再按原始 DEFLATE 解压。二进制字段采用小端序，字符串采用 UTF-8。

| 文件 | 输入和匹配规则 |
| --- | --- |
| `RaidFaceData.g.cs` | `For(model)` 返回模型对应的 RF04 表。形变名称和顺序须与渲染器完全一致。片段编号为 `3 × 动作编号 + 阶段`。曲线按通道编号递增，标签高位表示常量。详见 [RaidNativeFace.cs](../src/Wardrobe/Facial/RaidNativeFace.cs)。 |
| `RaidEyeData.g.cs` | `For(model)` 提供头部顶点数、形变通道、左右眼的 80 个采样点、增量和关节权重。每个坐标为有符号 16 位整数，单位 0.05 毫米。`Water` 单独提供压缩的 128 × 64 RGBA32 像素。详见 [RaidSignatureEyes.cs](../src/Wardrobe/Facial/RaidSignatureEyes.cs)。 |
| `RaidFaceDirections.g.cs` | `Direction` 按角色查找角色反应，`PersonalTake` 按角色和提示查找表情，缺省动作为 `Rest`。`SpeechRange` 按模型返回两组等长字节，每组按形变顺序排列，分别表示下移量和唇间距，单位为 0.1 和 0.2 毫米。 |
| `RaidLineData.g.cs` | `LineSheet(character)` 返回 LV01 表。每行以相对音频路径匹配实际说话人，时长和时间点采用毫秒。标签索引引用同文件的 `LineTags`。详见 [RaidLineBook.cs](../src/Wardrobe/Facial/RaidLineBook.cs)。 |
| `RaidVoiceCues.g.cs` | `ReadLine` 将相对音频路径映射到角色、表情和动作提示。未匹配时输出空角色、`Rest` 和 `DirectionKey.None`。 |

### 手部与骨架

以下文件位于 `Wardrobe/Rigging/`。每个姿势行有 35 个值，依次为掌心三轴位移、三轴角度、每指五个角度和拇指四个附加角度。浮点行用毫米和度，短整数行按百分之一毫米和百分之一度存储。所有手套索引必须与 `Glove.Fitted` 的行序一致。详见 [HandTwinGrip.cs](../src/Wardrobe/Rigging/HandTwinGrip.cs)。

| 文件 | 输入和匹配规则 |
| --- | --- |
| `HandCalibration.g.cs` | 提供 `FirstPersonHandShape.profiles` 的体型、手臂和九段骨长，按 `DefaultGrasp` 的 17 个索引提供 `FirstPersonHandPose.grasps`。宽握和窄握各含左右手两行。`HandBodyPose.For` 按体型和手臂组合返回尺寸和角度。`CommanderReverseGearMapper.TorsoDeltaR` 是按高度优先排列的 28 × 36 径向偏移网格，每行含 36 个方位。 |
| `HandGloveFit.cs` | `Glove.Fitted` 按体型与手臂组合、顶点数和 30 个关节半径匹配姿势。半径为无符号 16 位整数，单位 0.01 毫米。 |
| `HandReceiverFit.cs` | `ReceiverGrip.Find` 按武器模板标识或外观模型返回握把锚点、尺寸、支撑点和标定数据。每副手套依次使用左右两行。首值为 `short.MinValue` 时使用基础姿势。 |
| `HandSupportProfiles.cs` | 支撑手按模型与附件网格或前端截面选择姿势。截面宽高误差均需小于 0.35 毫米。主手数据由 `PrimaryContact.Index` 从手套编号映射到姿势行。 |
| `HandSupportProfiles2.cs` | 提供支撑姿势和每副手套 32 个浮点数的握把滚转表。手编号为 `2 × 手套编号 + 左右侧`，左为 0，右为 1。`ArmEntry` 返回两条局部轴、滚转角度和袖口位移（米）。`ApplyJointContact` 仅在存在成对标定时替换数据并将偏移设为 `35 × 行号`。 |

### 专武与舰桥

| 文件 | 输入和匹配规则 |
| --- | --- |
| `Wardrobe/Signature/HandSurfaceData.cs` | `CommanderView.ArtSurfaces` 以外观模型为键，记录网格摘要、两处握点、尺寸和倾角。 |
| `Wardrobe/Signature/SignatureSectionData.cs` | `SignatureVisual.Sections` 以网格摘要为键，指定子网格 0 的三角形索引数组中的起点和长度。范围须位于数组内并按三角形对齐。 |
| `Wardrobe/Signature/SignatureWindowData.cs` | `SignatureVisual.PaneByMesh` 以网格摘要为键。按 [Pane 构造函数](../src/Wardrobe/Signature/SignatureWindow.cs) 提供局部坐标系、偏移、形状、切割范围、弧段与轮廓。 |
| `Menu/BridgeWatchProfile.cs` | `Portrait` 和 `Button` 是从左上角计量、Y 轴向下的顺时针凸多边形，分别用于头像裁剪和按钮命中检测。 |

## English

Supply 14 C# files under `Generated/` in the external asset root. Preserve the paths and case in the file list. For example, `Generated/Wardrobe/Facial/RaidFaceData.g.cs` implements the matching contract. Supply only trusted code and data you are authorized to use. These files compile directly into the plugins.

`Check` uses empty contracts to verify types and call sites. A full build requires external implementations. Match each partial declaration to its host namespace, type and member signatures. Preserve enum order because it determines the binary identifiers.

### Face and speech

All five files belong under `Wardrobe/Facial/`. Decode the Base64 strings and inflate the raw DEFLATE streams. Binary fields are little-endian and text uses UTF-8.

| File | Required data and matching rules |
| --- | --- |
| `RaidFaceData.g.cs` | `For(model)` returns an RF04 table. Shape names and order must match the renderer. Clip IDs are `3 × take + stage`. Curve channels are strictly increasing. The high bit of the tag marks a constant. See [RaidNativeFace.cs](../src/Wardrobe/Facial/RaidNativeFace.cs). |
| `RaidEyeData.g.cs` | `For(model)` provides the head vertex count, shape channels, 80 sample points across both eyes, deltas and joint weights. Point coordinates use signed 16-bit values in 0.05 mm units. `Water` supplies a separate compressed 128 × 64 RGBA32 image. See [RaidSignatureEyes.cs](../src/Wardrobe/Facial/RaidSignatureEyes.cs). |
| `RaidFaceDirections.g.cs` | `Direction` selects a persona by actor. `PersonalTake` resolves a role and cue, defaulting to `Rest`. `SpeechRange` returns two equal byte arrays concatenated in shape order. The first measures downward travel in 0.1 mm units and the second measures lip separation in 0.2 mm units. |
| `RaidLineData.g.cs` | `LineSheet(character)` returns an LV01 table for the speaker, keyed by relative audio path. Durations and timing fields use milliseconds. Tag indices refer to `LineTags` in the same file. See [RaidLineBook.cs](../src/Wardrobe/Facial/RaidLineBook.cs). |
| `RaidVoiceCues.g.cs` | `ReadLine` maps a relative audio path to the actor, facial take and action cue. An unknown path yields a null actor, `Rest` and `DirectionKey.None`. |

### Hands and rigging

These files belong under `Wardrobe/Rigging/`. Each pose row contains 35 values in order, covering three palm translations, three palm angles, five angles per digit and four additional thumb angles. Floating-point rows use millimetres and degrees. Signed short rows use hundredths of those units. Keep all glove indices in `Glove.Fitted` order. See [HandTwinGrip.cs](../src/Wardrobe/Rigging/HandTwinGrip.cs).

| File | Required data and matching rules |
| --- | --- |
| `HandCalibration.g.cs` | Supply `FirstPersonHandShape.profiles` with body and arm measurements and nine segment lengths. Populate `FirstPersonHandPose.grasps` in the 17 slots selected by `DefaultGrasp`. Each broad and slim grip holds a left row followed by a right row. `HandBodyPose.For` selects dimensions and angles by body and arm. `CommanderReverseGearMapper.TorsoDeltaR` is a 28 × 36 grid of radial offsets with 36 azimuths per height row. |
| `HandGloveFit.cs` | `Glove.Fitted` matches a grip by body and arm, vertex count and 30 joint radii. Radii use unsigned 16-bit values in 0.01 mm units. |
| `HandReceiverFit.cs` | `ReceiverGrip.Find` returns grip and support anchors, dimensions and calibration samples by weapon template ID or visual model. Each glove uses left and right rows in sequence. A leading `short.MinValue` selects the base pose. |
| `HandSupportProfiles.cs` | Select a support pose by model and attachment mesh or front cross-section. Width and height errors must each stay below 0.35 mm. `PrimaryContact.Index` maps a glove index to a primary-hand pose row. |
| `HandSupportProfiles2.cs` | Supply support poses and 32 roll parameters per glove. Use `2 × glove index + side` with 0 for left and 1 for right. `ArmEntry` returns two local axes, roll in degrees and cuff travel in metres. `ApplyJointContact` replaces the pose and sets the offset to `35 × row` only when paired calibration exists. |

### Weapons and bridge UI

| File | Required data and matching rules |
| --- | --- |
| `Wardrobe/Signature/HandSurfaceData.cs` | `CommanderView.ArtSurfaces` maps a visual model to a mesh digest, two contact points, their sizes and a tilt angle. |
| `Wardrobe/Signature/SignatureSectionData.cs` | `SignatureVisual.Sections` maps each mesh digest to a start and count in the triangle index array of submesh 0. Ranges must stay within bounds and contain whole triangles. |
| `Wardrobe/Signature/SignatureWindowData.cs` | `SignatureVisual.PaneByMesh` maps each mesh digest to local axes, offsets, shape, cut ranges, arc runs and contour. Follow the [Pane constructor](../src/Wardrobe/Signature/SignatureWindow.cs). |
| `Menu/BridgeWatchProfile.cs` | Supply clockwise convex polygons in top-left coordinates with positive Y down. `Portrait` clips the image and `Button` defines the hit area. |
