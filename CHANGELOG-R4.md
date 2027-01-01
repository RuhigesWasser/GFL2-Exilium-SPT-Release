# 更新说明 / Release Notes — SPT 4.1.6 Demo R4

> 适用平台：SPT 4.1.6（Windows x64 / Unity Mono / BepInEx 5）  
> 版本：Demo R4  
> 说明：本文件概括性记录自 SPT 4.1.6 Demo R3 正式版以来的全部主要更新内容。

---

## 中文

### 一、整备室、全队等级与角色战斗系统
- 护航编队支持 1–4 名人形自由组队并允许重复职业；整备室新增「全队等级」切换（Lv.3 / Lv.5，默认 Lv.3），同步生效于战局内的素体防护、职业特性与专武阶位。
- 实装 Demo 版分职业战斗特性、专武弹道与武器操控加成，以及指挥官被动加成；编队内存在多名同职业人形时，指挥官同职业被动自动去重，仅计算一次。
- 实装医疗人形战地救治与黑肢手术能力，并新增人形脱战素体被动恢复机制，在安全脱战且未处于流血或受击状态时缓慢恢复非黑毁部位。
- 重做刀锋人形近战表现与专属配装，支持近身格斗作战并独立出击。
- 新增联机队友外观本地选择器：点击联机队友外观即可搜索、预览、指定人形及更换衣装，也可选择「同步少前」恢复队友自身外观或切换为「原版外观」显示塔科夫装备；设置仅在本机生效，不占用 AI 护航席位。
- 整备室新增重播出场与人形检视按钮；舰桥仓库下方新增「装备 / 任务 / 技能」独立快捷入口，操作更顺手。
- 补全中英文界面、HUD、战术轮盘排版及 F12 配置项中文悬停提示。
- 主角默认外观回归男性指挥官，并保持指挥官原版武器配置。

### 二、护航 AI、协同作战与兼容适配
- 新增护航听觉感知与小队声源共享，可响应敌方枪声、脚步声、近距动静与语音线索；新增目标脱离视野后的失视重搜与分职业侧移绕行，减少交战卡停。
- 升级多部位可见瞄准逻辑，当目标躯干被掩体遮挡时优先转打可见头部；全面优化连续瞄准、转向跟枪与近距离接敌响应速度。
- 修复护航空弹匣换弹后误判卡弹导致无法继续开火的问题。
- 优化连续冲刺跟随、过门与复杂障碍物脱困表现，改善长距离伴随体验。
- 强化停火控制与单人指令锁定，执行严格停火并支持针对单个护航队友锁定战术指令。
- 升级队友互救系统，在有人倒地时按可达路径自动挑选最合适的护航前往施救。
- 支持与可选 SAIN 4.5.1 协同适配，同时在未安装 SAIN 时完整保留独立的护航 AI 行为，并兼容社区护航扩展模组并存。

### 三、舰桥画质、战局光影、专武与动作表现
- 舰桥新增原生 FXAA 抗锯齿，并在高画质档位默认开启 1.25x 超采样，显著减轻发丝、描边与背景栏杆锯齿；两项均可在 F12 配置菜单中即时开关，进入战局后自动释放临时缓冲。
- 升级战局光影系统与配套 L1 光照包，全面改善晴天、阴天、黄昏及室内外切换时的明暗过渡，修正彩色灯光环境下的角色肤色表现。
- 优化专武在昏暗与夜间场景下的暗场光照对齐，使专武与角色受光更加自然协调。
- 改进舰桥人物视线表现，优化长发、下摆与肩臂之间的穿插问题。
- 优化武器握持与装填时的手部贴合动作，修复角色倒地时的异常裁剪，并完善离开舰桥时的场景特效清理。

### 四、音频、脚步、消耗品清音与字幕
- 战局指挥官语音（含呼吸、受伤与死亡语音）跟随游戏的「聊天音量」。队友语音同时受「聊天音量」与 F12 中 `TeammateVoiceVolume` 独立倍率叠乘控制，不影响敌方语音、枪声与脚步声。
- 新增 F12 自身脚步音量（`SelfFootstepVolume`）与队友脚步音量（`TeammateFootstepVolume`）独立调节（0–1.5 倍，默认 1，0 静音，下一步生效）；两项独立于聊天音量，仅影响本机播放，不改变敌方脚步与 AI 听觉。
- 新增 13 套鞋靴声学配置，全面重校准各材质脚步声以及雪地、雨天与重落地听感表现。
- 新增 15 条清音版消耗品音效，去除人形使用饮食与医疗物品时的男性人声。
- 保持中文界面与中文字幕显示，并在整备室与战局中统一禁用中文配音。
- 补全 Kaban 与 Reshala 英文语音字幕，修复局内切换语言时的字幕同步问题。
- 沿用 Demo R3 的艾莫号唱片机、曲库与默认音量设定。

### 五、服务端稳定性、战后结算与跨图转移
- 强化专武出战配装完整校验，遇到异常配置时自动安全回退并保留可用装备；修复专武预装弹药重复生成的问题。
- 加固战后物资结算校验并修复英文结算邮件显示问题，避免初始物资与附件重复结算。
- 修复 Scav 模式、跨图转移以及非房主联机大厅中的编队预览异常，完善跨图转移时的玩家与护航席位判定。
- 新生成的重复任务自动排除已注册的护航专武及私有配件，避免要求上交或奖励玩家无法获取的专属物品。
- 统一服务端模组开发组署名。

