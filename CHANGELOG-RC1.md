# 更新说明 / Release Notes — SPT 5.0 Demo RC1

> 适用平台：SPT 5.0.0 / 5.0.1（Windows x64）  
> 版本阶段：Demo 候选发布版（RC1）  
> 说明：本文件概括性记录自初始 SPT 5.0 Demo 源码版以来的全部主要更新内容。

---

## 中文

### 一、SPT 5.0.0 / 5.0.1 兼容性与服务端稳定性
- 完整支持 SPT 5.0.0 与 SPT 5.0.1，修复在 5.0.1 环境下服务端模组未加载及进入战局准备界面报错的问题。
- 修复部分环境下艾莫号舰桥主页回退至原版界面的问题。
- 加固服务端战局结算与装备校验，修复背包物品网格位置及堆叠错位、异常附件嵌套与空弹药盒重复生成问题。
- 统一服务端模组署名与许可信息。

### 二、整备室、全队等级与角色战斗系统
- 整备室新增「全队等级」切换（Lv.3 / Lv.5），同步生效于战局内的素体防护、职业特性与专武阶位。
- 新增人形素体护甲减伤与脱战被动恢复能力，在安全脱战且未处于流血或受击状态时缓慢恢复非黑毁部位，不额外消耗战地医疗次数。
- 实装 Demo 版分职业战斗特性、弹道与武器操控加成、医疗战地救治以及指挥官被动加成。
- 新增近战刀锋人形专属配装与近身作战能力，支持无枪械依赖独立出战。
- 整备室与舰桥执勤列表新增人形搜索栏；重构舰桥唱片机界面，新增黑胶唱盘动效与专辑封面展示；优化出场与检视重播按钮布局并加入防抖保护。
- 新增 165 项演出道具与场景资源支持，完善舰桥粒子效果与退出场景时的资源清理。
- 全面升级中英文界面、字幕、战术轮盘与 HUD 的字体渲染与回退表现。

### 三、护航 AI、协同作战与转图体验
- 完善对可选 AI 模组（SAIN / BigBrain）的兼容适配：安装 SAIN 时协同利用其有效感知与转向能力并隔离控制权冲突；未安装 SAIN 时完整保留独立的护航 AI 行为。
- 新增分职业跟随作战走位：尖兵主动前压追击、狙击侧移寻找射界、防卫前出掩护指挥官、医疗近身待命支援，超出作战范围后自动返队。
- 全面提升护航索敌、转向、遇袭反击与开火响应速度，修复近距离迟迟不开火、近身盲区失察、无效拒发、开火中断、异常冲刺以及控制权冲突等问题。
- 支持进图前护航预加载、卡点脱困与跟随距离回归，支持全体存活人类玩家到达撤离点后的跨图转移。
- 增强倒地救援与其他防暴毙类模组的兼容性，并在配置菜单中新增隔墙高亮倒地队友信标开关。

### 四、专武、外观、动作与画面表现
- 修复在整备室切换部分霰弹枪与步枪专武涂装时导致客户端闪退的问题。
- 修复切换武器槽位、更换瞄具、穿脱装备及角色倒地后残留隐藏模型或配件消失的问题。
- 优化手枪、斜握把、垂直握把及手部贴合动作、第一人称武器阴影与指挥官第三人称姿态，修复部分服装预览异常。
- 改进战局光照适配与 DX11 / DX12 渲染兼容性，增强加载异常时的安全回退。

### 五、音频与背景音乐
- 实装 Demo 版专武自定义枪声、第一人称脚步质感调校、本地呼吸音控制与按编队自动过滤语音，并隔离角色语音声道。
- 更新艾莫号音乐播放组件，优化默认响度、舰桥/藏身处/商人界面间的互斥切歌体验，以及音频输出设备切换与静音恢复。

### 六、性能与加载优化
- 全面优化战局内物理、骨架、光照、材质、字幕排版、专武复用与进图加载的运行时开销，减轻交火与加载卡顿。

---

## English

### 1. SPT 5.0.0 / 5.0.1 Compatibility & Server Stability
- Added full compatibility with both SPT 5.0.0 and SPT 5.0.1, resolving server mod loading failures on 5.0.1 and raid ready-screen errors.
- Fixed an issue where the Elmo Bridge main menu could fall back to the vanilla interface under SPT 5.0.1.
- Hardened post-raid settlement and inventory validation, fixing grid/stack position drift, invalid attachment nesting, and empty ammo-box regeneration.
- Unified server mod contributor attribution and license metadata.

### 2. Refitting Room, Squad Tier & Doll Combat Systems
- Added a Squad Tier selector (Lv.3 / Lv.5) in the Refitting Room header that switches frame armor, class traits, and signature weapon tier together for the next sortie.
- Added frame armor mitigation and passive out-of-combat limb recovery (restores non-blacked limbs gradually while safely out of combat and not bleeding, without consuming field care charges).
- Implemented Demo class traits, ballistics and handling bonuses, automated medic field care, and commander passives.
- Added standalone blade-doll loadouts and close-quarters melee combat support without requiring a firearm donor.
- Added doll search bars to the Refitting Room and Bridge duty roster, redesigned the Bridge jukebox modal with a turntable and album artwork, and refined entrance/inspection replay controls.
- Added support for 165 performance prop and scene assets along with improved bridge particle rendering and teardown.
- Overhauled CJK and English typography fallback across the Bridge, Jukebox, Refitting Room, subtitles, command wheel, and HUD.

### 3. Escort AI, Combat Responsiveness & Transit
- Added full compatibility with optional SAIN and BigBrain installations without control conflicts, while preserving complete standalone escort AI behavior when SAIN is not installed.
- Added role-aware combat positioning while following: Vanguard pursues threats, Sniper repositions for firing lanes, Defender screens ahead of the Commander, and Medic holds close support, with automatic regrouping beyond range.
- Improved threat detection, combat turning, counter-fire speed, and trigger responsiveness; fixed close-range firing stalls, blind spots, spurious shot rejections, burst interruptions, rogue sprinting, and native AI conflicts.
- Added pre-raid escort preloading, traversal unstuck recovery, and map-to-map transit when all surviving human players reach a transit point.
- Improved downed-rescue interoperability with third-party survival mods and added a configuration toggle for through-cover downed teammate beacons.

### 4. Signature Weapons, Appearance, Rigging & Rendering
- Fixed a client crash when switching finishes on certain shotgun and rifle signature weapons in the Refitting Room.
- Fixed detached weapon parts, missing sights, and lingering hidden-wear states after weapon swaps, equipment changes, or character death.
- Refined pistol, angled-foregrip, and vertical-foregrip hand poses, first-person weapon shadow poses, commander world posture, and outfit preview stability.
- Improved raid lighting adaptation, DX11 / DX12 rendering compatibility, and safe rollback on asset attach failure.

### 5. Audio & Soundtrack
- Added Demo custom signature weapon audio, first-person footstep tuning, local breath handling, squad-aware voice filtering, and dedicated voice channel routing.
- Updated the Elmo Bridge audio module with tuned default loudness, mutually exclusive music transitions across Bridge/Hideout/Trader screens, and audio output device recovery.

### 6. Performance & Loading
- Optimized runtime performance and loading responsiveness across physics, rigging, lighting, materials, subtitle layout, signature weapon caching, and raid entry.
