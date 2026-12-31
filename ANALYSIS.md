# 5.0 枪械隐藏属性、真实人机、动画倍速与原生面板分析

基线：客户端 `1.3.5.1-48982-6fb17acb`，服务端 `SPTarkov.Server.Core 5.0.0`，Unity `6000.5.7f1`。以下所有 5.0 RVA 均直接由本机 `GameAssembly.dll` 与 `global-metadata.dat` 反汇编核实，**插件本身不按地址硬编码补丁**，均通过名称与签名由 Harmony/Il2CppInterop 绑定。

---

## 1.0.0 模块边界与热切换

[Plugin](src/Plugin.cs) 仅组装三个模块、注册配置并观察原生编辑器和登出事件。[Workbench](src/Editor/Workbench.cs) 持有当前编辑器，分别分发 `Update`、`LateUpdate`、关闭、登出和卸载；模块之间不传递武器、计算结果、预览对象或菜单状态。工作台定位共用无状态的 [BenchAnchor](src/Hideout/BenchAnchor.cs)。

- [EditorModule](src/Editor/EditorModule.cs) 在 Unity 主线程检测开关，首次启用才安装本模块的 Harmony 补丁。三组补丁所有者分别为 `.background`、`.stats`、`.presets`。停用先关闭回调入口再清理资源，重复启用不重复打补丁；卸载时按所有者移除。初始化失败只回滚本模块，等显式关闭再开启时重试。
- [BackgroundModule](src/Workshop/BackgroundModule.cs) 只管理取景、布景、预览相机和相关输入。停用时放弃待处理的预载观察、复位请求和右拖状态，恢复已借用的预览参数，清除快照。原生地图和预设展示模型不由它释放。
- [StatsModule](src/Stats/StatsModule.cs) 独占配件配置、对比面板与本机写入。热切换只检查当前本机手持武器及匹配的动画组件；后坐按已写字段掩码恢复，动画仅在实例、物品及当前值与写入记录一致时还原。人机重新计算，不重放拔枪动作；未绑定的武器等游戏正常初始化。`ApplyInGame: false` 不安装角色写入补丁。
- [PresetModule](src/Hideout/PresetModule.cs) 只管理草稿、展示、菜单和试用。禁用令旧交互回调失效，撤回展示及未交接的加载。进入游戏收放枪流程后不再强拆。登出即使模块已暂停也释放草稿。原生界面的开关不等于清除草稿。

构建检查仅用[日志入口替身](tests/Isolation/Plugin.cs)代替组装点，将三个模块各自与公共服务、真实客户端引用单独编译，防止新增直接依赖。[模拟切换](tests/Modules/Check.cs)验证可观察行为，不替代 Unity 实机复核。

## 1. 服务端模板、6 项连续后坐参数与可选稳定段发数

`SPT_Data/database/templates/items.json` 中 178 个含 `RecolDispersion` 的武器模板经真实 `SPTarkov.Server.Core` `JsonUtil` 往返无损。客户端 5.0 在以下 4 个非内联入口写入实例级后坐处理器（不改共享 `WeaponTemplate`）：

| 入口 | 5.0 RVA | 作用 |
|---|---|---|
| `ShotEffector.SubscribeToWeapon` | `0x1E93C80` | 切枪时读取模板散布与角度 |
| `ShotEffector.OnWeaponParametersChanged` | `0x1E941A0` | 武器参数变化时重算后坐 |
| `ShotEffector.CalculateRecoilParameters` | `0x1E94510` | 重算基础角度区间 |
| `ProceduralWeaponAnimation.InitWeaponData` | `0xEE96D0` | 在 Subscribe 之后写入回正速度与阻尼 |

### 计算边界与 48982 阻尼核对（0.11.0）