### 六、性能与构建资产变更
- 全面优化物理、骨架、光照与渲染的运行时开销，减轻交火与切换界面时的帧率波动。
- 自备资产构建的运行时清单更新至 10,082 项，包含新版战局 L1 光照包、15 条清音消耗品 WAV 与鞋靴配置文件；升级时请勿混用旧版光照资源，并确保客户端与服务端来自同一次构建。

---

## English

### 1. Refitting Room, Squad Tier & Doll Combat Systems
- Escort squads now support 1–4 Dolls with duplicate tactical classes allowed; added a Squad Tier selector (Lv.3 / Lv.5, default Lv.3) in the Refitting Room that updates frame protection, class traits, and signature weapon tier together for the raid.
- Implemented Demo class traits, signature weapon ballistics and handling bonuses, and Commander passives; duplicate classes in the same squad automatically deduplicate Commander passives so each class bonus applies once.
- Added automated Medic field care with blacked-limb surgery, plus passive out-of-combat frame recovery that gradually restores non-blacked limbs while safely out of combat and not bleeding or taking fire.
- Reworked close-quarters melee combat and loadouts for Blade Dolls so they can deploy and fight effectively in melee.
- Added a local co-op teammate appearance picker: search, preview, assign a Doll, and switch outfits for co-op teammates, or choose Sync to restore each teammate's own look or Original to display vanilla Tarkov gear; choices apply locally without occupying AI escort slots.
- Added entrance and inspection replay buttons in the Refitting Room, along with standalone Gear, Tasks, and Skills shortcut buttons beneath the Bridge Stash view.
- Completed Chinese and English localization, HUD and command wheel typography, and Chinese hover tooltips in the F12 configuration menu.
- Restored the male Commander as the default protagonist appearance while preserving vanilla Commander weapon setups.

### 2. Escort AI, Squad Tactics & Compatibility
- Added escort hearing perception and squad sound sharing for hostile gunfire, footsteps, nearby movement, and voice cues, along with post-sight-loss reacquisition and role-aware flanking/repositioning.
- Upgraded multi-part visibility targeting so escorts prioritize an exposed head when the target's torso is obstructed; improved continuous aim tracking and close-range combat responsiveness.
- Fixed an issue where escorts could misidentify an empty-magazine reload as a weapon malfunction and stop firing.
- Improved sustained sprint following, doorway traversal, and obstacle unstuck recovery during movement.
- Tightened hold-fire enforcement and added per-member command locking for individual escort orders.
- Upgraded downed-teammate rescue selection to pick the best escort based on navigable pathing.
- Added optional compatibility with SAIN 4.5.1 while preserving complete standalone escort AI when SAIN is not installed, and ensured coexistence with community escort extension mods.

### 3. Bridge Visuals, Raid Lighting, Signature Weapons & Animation
- Added native FXAA anti-aliasing for the Elmo Bridge and 1.25x supersampling on high quality tiers, significantly reducing aliasing on hair, outlines, and background railings; both toggles take effect live in the F12 menu and release temporary buffers automatically upon entering a raid.
- Upgraded raid lighting and the matching L1 lighting bundle to improve bright/dark transitions across clear, overcast, dusk, indoor, and outdoor scenes, as well as character skin tones under colored lights.
- Improved signature weapon lighting alignment in dark and low-light environments so weapons match character illumination naturally.
- Refined Bridge character gaze and reduced clipping between long hair, skirts/hems, shoulders, and arms.
- Improved weapon grip and reload hand contact, fixed clipping artifacts when characters are downed, and ensured proper cleanup of Bridge visual effects when leaving the scene.

### 4. Audio, Footsteps, Cleaned Consumables & Subtitles
- In-raid Commander voice lines (including breathing, pain, and death) now follow the game's Chat Volume. Teammate voices stack Chat Volume with the independent F12 `TeammateVoiceVolume` multiplier without affecting enemy voices, gunfire, or footsteps.
- Added independent F12 controls for first-person footsteps (`SelfFootstepVolume`) and teammate footsteps (`TeammateFootstepVolume`), ranging from 0 (mute) to 1.5 (default 1, applied on the next step); both are independent of Chat Volume, affect local playback only, and leave enemy footsteps and AI hearing unchanged.
- Added 13 footwear acoustic profiles and recalibrated footsteps across all surface materials, snow, rain, and heavy landings.
- Added 15 cleaned consumable audio clips removing stray male vocal cues when Dolls use food, drinks, and medical items.
- Kept Chinese UI text and subtitles enabled while disabling Chinese voice playback across both the Refitting Room and raids.
- Added missing English voice subtitles for Kaban and Reshala and fixed in-raid subtitle language synchronization when switching languages.
- Retained the Demo R3 Elmo Bridge jukebox, music library, and default loudness settings.

### 5. Server Stability, Post-Raid Settlement & Map Transit
- Hardened pre-raid signature weapon loadout validation with safe fallback that preserves usable gear on invalid items, and fixed duplicate preloaded ammunition on signature weapons.
- Hardened post-raid item settlement and fixed English settlement mail formatting, preventing duplicate starter items and attachments.
- Fixed squad preview issues in Scav raids, map-to-map transit, and non-host co-op lobbies, and refined seat validation during map transit.
- Excluded registered escort signature weapons and their private parts from newly generated repeatable quest handover and reward pools.
- Unified server module contributor attribution.

### 6. Performance & Build Asset Changes
- Optimized runtime overhead across physics, rigging, lighting, and rendering to reduce frame hitches during firefights and scene transitions.
- Updated the self-supplied runtime asset manifest to 10,082 files, including the updated raid L1 lighting bundle, 15 cleaned consumable WAV clips, and footwear profiles; do not mix older lighting bundles when upgrading, and always pair client and server outputs from the same build.
