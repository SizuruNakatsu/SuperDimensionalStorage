# 超维存储 · 性能维护参考

> 定位：只记录**当前代码已落地**的性能机制与对应落点，作为后续维护索引；不定义玩法规则，不复述历史优化过程。
> 上位约束：《DesignPrinciples.zh-CN.md》准则三（流程唯一、逻辑唯一）决定本 Mod 只有一份 tick 驱动与一套失效时钟；性能机制按模块归属维护。
> 快照：2026-12-07。路径相对仓库根目录。

---

## 一、架构不变量

1. **单一驱动器**：周期工作集中在 `SDS_GameComponent_Grid.GameComponentTick`，按 10 / 30 / 60 / 250 / 300 / 600 tick 分层；建筑自身的 `Tick` 只做缓冲兜底与电力轮询，不承载周期重活。
2. **失效优先于刷新**：读侧缓存由版本号 / 脏标记 / 地图签名驱动；静止局成本收敛到整数比较。
3. **无端点即零成本**：查询补丁第一道门是「本图是否有可用端点」；未使用本 Mod 的地图近乎零开销。
4. **空间换时间**：Def 判定、展示物、端点建筑、芯片签名、账本派生索引、UI 保真列表、镜像索引、投影 holder 均有失效时钟与容量上限。
5. **分配纪律**：热路径零 LINQ；静态 scratch 复用；反射探针一次解析；诊断只在失败分支拼串。

---

## 二、共享单源（新增缓存前先看这里）

| 规则 / 数据 | 唯一实现 | 约束 |
|---|---|---|
| 账本虚拟快照 | `SDS_Ledger.SnapshotView` / `BuildVirtualEntries` | 按 `StockVersion` 缓存整表条目与排序；只读契约，调用方不得增删 / 排序 / 改条目；`Snapshot(int)` 仍返回独立副本 |
| 读侧版本快照 | `SDS_Rules.CaptureReadVersions` / `SameReadVersions` | 镜像 / 端点 / 库存 / 预留 / 筛选 + tick 的唯一捕获与比较；资源条 / UI / 公共 API 共用 |
| 单键条目读取 | `SDS_Core.TryGetStockEntry` → `SDS_Ledger.BuildEntry` | 展示物 / 镜像 / 增量同步共用同一构造口径 |
| 单图可用核心 | `SDS_Rules.MapHasOperationalCore` | 读结构事实表；L 与芯片 A 共用；电力变化由 10 tick 轮询推进 |
| 原版配料探针 | `SDS_BillAlgorithmProbeImpl`（经 `SDS_Rules.TryGetBillIngredientFinder` / `SDS_API.TryGetBillIngredientFinder`） | 签名只解析一次；Vanilla 与 ThirdModCompat 共用 |
| 端点设置同步 | `SDS_EndpointStorageSettings` | 核心 / 锚点的 `EnsureSettings` / `SyncStoragePriority` / `SyncGlobalFilter` 唯一实现 |
| 保真去重 | `SDS_Ledger.AcceptPreservedInstance` | 同引用 / 同 thingID 只取第一个；自检期望集合是独立 oracle |
| 镜像有效性 | `SDS_MirrorService.IsLiveOn` | 存活 / spawn / 同图 / 未卸载；禁止内联第二份 |
| 端点枚举 | `SDS_VanillaState.StructuresOn` | 按核心 / 锚点 Def 精确枚举，按 `EndpointVersion` 重建 |
| 可用量 / 可交易量 | `SDS_Availability` | 唯一口径；`GetTradableCount` 不因品类禁用归零 |
| 暴露口径 | `SDS_Exposure.MapExposesGrid` | 委托 `ISDS_PortProvider.IsLocalUsable`，同 tick + `EndpointVersion` 记忆化 |

---

## 三、Tick 预算

