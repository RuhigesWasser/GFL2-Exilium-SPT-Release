# 更新说明 / Release Notes — SPT 5.0 Demo R2

> 适用平台：SPT 5.0.0 / 5.0.1（Windows x64）  
> 版本：Demo R2（`0.27.1`）  
> 说明：本文件概括性记录自初始 SPT 5.0 Demo 正式版以来的全部主要更新内容。

---

## 中文

### 一、SPT 5.0.0 / 5.0.1 兼容性与服务端稳定性
- 完整支持 SPT 5.0.0 与 SPT 5.0.1，修复在 5.0.1 环境下服务端模组未加载及进入战局准备界面报错的问题。
- 修复部分环境下艾莫号舰桥主页回退至原版界面的问题。
- 加固服务端战局结算与装备校验，修复背包物品网格位置及堆叠错位、异常附件嵌套、空弹药盒重复生成及专武任务重复交付筛选问题。
- 统一服务端模组署名与许可信息。

### 二、整备室、全队等级与角色战斗系统

- 修复联机协战只能指定首位人形、切回同步后不显示队友外观的问题。点击联机队友外观即可搜索、预览和指定人形，也可更换衣装。选择「同步少前」可恢复队友自己的外观，选择「原版外观」可显示塔科夫装备。指定结果仅在本机对联机队友统一生效，不占用 AI 护航位。
- 整备室新增「全队等级」切换（Lv.3 / Lv.5），同步生效于战局内的素体防护、职业特性与专武阶位。
- 新增人形素体护甲减伤与脱战被动恢复能力，在安全脱战且未处于流血或受击状态时缓慢恢复非黑毁部位，不额外消耗战地医疗次数。
- 实装 Demo 版分职业战斗特性、弹道与武器操控加成、医疗战地救治以及指挥官被动加成。
- 新增近战刀锋人形专属配装与近身作战能力，支持无枪械依赖独立出战。
- 整备室与舰桥执勤列表新增人形搜索栏；重构舰桥唱片机界面，新增黑胶唱盘动效、专辑封面展示、单曲循环/顺序播放/随机播放模式及按专辑或单曲编排的自选播放列表；优化出场与检视重播按钮布局并加入防抖保护；修复全息部署星图与音乐弹窗区域显示问题。
- 新增 165 项演出道具与场景资源支持，完善舰桥粒子效果与退出场景时的资源清理。
- 全面升级中英文界面、字幕、战术轮盘与 HUD 的字体渲染与回退表现。

### 三、护航 AI、协同作战与转图体验
- 完善对可选 AI 模组（SAIN / BigBrain）的兼容适配：安装 SAIN 时协同利用其有效感知、听觉与转向能力并隔离控制权冲突；未安装 SAIN 时完整保留独立的护航 AI 行为。
- 新增护航听觉感知与小队声源共享，可响应敌方枪声、脚步声、近距动静与语音线索；新增失视重搜、按路线排查与掩体探头机制，减少敌人脱离视野后原地停滞的问题。
- 新增分职业跟随作战走位：尖兵主动前压追击、狙击侧移寻找射界、防卫前出掩护指挥官、医疗近身待命支援，超出作战范围后自动返队；优化小队协同分工、受击反馈、友军射界避让与决策切换。
- 全面提升护航索敌、转向、遇袭反击、开火响应、冲刺跟随与过弯连续性，修复近距离迟迟不开火、近身盲区失察、无效拒发、开火中断、异常冲刺以及控制权冲突等问题。
- 支持进图前护航预加载、卡点脱困与跟随距离回归，支持全体存活人类玩家到达撤离点后的跨图转移。
- 增强倒地救援与其他防暴毙类模组的兼容性，并在配置菜单中新增隔墙高亮倒地队友信标开关。

