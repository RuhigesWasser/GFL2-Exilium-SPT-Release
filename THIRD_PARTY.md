# 第三方声明 / Third-party notices

## 中文

SPT 4.1.6 Demo R4 沿用原有艾莫号唱片曲库素材，游戏原声由已安装的本地客户端直接读取。配音、角色名称与台词权利均归各自权利人所有。第三方 AI 与护航扩展模组由使用者自行获取并安装。

[项目许可](LICENSE)适用于本项目中有权按该协议授权的原创部分。下列代码和外部依赖保留各自的许可与权利声明。

- **KawaiiPhysics** 的 Unity 移植部分沿用 [pafuhana1213/KawaiiPhysics](https://github.com/pafuhana1213/KawaiiPhysics) 的 [MIT 许可与版权声明](licenses/KawaiiPhysics.txt)。相关实现包括[角色物理](src/Wardrobe/Physics/) 中的 `KawaiiPhysicsSolver.cs`、`SecondaryPhysics.cs`、`LowerDrape.cs`、`RaidHairMotion.cs` 以及 [`HipSeam.cs`](src/Wardrobe/Core/HipSeam.cs)。请随涉及这些移植部分的副本保留声明。
- **材质适配**沿用原项目对 TricolourSky 的 [AstralDivide V0.3.0](https://github.com/TricolourSky/AstralDivide/tree/V0.3.0) 的致谢。此源码包不含其材质或模型。
- **字体**需自备 Alte DIN 1451、Barlow Semi Condensed、Rajdhani 和 Tomorrow。使用配套字体时请同时保留各自的 OFL 文本。清单在 [runtime.txt](build/runtime.txt) 中。
- **外部组件**包括 SPT、BepInEx、Harmony、BigBrain、Waypoints、EngineFixes、Fika、可选的 SAIN、游戏与 Unity 程序集、Opus 及编译工具。请通过各自的正式渠道获取并遵守对应条款。
- 《逃离塔科夫》和《少女前线 2：追放》的名称、游戏内容及素材归各自权利人所有。项目代码的许可不授予复制或分发第三方素材的权限。

## English

SPT 4.1.6 Demo R4 retains the existing Elmo Bridge record collection, and native soundtrack audio is read directly from the installed game client. Rights to voice recordings, character names, and dialogue remain with their respective owners. Optional third-party AI and escort extension mods are obtained and installed separately by the user.

The [project license](LICENSE) covers original portions for which the project can grant those rights. Third-party code and external dependencies retain their own terms.

- **KawaiiPhysics** portions of the Unity port retain the [MIT license and copyright notice](licenses/KawaiiPhysics.txt) of [pafuhana1213/KawaiiPhysics](https://github.com/pafuhana1213/KawaiiPhysics). Related [physics files](src/Wardrobe/Physics/) include `KawaiiPhysicsSolver.cs`, `SecondaryPhysics.cs`, [`HipSeam.cs`](src/Wardrobe/Core/HipSeam.cs), `LowerDrape.cs` and `RaidHairMotion.cs`. Keep the notice with copies that include the port.
- **Material adaptation** credits TricolourSky and [AstralDivide V0.3.0](https://github.com/TricolourSky/AstralDivide/tree/V0.3.0). Its materials and models are outside this source distribution.
- **Fonts** require Alte DIN 1451, Barlow Semi Condensed, Rajdhani and Tomorrow. Retain the corresponding OFL texts with the fonts as listed in [runtime.txt](build/runtime.txt).
- **External components** include SPT, BepInEx, Harmony, BigBrain, Waypoints, EngineFixes, Fika, optional SAIN, the game and Unity assemblies, Opus and compiler tools. Obtain these from their respective providers under the applicable terms.
- The names, game content and assets of Escape from Tarkov and Girls' Frontline 2: Exilium belong to their respective rights holders. The project license grants no rights to reproduce or redistribute those materials.