| 周期 | 工作 | 早退条件 | 代码落点 |
|---|---|---|---|
| 每 tick | 全局唯一驱动器：账本 Tick → 状态 Tick → 提醒 → 巡检 | `GameComponentTick` | `SDS_GameComponent_Grid.cs` |
| 每 tick（O(1)） | 读档镜像 Job 重映射 / 装载行恢复 / Offer 桥 | pending 为 false 直接返回；Offer 表空直接返回 | `SDS_VanillaState.cs`、`SDS_OfferBridge.cs` |
| 每 tick（O(1)） | 首次进档通知 | `introNoticeShown` 先判 | `SDS_VanillaState.cs` |
| 每 tick（O(1)） | 端点缓冲兜底腾空 | 缓冲为空立即返回 | `SDS_EndpointUtility.cs` |
| 10 tick | 核心可用性轮询（全局开关 G 真值源） | 变化才 `RegisterFact` | `SDS_Buildings.cs` |
| 30 tick | 镜像同步实际上限；库存提醒；资源条最小间隔；读档重试；Milira 提示 | 各自 `next*Tick` 门 | `SDS_Mirrors.cs`、`SDS_GameComponent_Grid.cs`、`SDS_Exposure.cs`、`SDS_VanillaState.cs` |
| 30 tick | 锚点可用性轮询 | 变化才 `RegisterFact` | `SDS_Buildings.cs` |
| 30 tick | 访问点可达性缓存 | `ReachCacheTicks = 30` + 版本 + 容量 128 | `SDS_AccessPoints.cs` |
| 60 tick | Offer 超时回收 / 保真供给清理 | 表空直接返回 | `SDS_OfferBridge.cs` |
| 60 tick | UI 保真列表兜底刷新 | `VersionTickThreshold = 60` | `SDS_UI.cs` |
| 60 tick | 访问点建筑列表缓存上限 | `CacheTicks = 60` + `EndpointVersion` | `SDS_AccessPoints.cs` |
| 60 tick | CE 换弹可用性正缓存 | `PriorityCacheTicks = 60` | `SDS_ModCompat_CE.cs` |
| 204 tick | 让位原版 ResourceCounter 整表重算 | `now % 204 == 0` 直接跳过 | `SDS_Exposure.cs` |
| 250 tick | 结构对账 / 预留终老 / 回收巡检 / 账本保真巡检 / 带地图引用缓存修剪 | 各自独立门控 | `SDS_GameComponent_Grid.cs`、`SDS_Ledger.cs`、`SDS_VanillaState.cs` |
| 250 tick | 镜像建镜失败重试 | `RetryIntervalTicks = 250` | `SDS_Mirrors.cs` |
| 250 tick | CE 换弹检查冷却 | `CheckCooldownTicks = 250` | `SDS_ModCompat_CE.cs` |
| 300 / 600 tick | 财富重算 / 服装优化提醒去抖 | `WealthRecountIntervalTicks` / `ApparelNudgeIntervalTicks` | `SDS_GameComponent_Grid.cs` |
| 500 tick | 来源排除标记 / 搬运中转表修剪 | 表满无视间隔立即清 | `SDS_ProducedThingMarker.cs`、`SDS_Destinations.cs` |
| 6000 tick | W55「品类已满」一次性提示 | `CapacityNoticeTicks = 6000` | `SDS_Destinations.cs` |
| 60000 tick | 来源排除标记寿命 / 受保护输出寿命 | 过期清理 | `SDS_ProducedThingMarker.cs`、`SDS_ReclaimRegistry.cs` |
| 事件驱动 | StockVersion / ReservationVersion / FilterVersion / EndpointVersion / 地图集合签名 / Harmony 挂点 | 变化即失效 | 见 §四 |

---

## 四、缓存与失效时钟

### 4.1 账本 / 规则