### 四、专武、外观、动作与画面表现
- 修复在整备室切换部分霰弹枪与步枪专武涂装时导致客户端闪退的问题。
- 修复切换武器槽位、更换瞄具、穿脱装备及角色倒地后残留隐藏模型或配件消失的问题。
- 修复战局内护航人形持手枪时的双臂姿势错位并保留大厅编队预览待机姿态；优化斜握把、垂直握把及手部贴合动作、第一人称武器阴影与指挥官第三人称姿态，修复部分服装预览异常。
- 优化战局明暗过渡、室内外光照及头发、脸部与眼部受光，修复 HBAO 下角色面部偏黑问题；优化专武与角色模型之间的光照对齐衔接；改进 DX11 / DX12 渲染兼容性与加载异常回退。

### 五、音频与背景音乐
- 战局指挥官语音（含呼吸、受伤与死亡语音）跟随游戏的「聊天音量」。队友语音仍叠加 F12 的 `TeammateVoiceVolume`，敌方语音保持原有音量。
- 在 F12 的「GFL2 Character Wardrobe → Audio」中，`SelfFootstepVolume` 调整第一人称自身脚步，`TeammateFootstepVolume` 调整护航队友及同组联机玩家的脚步。两项均为 0–1.5 倍，默认 1，0 静音，下一步生效。两项独立于聊天音量，只改变本机播放，保留敌方脚步和 AI 听觉。
- 衣柜、舰桥与艾莫号音频选项补充中文悬停提示，沿用已有配置键。
- 新增战局内友军/护航队友语音独立音量控制，支持在游戏声音设置的「聊天音量」与 F12 配置菜单中即时调节并叠乘生效（同时服从游戏整体音量，不影响敌方语音、枪声与脚步声）。
- 实装 Demo 版专武自定义枪声，全面校准战局脚步声响度与材质响应（含雪地、沥青、玻璃、沼泽及重落地回退），优化本地呼吸音控制与按编队自动过滤语音，清理部分饮食与医疗用品音频中的多余人声，并隔离角色语音声道。
- 更新艾莫号音乐播放组件，优化默认响度、舰桥/藏身处/商人界面间的互斥切歌体验、顺序与随机列表连播以及音频输出设备切换与静音恢复。

### 六、性能与加载优化
- 全面优化战局内物理、骨架、光照、材质、字幕排版、专武复用与进图加载的运行时开销，减轻交火与加载卡顿。

---

## English

### 1. SPT 5.0.0 / 5.0.1 Compatibility & Server Stability
- Added full compatibility with both SPT 5.0.0 and SPT 5.0.1, resolving server mod loading failures on 5.0.1 and raid ready-screen errors.
- Fixed an issue where the Elmo Bridge main menu could fall back to the vanilla interface under SPT 5.0.1.
- Hardened post-raid settlement and inventory validation, fixing grid/stack position drift, invalid attachment nesting, empty ammo-box regeneration, and repeatable quest hand-in filtering for signature items.
- Unified server mod contributor attribution and license metadata.

### 2. Refitting Room, Squad Tier & Doll Combat Systems

- Fixed co-op appearance selection being locked to the first Doll and failing to resume sync. Open the co-op appearance picker to search, preview and confirm a Doll or change her outfit. Choose Sync to show each teammate's own selection or Original to show EFT gear. The override applies locally to co-op teammates and leaves AI escort slots unchanged.
- Added a Squad Tier selector (Lv.3 / Lv.5) in the Refitting Room header that switches frame armor, class traits, and signature weapon tier together for the next sortie.
- Added frame armor mitigation and passive out-of-combat limb recovery (restores non-blacked limbs gradually while safely out of combat and not bleeding, without consuming field care charges).
- Implemented Demo class traits, ballistics and handling bonuses, automated medic field care, and commander passives.
- Added standalone blade-doll loadouts and close-quarters melee combat support without requiring a firearm donor.
- Added doll search bars to the Refitting Room and Bridge duty roster; redesigned the Bridge jukebox modal with a turntable, album artwork, single-loop/sequential/shuffle play modes, and a customizable per-track/per-album playlist; refined entrance/inspection replay controls and fixed holographic deployment map and music modal framing issues.
- Added support for 165 performance prop and scene assets along with improved bridge particle rendering and teardown.
- Overhauled CJK and English typography fallback across the Bridge, Jukebox, Refitting Room, subtitles, command wheel, and HUD.