- [Rules.cs](src/Stats/Rules.cs) 把分组和逐件覆盖编成 tpl 索引。整枪面板、悬停克隆、实例后坐、真实人机与动画共用同一个累加器，未命中的字段不作限幅。`Weapon.RecoilBase` 取模板上、后两项之和；178 个模板的范围为 191–1818，中位数 522.5。默认曲线在 360 以下为 1，中位数约 1.148，最高 1.65。放大的对象是每件配件的加数和相对 1 的倍率差，不是基础武器数值。详见[偏置与分组配置](attachments.json#L6)。
- **旋转速度留存**：`NewRotationRecoilProcess.CalculateRecoil`（RVA `0xEE2DD0`）在 `0xEE31A4–0xEE31E9` 用 `Damping`（`+0x14`）乘速度三分量（`+0x2C/30/34`）。此后还有回正力项。0.10.0 将「增强阻尼」误写为增加留存；新版垂直和阻手改为下调，倾斜改为上调。
- **回正冲量留存**：`CalculateReturnTrajectory`（RVA `0xEE35F0`）在 `0xEE3748–0xEE3776` 用 `ReturnTrajectoryDumping`（`+0x8C`）乘 `_recoilOffsetImpulse`（`+0x108`）。该项旧版方向正确，新版用倍率替换固定加数，避免同一绝对改变量对低基准武器影响过大。两个乘数都是越小衰减越强。
- **回正速度另算**：`0xEE30E5–0xEE3148` 参与回正力计算，`0xEE37C0–0xEE37DE` 还影响偏移冲量的初值。因此更强的阻尼不等于更快回到同一像素，不能把单次衰减百分比当成最终散布或回正时间。
- [StatSpec.Limit](src/Stats/Stat.cs) 在偏置、加法和乘法全部完成后才衰减净变化。1.0.0 中，[SoftCap](attachments.json#L7-L10) 由每套规则单独读取，`0 ≤ Start < Max ≤ 1`，默认值分别为 `0.30`、`0.55`。连续属性在 `Start × |原值|` 内保持线性。超出部分记为 `d`，剩余空间 `h = (Max − Start) × |原值|`，实际额外变化为 `h × d / (h + d)`，斜率 `h² / (h + d)²` 从 1 平滑递减到 0。相对变化渐近 `Max`，不是硬截断。正负方向对称，原值为零时不做相对修正；最后仍遵守字段的绝对安全范围。
- 速度相对于 1，真实人机重仅受绝对范围约束。稳定段发数仍按整数、±1 发及原有 40% 离散限制处理。未命中字段不动，非人机字段的非常规原值不强制归一。[限幅回归](tests/Offline/BuildLimitCheck.cs) 校验曲线采样点、正负基准、逐级增益、正反抵消和单项/整枪一致性。
- [Recoil.cs](src/Stats/Recoil.cs) 在 `EnableStableIndexShot` 为真时才挂 `NewRecoilShotEffect.AddRecoilForce` 前置补丁。在首发计数自增前、`_autoFireShotIndex == 0` 时读取本机当前武器，写实例 `RecoilStableShotIndex`，不在连发途中切换。`RecoilStableIndexShot` 既决定何时进入稳定段，也可能用作渐进倍率的分母，故默认不启用，并限制合计变化为 ±1 发。离线往返覆盖 6 个连续字段和这 1 个整数字段，不能替代实机手感验证。

---

## 2. 真实人机（Evo Ergo / `ErgonomicWeight`）的 5.0 实证与实现

### 5.0 原生公式（直接反汇编核实）

在 5.0 `GameAssembly.dll` 中，`EFT.Player+FirearmController` 通过两个 `Deferred<float>` 延迟缓存驱动有效人机计算：

| 方法 | 5.0 RVA | 状态 | 5.0 实际逻辑 |
|---|---|---|---|
| `FirearmController.TotalErgonomicsFunc()` | `0x77A040` | 未内联（委托调用） | `max(0, Item.ErgonomicsTotal * (1 + DeltaErgonomics + Mount/BipodBonus + Player.ErgonomicsPenalty))`；双臂任意损毁时返回 `0` |
| `FirearmController.ErgonomicWeightFunc()` | `0x77A160` | 未内联（委托调用） | `Item.TotalWeight * (1f - sqrt(TotalErgonomics) / 25f)`（`sqrtss` + 除以常量 `25.0f`） |
| `FirearmController.RecalculateErgonomic()` | `0x77A...` (`CC=9`) | 未内联 | 标记两个 `Deferred<float>` 脏，并立即向 `Player.Physical.Aim(ErgonomicWeight)` 传入新的真实人机重 |
| `ProceduralWeaponAnimation.UpdateWeaponVariables()` | `0xEEACF0` (`CC=8`) | 未内联 | 先调 `RecalculateErgonomic()`，再将 `ErgonomicWeight` 写入 `pwa._ergonomicWeight`（`+0x41C`），随后 `UpdateSwayFactors()` 用它查询 `SWAY_STRENGTH_PER_KG` 与 `DISPLACEMENT_STRENGTH_PER_KG` |

### 为什么 Postfix `ErgonomicWeightFunc()` 是最干净的写入点

- `Deferred<float>` 内部持有的 `Func<float>` 委托指向 `ErgonomicWeightFunc` 的原生函数入口，Harmony 在 `0x77A160` 入口放置 trampoline 后，所有 `ErgonomicWeight` 重算（换枪、战局装拆配件、弹匣重量变化、架枪/收脚架、护甲人机惩罚变化、技能加成）都会自动命中我们的 Postfix。
- Postfix 直接以原版刚算好的 `__result` 为基底应用 `(raw + ΣAdd) × ΠMultiply`（钳制在 `[0.05, 30]`），因此**完整保留**了原版的护甲惩罚、技能、架枪与弹匣实重，且只对 `IsYourPlayer` 生效，不影响 AI 或远端玩家。
- 预设界面无人物护甲/技能上下文，按同一公式 `Weapon.TotalWeight * (1 - Sqrt(Max(0, Weapon.ErgonomicsTotal)) / 25)` 计算预览基底，再叠加 `attachments.json` 规则。

---

## 3. 切枪 / 据枪动画控制器倍速 — 可行性验证报告

本节回答“尝试修改动画控制器以加快部分条件下切枪/据枪动画播放速度”的技术可行性。经 5.0 互操作元数据与 `GameAssembly.dll` 反汇编确认，**切枪与据枪在 5.0 中走的是不同管线，可行性与风险明显分化**：

### 3.1 切枪动画速度（`DrawSpeed`）— **高可行性，推荐方式**

- **原生机制**：武器动画控制器（`FirearmsAnimator` 与第三人称 `PlayerAnimator`）拥有专门的浮点参数 **`SpeedDraw`**（`AnimationControllerParametersTable.FLOAT_SPEEDDRAW`）。
- **5.0 非内联写入链**：
  - `FirearmController.SetAnimatorAndProceduralValues()`（RVA `0x777DC0`，`CC=3`，未内联）：
    - 正常切枪：`SetSpeedParameters(_buffInfo.ReloadSpeed, _buffInfo.SwapSpeed)`
    - 手枪快速拔枪：`SetSpeedParameters(1f, GetWeaponDrawSpeedMultiplier(Item, false))`（RVA `0x777730`，`CC=2`）
    - 手臂损毁：`SetSpeedParameters(1f, 1f)`
  - `FirearmsAnimator.SetSpeedParameters(float reload, float draw)`（RVA `0x1D2FB50`，`CC=5`，未内联）
- **结论**：在 `SetAnimatorAndProceduralValues` Postfix 中检查 `IsYourPlayer` 且双臂未损毁，从 `FirearmsAnimator` 读出原版刚写入的 `FLOAT_SPEEDRELOAD` 与 `FLOAT_SPEEDDRAW`，仅对 `draw` 乘以倍率（安全区间 `[0.5, 3.5]`）并同步写回 `FirearmsAnimator` 与 `PlayerAnimator`。
- **优点与边界**：只影响切枪/收枪状态机节点的播放速率，**不污染换弹、开火、检视或待机状态**，且动画事件（`FireEventAction`）随状态时长同步触发；局限在于联机（Fika）下远端客户端看不到本地加速，极端倍率（> 2.5x）可能压缩状态过渡帧。

### 3.2 据枪动画速度（`AimingSpeed`）— **双轨分化**

5.0 客户端的据枪存在两套实现（由 `WeaponTemplate.WithAnimatorAiming` 区分）：

1. **程序化据枪（绝大多数枪械，`WithAnimatorAiming == false`）— 高可行性**
   - `ProceduralWeaponAnimation.UpdateWeaponVariables()`（RVA `0xEEACF0`）每轮都会从头计算：
     - `_aimingSpeed`（`+0x1B8`，RVA `0xEEB098`）：基于 `TotalWeight`、`TotalErgonomics` 与 `globals.Aiming` 的 `LightWeight/HeavyWeight/MinTime/MaxTime` 插值。
     - `_aimSwayBlender.Speed = SwayFalloff / _aimingSpeed`（RVA `0xEEB0A9..0xEEB0B5`）。
     - **5.0 新增 `WeaponAiming`**（`+0x98`）：由 `InitAimingWeaponData`（RVA `0xEEA210`）从 `WeaponTemplate.WeaponAimSettings` 读入 `InSpeedMultiplier` / `OutSpeedMultiplier`，再经 `UpdateAimWeight`（RVA `0xEFF640`）和 `WeaponAiming.CalculateAim`（RVA `0x1C03400`）驱动进/出镜曲线。
   - **0.6.0 修正**：`UpdateAimWeight` 在 `0xEFF65F` 调用 `get_AimingLerpSpeed`（`0xEEABB0`），后者在 `0xEEAC1E` 读取 `_aimingSpeed`，启用曲线时还在 `0xEEAC65..0xEEAC98` 乘以进镜委托的结果。若同时改两处，`1.045x` 会变成约 `1.092x`。现在只对本轮原生重算后的 `_aimingSpeed` 乘一次，同步重算 `_aimSwayBlender.Speed`。若 `_firearmAnimationData.Weapon` 为空或与当前枪不符则跳过，防止在原生提前返回时重复缩放。保留进镜曲线、退镜参数和共享模板。

2. **动画控制器据枪（少数特殊武器，`WithAnimatorAiming == true`）— 中高风险，不建议直接改 `Animator.speed`**
   - 经完整检索 5.0 `AnimationControllerParametersTable`，动画控制器对据枪仅有 `TRIGGER_AIMING_IN`、`TRIGGER_AIMING_OUT`、`FLOAT_IS_AIMING`、`FLOAT_PREV_AIMING_STATE`，**不存在独立的 `FLOAT_SPEEDAIM` 参数**。
   - 若强行加速这类武器的动画器据枪片段，只能修改整体 `IAnimator.speed`（且 `ObjectInHandsAnimator.SetAnimationSpeed` 已被内联），必须逐帧监听 `_inChangeAimingAnimationState` 并在退出瞬间恢复 `1.0f`，极易波及并发层（拉栓、开火、左手动作）或导致动画事件错拍。

### 3.3 0.6.0 的开关与边界

[Handling.cs](src/Stats/Handling.cs) 在随包配置中开启 `EnableAnimSpeed`；未提供该字段的旧配置仍默认关闭。只有匹配到 `DrawSpeed` / `AimingSpeed` 的配件才写入对应参数。动画器还未就绪、读不到有效换弹或出枪值、任一手臂受损时不覆盖出枪参数。启用诊断后 `[EG:anim]` 分开记录 `kind=aim` 和 `kind=draw`；`animatorAim` 标记可用于区分独立片段。178 个模板中 174 个为程序化据枪，4 个标记为独立动画。

---

## 4. 原生 `CharacteristicsPanel` 渲染机制、2/5 校准点与悬停对比

### 游戏内图 1 / 图 2 / 图 3 的实际结构

经 4.1.6 源码与 5.0 `Assembly-CSharp.dll` 核实，图 1–3 由 `EFT.UI.CharacteristicsPanel` 与 `EFT.UI.CharacteristicPanel` 驱动：

- **图 1（展开态 `_characteristics`）**：每个满宽属性条都是 `CharacteristicPanel` 实例，包含 4 个核心 `Image` 层：`Border`（外框）、`Current`（灰色底条）、`Delta`（配件改变量：`AddSprite` 实色 / `SubSprite` 斜纹，`AddColor` 青蓝 / `SubColor` 深红）以及 `CompareDelta`（悬停对比条）。顶部挂载 `UIDragComponent.Init(rect, false)` 支持自由拖动。
- **图 2（折叠态 `_infoButtonPanel`）**：点击 `_charPanelButton` / `_infoButton` 时在 `_characteristics` 与 `_infoButtonPanel` 之间互斥切换。
- **图 3（悬停配件对比）**：`ItemObserveScreen` 在创建界面时把当前武器克隆一份存为 `_compareItem`。鼠标悬停下拉框里的候选配件（如 PKM 制退器或“无”）时：
  1. `ModdingSelectableItemContext.IModdingSelectionContext.Highlight` → `ItemObserveScreen.OnCompareRequested(slot, item)` → **`CharacteristicsPanel.OnCompareRequired(compareWith, slot)`**（5.0 RVA `0x15D28A0`，`CC=2`，**未内联**），直接在 `_compareItem` 对应槽位替换克隆件并调用 `_compareItem.UpdateAttributes()`。
  2. 移开鼠标时调用 **`CharacteristicsPanel.ResetCompare(slot)`**（5.0 RVA `0x15D23A0`，`CC=1`，**未内联**），把 `_compareItem` 恢复为与 `_item` 一致。
  3. 每个 `CharacteristicPanel.Update()` 以 `0.5s` 周期在 `[0.2, 0.6]` 间用 `Mathf.PingPong` 驱动 `CompareDelta` 闪烁，并在右侧文本拼接 `(+delta)` / `(-delta)`。

### 0.2.0 面板实现（[Panel.cs](src/Editor/Panel.cs)）

- 在 `Plugin.cs` 中挂载 `EditBuildScreen.UpdateItem`、`EditBuildScreen.WeaponUpdate` 及 `CharacteristicsPanel.Show / OnCompareRequired / ResetCompare` Postfix（全部经 5.0 核实无内联），零延迟捕获当前武器与 `_compareItem`。
- 运行时直接从 `EditBuildScreen._characteristics._charPanelTemplate` 与子面板提取真实的 `Border`、`Current`、`AddSprite`、`SubSprite`（保留原 `Image.Type`）、`CurrentColor / AddColor / SubColor`、字体和属性图标（无模板时自动降级到内存生成的 16×16 图标与斜纹纹理）。
- 对全库 178 把武器（含 54 把突击步枪）统计中位数/众数后，将每项常见基准值精确锚定在轨道 **`2/5 (40%)`** 处（`RecoilCategoryMultiplierHandRotation = 0.19` 对应 `[0, 0.475]`；`RecolDispersion = 10` 对应 `[0, 25]`；`RecoilDampingHandRotation = 0.85` 对应 `[0.75, 1.00]`；`RecoilReturnSpeedHandRotation = 2.5` 对应 `[0, 6.25]`；`RecoilReturnPathDampingHandRotation = 0.48` 对应 `[0.16, 0.96]`；`RecoilCamera = 0.04` 对应 `[0, 0.10]`；`ErgonomicWeight = 3.6` 对应 `[0, 9.0]` 以同时兼顾步枪与 PKP 等重机枪的可见对比幅宽）。
- 修复旧版 `TarkovApplication.Logout()` 内联警告：5.0 中改挂未内联的 `TarkovApplication.OnLogoutDone`（`CC=1`）。

---

## 5. 暂存预设的靶场试用（0.9.0）

**选择原生双手交接，避免临时替换主武器槽。** 替换一个真槽位会让对应的快捷键失去原目标，且必须在切枪、库存重建和离场时抢先恢复。此处试用枪不是玩家库存中的第三把主武器，不改可达性检查，也不接管快捷键。只在编辑器关闭、本机角色处于自家第一人称靶场、正在用独立靶场库存且当前动作允许收枪的情况下开始。

1. [快照](src/Hideout/Preset.cs)记录存档 ID。每次试用从快照再次克隆，检查独立的物品 ID、根物品无地址、配件槽路径、模板和堆叠数。工作台展示仍使用另一份副本。
2. [临时武器](src/Range/RangeWeapon.cs)检查必需部件、状态和供弹结构。沿用模板默认弹及原生槽位过滤，不填充备匣或下挂装置。随后把枪放在新建的独立 `InventoryEquipment` 中，先完成所有装填和插槽操作，最后才让临时根通过 `CreateItemAddress()` 向上找到靶场所有者。这样原生收放枪、动画与射击代码可读取 `Item.Parent` 和 `Owner`，但靶场装备栏、角色库存、仓库都不持有这个根。没有向玩家库存提交添加、移动或绑定操作。
3. [试用状态](src/Range/RangeTrial.cs)只在主线程推进。按本机 `HideoutPlayer.UpdateHideoutBundles` 使用 `Raid / Local` 加载物品树资源，最长等待 30 秒；资源完成后再次确认玩家、存档、靶场库存、双手控制器、资源池和原生动作检查。切走、离场、F12 接管、覆盖暂存或登出均不会由异步回调再次出枪。没有发起试用时不轮询场景。
4. 48982 的 `Player.SetInHands(Weapon, Callback<IFirearmHandsController>)`（RVA `0x25DE6A0`）转给原生 `Proceed(..., true)`，执行收起与取出。没有调用需要库存成员身份的 `TryProceed(Item, …)` 来取试用枪。`RaiseHandsChanging` 返回后再次检查其他订阅者是否接管。仅在实际 `HandsController.Item` 指向副本时报告取出，12 秒等候上限只结束观察，不强制打断游戏动画。原武器键仍走 `SetSlotItem`；再按暂存键收至空手用 `SetEmptyHands`。离场由游戏的 `ReleaseShootingRangeInventory` 清空双手（本机构建的状态机 RVA `0xB7DAB0`，可见对 `SetEmptyHands` 的调用），插件仅放弃引用。

**验证边界**：`-Check` 分开编译真实客户端插件和[靶场测试](tests/Range/Check.cs)。后者用[模拟客户端](tests/Range/Client.cs)显式推进资源加载、双手状态、事件重入及切出，并用本机 SPT 原厂预设的弹药过滤与容量做输入。它不执行 Unity、IL2CPP 资源池或真实库存事务，不能据此断言已实机验证开火、动画、实际换弹与离场清理。用 `[EG:range] loading`、`held`、`blocked` 区分加载、已交接与被原生状态阻止。

## 6. 从藏身处续编暂存预设与复位（0.10.0）

- [HideoutEntry.cs](src/Hideout/HideoutEntry.cs) 在 `InteractionContextHelper.GetAvailableActions(HideoutPlayerOwner, HideoutArea)` 的原生非空列表后追加操作。要求 `Workbench` 已建成、启用且可交互，排除访客、靶场和重复项。仅当前角色有暂存时在 `Editbuild` 之前追加「继续编辑暂存预设」。默认选项、滚轮及交互键均留给游戏。
- 两个入口都在确认时检查权限和当前界面，使用原生 `ItemUiContext.Instance.OnShowWeaponBuildsField`。普通浏览传 `null`。续编按存档重新克隆暂存树，不读手中武器、不执行试用装填，也不要求完整可射击。仅记录本次副本 ID、快照 ID 和请求时间，不对其他同型号武器应用续编逻辑。菜单排队期间 2 秒内不重复提交同一请求；游戏未打开界面时可重试。
- 48982 的 `EditBuildScreenController` 构造函数（RVA `0x15DBE70`）将源物品和克隆的 `BuildItem` 分开。`Show(controller)`（`0x15D4990`）转给四参数重载。匹配源物品 ID 时清除控制器及复用屏幕上的实体枪身，仅保留编辑副本。若玩家或快照已变，或原生副本无效，清空两项让游戏打开预设列表。没有写入图纸库，也没有调用组装。
- `UpdateItem` 在无实体枪身时调用 `OpenSelectBodyWindow(false)`（调用点 `0x15DA368`）。只跳过匹配 **BuildItem 实例 ID** 的首次自动选择；`force=true` 手动按钮及普通编辑器仍走原流程。若新增补丁安装冲突，保留普通浏览入口并记录 `[EG:hideout-resume-disabled]`。`[EG:entry]` 只表示请求已发出。
- [工作台模拟](tests/Range/EntryCheck.cs) 与靶场交接使用同一个模拟角色，按队列交付控制器，覆盖未组装、重复打开、手动选枪、跨存档和暂存被覆盖等情况。测试桩不运行真实 Unity 界面或 IL2CPP 克隆；须实机确认交互显示、弹窗和退出。
- [Backdrop.cs](src/Workshop/Backdrop.cs) 在 `LateUpdate` 中比对当前物品指针后调用预设编辑器自身使用的 `WeaponPreview.ResetRotator(-1f)`，再重算取景和槽位。无需重建模型。主灯收束和可复现的取景检查见[工作台说明](tools/workshop/README.md)。

## 7. 工作台背景失效根因与修复（[HideoutView.cs](src/Hideout/HideoutView.cs)）

1. **交互盲区（实机日志实证）**：本机 `BepInEx\LogOutput.log` 记录到连续 7 次 `[EG] F3: CAPTURE IN HIDEOUT FIRST`，而没有任何 `[EG:capture]`——原因是旧版在藏身处没有任何可见提示，导致不清楚需要先在藏身处取景或如何召回暂存。0.2.0 接入 `EFT.Communications.NotificationManager.DisplayMessageNotification / DisplaySingletonWarningNotification`，所有暂存、取景、背景切换和召回均弹出游戏原生右下角通知。
2. **渲染管线清屏覆盖**：旧版将 `CommandBuffer.Blit` 挂在 `WeaponPreviewCamera` 的 `CameraEvent.BeforeGBuffer`。在延迟渲染（Deferred）管线下，随后的 G-Buffer/光照清屏阶段会重写背景像素，导致看不到快照。0.2.0 改为创建独立背景 `Camera`（`cullingMask = 0`、`RenderingPath.Forward`、`clearFlags = CameraClearFlags.Depth`、`depth = previewCam.depth - 0.05f`、每帧同步 `rect`/`targetTexture`），在其 `CameraEvent.AfterEverything` 上 Blit 快照，并将 `WeaponPreviewCamera.clearFlags` 临时置为 `CameraClearFlags.Depth`（解绑时还原原值），确保快照稳固渲染在 3D 武器后方。