| 缓存 | 失效源 | 清场 | 落点 |
|---|---|---|---|
| `stock` / `stockVitals` / `snapshotView` | `StockVersion` | 账本随存档替换 | `SDS_Ledger.cs` |
| `preservedByKey` / `preservedKeysByInnerDef` / 成员引用与 ID 集 | `preservedIndexDirty`；`MarkPreservedIndexDirty` / 所有权变化 / 读档 | `ClearPreservedOwner` + 账本替换 | `SDS_Ledger.cs` |
| `categoryKeys` / `keysByDef` | `categoryDirty` / `categoryVersion` / `keysByDefVersion` | `InvalidateDerivedIndexes` | `SDS_Ledger.cs` |
| `changedStockKeys` / `stockDirtyAll` | 写路径 `MarkStockKeyChanged`；读档 / 超 4096 键 / 端点变化转全量 | `DrainChangedStockKeys` | `SDS_Ledger.cs` |
| 结构事实 / `availableCore` | `Register` / `Unregister` / `Reconcile` / `Clear` | `structures.Clear`（E1） | `SDS_StructureRegistry.cs` |
| 端点时钟 | `NotifyEndpointsChanged` / `Reset` | `SDS_EndpointContractCache.Reset`（E1） | `SDS_EndpointContractCache.cs` |
| `rebuildCache` / `gearRebuildCache` | Def / 设置变化时清 | `SDS_StockRules` | `SDS_StockRules.cs` |
| 芯片签名缓存 | 芯片状态变化 / `NotifyChipStateChanged` / 超 512 修剪 | `ResetChipCache`（E1） | `SDS_ImplantUtility.cs` |
| 原版配料探针 | 进程级一次解析 | 不登记 `ResetAll`（进程级常量） | `SDS_BillAlgorithmProbe.cs` |

### 4.2 Vanilla 查询 / UI / 镜像

| 缓存 | 失效源 | 清场 / 上限 | 落点 |
|---|---|---|---|
| `counterVersions`（资源条） | 五维版本 + `% 204` 让位 + 30 tick 最小间隔 | 32 图全清；`SDS_Exposure.Reset` | `SDS_Exposure.cs` |
| `mapVisibilityCache` | 同 tick + `EndpointVersion`；宿主替换整表失效 | 64 条全清 | `SDS_Exposure.cs` |
| `preservedCountByDef` / `groupCoverCache` | 单次资源条刷新内有效 | 刷新结束清 | `SDS_Exposure.cs` |
| `counterMaps`（ResourceCounter → Map） | 反射仅未命中 | 64 条全清；`Reset` | `SDS_Exposure.cs` |
| UI 保真列表 `cachedPreserved` | 五维版本 + 60 tick 兜底 | `SDS_ReadOnlyUI.Reset`（E1） | `SDS_UI.cs` |
| `displayCache` / `displayKeys` / `bucketDisplayCache` | 代表真身失效只解除引用，绝不销毁 | `ResetDisplayCaches`（E1） | `SDS_OutputUtility.cs` |
| `mirrors` / `mirrorKeys` / `Version` | Mark / Unmark / RemoveMap / Sync / Reset | `SDS_MirrorService.Reset`（E1） | `SDS_Mirrors.cs` |
| 每图镜像索引 `mirrorsOnMap` / `mirrorMapOf` | Mark / IndexOn / Unmark / Clear | `SDS_MirrorRegistry.Clear` | `SDS_Mirrors.cs` |
| `endpointCaches`（`StructuresOn`） | `EndpointVersion` | 地图卸载 / `Reset` | `SDS_VanillaState.cs` |
| 访问点建筑 / 可达性缓存 | 60 / 30 tick + `EndpointVersion` + 版本 | 128 条修剪 | `SDS_AccessPoints.cs` |
| 投影 holder 缓存 | 对象引用 + 256 修剪 | `SDS_ProjectionService.Reset`（E1，含 `tmpMirrors`） | `SDS_Projection.cs` |
| 派生量 `derivedCounts` / `derivedMakeable` | `RealTime.frameCount` | `SDS_Selection.Reset`（E1） | `SDS_Selection.cs` |
| `tickLoadSelections` / 失败冷却 | 同一 tick / 250 tick | `SDS_TransportVirtual.Reset`（E1） | `SDS_TransportVirtual.cs` |
| Offer 表 | 60 tick 回收 / 空表早退 | `SDS_OfferBridge.Reset`（E1） | `SDS_OfferBridge.cs` |
| 搬运中转表 | 500 tick / 4096 上限 | 表满立即清 | `SDS_Destinations.cs` |
| 来源排除标记 | 500 tick 修剪 / 60000 寿命 | `SDS_ProducedThingMarker.Reset`（E1） | `SDS_ProducedThingMarker.cs` |
| 受保护输出 | 60000 寿命 | `SDS_ReclaimRegistry.Reset`（E1） | `SDS_ReclaimRegistry.cs` |
| CE / Milira 节流表 | 各自冷却 / 30 tick | 适配器 `ResetStatics` | `SDS_ModCompat_CE.cs`、`SDS_ModCompat_MiliraExpanded.cs` |