### 3. Escort AI, Combat Responsiveness & Transit
- Added full compatibility with optional SAIN and BigBrain installations without control conflicts, while preserving complete standalone escort AI behavior when SAIN is not installed.
- Added escort hearing perception and squad sound sharing for hostile gunfire, footsteps, nearby movement, and voice cues, along with post-sight-loss reacquisition, route-based search, and cover-peeking behavior.
- Added role-aware combat positioning while following: Vanguard pursues threats, Sniper repositions for firing lanes, Defender screens ahead of the Commander, and Medic holds close support, with automatic regrouping beyond range; improved squad coordination, hit feedback, friendly firing-lane safety, and decision transitions.
- Improved threat detection, combat turning, counter-fire speed, trigger responsiveness, sprint following, and cornering continuity; fixed close-range firing stalls, blind spots, spurious shot rejections, burst interruptions, rogue sprinting, and native AI conflicts.
- Added pre-raid escort preloading, traversal unstuck recovery, and map-to-map transit when all surviving human players reach a transit point.
- Improved downed-rescue interoperability with third-party survival mods and added a configuration toggle for through-cover downed teammate beacons.

### 4. Signature Weapons, Appearance, Rigging & Rendering
- Fixed a client crash when switching finishes on certain shotgun and rifle signature weapons in the Refitting Room.
- Fixed detached weapon parts, missing sights, and lingering hidden-wear states after weapon swaps, equipment changes, or character death.
- Fixed in-raid escort pistol two-hand pose alignment while preserving native idle poses in lobby previews; refined angled-foregrip and vertical-foregrip hand poses, first-person weapon shadow poses, commander world posture, and outfit preview stability.
- Refined raid dark/bright lighting transitions, indoor/outdoor ambient response, and hair/face/eye illumination; fixed HBAO darkening on character faces; aligned signature weapon lighting with character ambient response; improved DX11 / DX12 rendering compatibility and safe rollback on asset attach failure.

### 5. Audio & Soundtrack
- In-raid commander voice lines, breathing, pain and death sounds follow Chat Volume. Ally voices retain the additional F12 `TeammateVoiceVolume` multiplier. Enemy voices are unchanged.
- In F12 under GFL2 Character Wardrobe → Audio, `SelfFootstepVolume` controls first-person footsteps and `TeammateFootstepVolume` controls escorts and co-op squadmates. Both take effect on the next step and range from 0 (mute) to 1.5, with 1 as the default. These local playback controls are independent of Chat Volume and leave enemy footsteps and AI hearing unchanged.
- Added Chinese hover tips for wardrobe, bridge and Elmo audio settings. Existing configuration keys are preserved.
- Added independent live volume control for in-raid allied and escort teammate voices, stacking EFT's Chat Volume setting with an F12 configuration multiplier while obeying Overall Volume without affecting enemy voices, gunshots, or footsteps.
- Added Demo custom signature weapon audio, calibrated footstep loudness and surface response across snow, asphalt, glass, swamp, and heavy landings, refined local breath handling and squad-aware voice filtering, cleaned stray vocal cues from selected consumable sounds, and isolated character voice routing.
- Updated the Elmo Bridge audio module with tuned default loudness, mutually exclusive music transitions across Bridge/Hideout/Trader screens, sequential and shuffled playlist playback, and audio output device recovery.

### 6. Performance & Loading
- Optimized runtime performance and loading responsiveness across physics, rigging, lighting, materials, subtitle layout, signature weapon caching, and raid entry.