### 4.3 静态清场（E1）

- 唯一入口：`SDS_StaticState.ResetAll`，由 `SDS_GameComponent_Grid` 构造函数调用；各模块在 `RegisterAll` 登记。
- 应登记：按 Map / 实物引用 / 当前存档变化的缓存与 scratch；只解除引用，绝不销毁实物。
- 不登记：进程级常量（反射 `MethodInfo` / `FieldInfo`、Provider 实例）、瞬时重入守卫。

---

## 五、热点路径成本与护栏

| 路径 | 频率 | 复杂度 | 主要分配 | 护栏 | 落点 |
|---|---|---|---|---|---|
| 取物 / 配料 / 搬运判定 | 每次物品查询 | O(结构事实数) + O(端点) | 端点句柄、候选 List | 端点建筑按版本缓存；单图可用核心读结构事实 | `SDS_EndpointResolver.cs`、`SDS_EndpointProvider.cs` |
| 资源条刷新 | ≤ 30 tick / 图 | O(defs × keys × groups × cells) + O(defs × preserved) | 每 def 的保真临时量 | 五维版本 + `% 204` + 30 tick + 32 图 | `SDS_Exposure.cs` |
| 账单配料检查 | 清单 UI 每帧 / 每次检查 | O(entries + preserved) + 排序（每版本一次） | 共享快照 + 保真 List | UI 保真列表版本缓存 | `SDS_BillIngredientQuery.cs`、`SDS_UI.cs` |
| 镜像同步 | 30 tick（脏时） | 增量 O(changed keys × maps)；读档 / 端点变化全量 | 变更键 List + 单键条目 | 版本 + dirty + 30 tick + 溢出全量 | `SDS_Mirrors.cs` |
| 250 tick 对账 / 优先级同步 | 250 tick | O(SDS 建筑) | 事实 List | 按核心 / 锚点 Def 精确枚举 | `SDS_GameComponent_Grid.cs`、`SDS_Buildings.cs` |
| 开窗绘制 | 每帧 | O(可见行) | 行对象（重建时） | 四条件重建 + 虚拟滚动 | `Window_SuperSpace.cs` |
| 端点可用性判定 | 每次端口查询 | O(结构事实数) / O(1) | 无 | 芯片签名缓存；结构事实维护式布尔 | `SDS_StructureRegistry.cs`、`SDS_ImplantUtility.cs` |

---

## 六、维护约定

1. **新增缓存必须回答**：谁推进失效时钟；是否登记 E1；容量上限；是否跨档。
2. **共享快照只经 `SnapshotView`**：不得再建第二份整表字典 / 第二份快照；`Snapshot(int)` 的独立副本语义保留给公开契约。
3. **读版本只经 `SDS_Rules.CaptureReadVersions`**：不得复制 `SDS_ReadVersions` 结构或另写 Capture。
4. **共享单源不得内联复制**：单图可用核心、配料探针、端点设置同步、镜像有效性、保真去重只允许调用 §二 的入口。
5. **公开契约不按仓内调用量删除**：`Snapshot(int max)` / `SDS_API` 适配器桥即使仓内无调用，仍属对外契约。
6. **进程级常量不进 `ResetAll`**：反射探针、Provider 实例；按 Map / 实物引用 / 存档变化的缓存必须登记。
