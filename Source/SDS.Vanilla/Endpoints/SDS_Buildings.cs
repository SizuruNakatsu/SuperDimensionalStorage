using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// 端点统一契约（§6.4）：核心 / 锚点原版容器入口。
    /// 端点绝不能实现 ISlotGroupParent —— 一旦实现，原版 haul 的容器分支永不成立。
    /// </summary>
    internal interface ISDS_StorageEndpoint : IHaulDestination, IStoreSettingsParent, IThingHolder, IHaulEnroute
    {
        /// <summary>端点当前是否可用（通电 / 未损坏 / 已激活）。</summary>
        bool Operational { get; }

        /// <summary>存入缓冲：搬运工送进来的实物先放这里，由 Tick 数字化进账本。</summary>
        ThingOwner InputBuffer { get; }
    }

    /// <summary>
    /// 建筑可用性 / 优先级镜像的唯一实现。
    /// 耗电设置读取 SDS_Config.Current（0 = 不耗电，不接电网也算可用）。
    /// </summary>
    internal static class SDS_BuildingUtility
    {
        internal static float CoreWatts
        {
            get
            {
                return SDS_Config.Current != null ? SDS_Config.Current.corePower : SDS_Config.CorePowerDefault;
            }
        }

        internal static float ArrayWatts
        {
            get
            {
                return SDS_Config.Current != null ? SDS_Config.Current.arrayPower : SDS_Config.ArrayPowerDefault;
            }
        }

        internal static float PortWatts
        {
            get
            {
                return SDS_Config.Current != null ? SDS_Config.Current.portPower : SDS_Config.PortPowerDefault;
            }
        }

        /// <summary>已 spawn、未损坏、属于玩家；耗电配置 &gt; 0 时必须已通电。</summary>
        internal static bool IsOperational(Building building, float requiredWatts,
            CompPowerTrader power, CompBreakdownable breakdown)
        {
            if (building == null || !building.Spawned || building.Destroyed || building.Map == null)
            {
                return false;
            }
            if (building.Faction != Faction.OfPlayer)
            {
                return false;
            }
            if (building.HitPoints <= 0)
            {
                return false;
            }
            if (breakdown != null && breakdown.BrokenDown)
            {
                return false;
            }
            if (requiredWatts > 0f)
            {
                if (power == null)
                {
                    power = building.GetComp<CompPowerTrader>();
                }
                if (power != null && !power.PowerOn)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 把存档级优先级写进每座端点的原版 StorageSettings（只作为原版搜索的镜像），
        /// 并让各图 HaulDestinationManager 重排一次。返回是否真的改写了任一建筑。
        /// </summary>
        internal static bool ApplyStoragePriorityToEndpoints()
        {
            List<Map> maps = Find.Maps;
            if (maps == null)
            {
                return false;
            }
            // 只关心本 Mod 的两类端点建筑：按 Def 精确枚举，避免遍历全图实体再 type-cast。
            ThingDef coreDef = DefDatabase<ThingDef>.GetNamedSilentFail(SDS_Config.CoreDefName);
            ThingDef portDef = DefDatabase<ThingDef>.GetNamedSilentFail(SDS_Config.PortDefName);
            if (coreDef == null && portDef == null)
            {
                return false;
            }
            bool changed = false;
            for (int m = 0; m < maps.Count; m++)
            {
                Map map = maps[m];
                if (map == null || map.Disposed || map.listerThings == null)
                {
                    continue;
                }
                if (coreDef != null)
                {
                    List<Thing> cores = map.listerThings.ThingsOfDef(coreDef);
                    for (int i = 0; i < cores.Count; i++)
                    {
                        Building_SDS_Core core = cores[i] as Building_SDS_Core;
                        if (core != null)
                        {
                            changed |= core.SyncStoragePriority();
                        }
                    }
                }
                if (portDef != null)
                {
                    List<Thing> ports = map.listerThings.ThingsOfDef(portDef);
                    for (int i = 0; i < ports.Count; i++)
                    {
                        Building_SDS_Port port = ports[i] as Building_SDS_Port;
                        if (port != null)
                        {
                            changed |= port.SyncStoragePriority();
                        }
                    }
                }
            }
            if (!changed)
            {
                return false;
            }
            for (int m = 0; m < maps.Count; m++)
            {
                Map map = maps[m];
                if (map != null && map.haulDestinationManager != null)
                {
                    map.haulDestinationManager.Notify_HaulDestinationChangedPriority();
                }
            }
            return true;
        }
    }

    /// <summary>
    /// 超维空间核心：可用性开关 + 端点 + 唯一能制造植入体芯片的工作台。
    /// 基类必须是 Building_WorkTable（ITab_Bills 对其硬转型）。
    /// </summary>
    public class Building_SDS_Core : Building_WorkTable, ISDS_StorageEndpoint, IBillGiver
    {
        // 核心是全局可用性开关（G）：断电必须尽快反映到 SDS_Rules.Available，
        // 否则镜像仍可选、Job 会被派出去后取货失败（started 10 jobs 红字）。
        // 10 tick ≈ 0.17s（正常速度），足够快；核心数量通常为 1，Operational 只读
        // CompPowerTrader / CompBreakdownable，轮询代价可忽略。
        private const int OperationalPollIntervalTicks = 10;

        private int nextOperationalPollTick;
        private bool lastOperational;
        private CompPowerTrader cachedPowerComp;
        private CompBreakdownable cachedBreakdownComp;
        private SDS_EndpointBuffer inputBuffer;
        private StorageSettings settings;
        private SDS_EndpointHandle handle;
        private int syncedFilterVersion = -1;

        public Building_SDS_Core()
        {
            inputBuffer = new SDS_EndpointBuffer(this);
        }

        private SDS_EndpointHandle Handle
        {
            get { return handle ?? (handle = SDS_EndpointHandle.ForBuilding(this)); }
        }

        /// <summary>供端点候选枚举复用同一句柄（P5）；句柄无状态，只读视图。</summary>
        internal SDS_EndpointHandle EndpointHandle
        {
            get { return Handle; }
        }

        public bool Operational
        {
            get
            {
                return SDS_BuildingUtility.IsOperational(this, SDS_BuildingUtility.CoreWatts,
                    cachedPowerComp, cachedBreakdownComp);
            }
        }

        // ---------- IBillGiver：清单可用性跟本 Mod 的 Operational 同口径 ----------

        bool IBillGiver.CurrentlyUsableForBills()
        {
            return Operational;
        }

        bool IBillGiver.UsableForBillsAfterFueling()
        {
            return Operational;
        }

        // ---------- ISDS_StorageEndpoint ----------

        public ThingOwner InputBuffer
        {
            get { return inputBuffer; }
        }

        public bool HaulDestinationEnabled
        {
            get { return SDS_EndpointUtility.CanReceive(Handle); }
        }

        public bool Accepts(Thing thing)
        {
            return SDS_EndpointUtility.Accepts(Handle, thing, false);
        }

        public int SpaceRemainingFor(ThingDef stuff)
        {
            return SDS_EndpointUtility.SpaceRemainingFor(Handle);
        }

        // ---------- IStoreSettingsParent：只为让原版搬运 / 优先级搜索成立 ----------

        public bool StorageTabVisible
        {
            get { return false; }
        }

        public StorageSettings GetStoreSettings()
        {
            SDS_EndpointStorageSettings.Ensure(ref settings, this);
            // 只读：这里绝不能写 settings.Priority（setter → 重排 → getter 会无限递归）。
            SDS_EndpointStorageSettings.SyncGlobalFilter(ref settings, ref syncedFilterVersion);
            return settings;
        }

        public StorageSettings GetParentStoreSettings()
        {
            return null;
        }

        public void Notify_SettingsChanged()
        {
        }

        /// <summary>把存档级优先级写进本建筑；返回 true 表示真的改写（调用方据此重排）。</summary>
        internal bool SyncStoragePriority()
        {
            return SDS_EndpointStorageSettings.SyncPriority(ref settings, this);
        }

        // ---------- IThingHolder：存入缓冲 ----------

        public ThingOwner GetDirectlyHeldThings()
        {
            return inputBuffer;
        }

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            if (inputBuffer != null)
            {
                ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, inputBuffer);
            }
            // B-PA：只读投影，让"以本端点做子树查询"的调用方也能看到库存。
            if (Operational)
            {
                SDS_ProjectionHolder projection = SDS_ProjectionService.ProjectionFor(this);
                if (projection != null)
                {
                    outChildren.Add(projection);
                }
            }
        }

        // ---------- 生命周期 ----------

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            // 读档路径下 billStack 可能尚未建好，Building_WorkTable.SpawnSetup 会直接空引用。
            if (billStack == null)
            {
                billStack = new BillStack(this);
            }
            base.SpawnSetup(map, respawningAfterLoad);
            cachedPowerComp = GetComp<CompPowerTrader>();
            cachedBreakdownComp = GetComp<CompBreakdownable>();
            if (inputBuffer == null)
            {
                inputBuffer = new SDS_EndpointBuffer(this);
            }
            RegisterFact();
            SyncStoragePriority();
            lastOperational = Operational;
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            SDS_Rules.UnregisterStructure(this);
            base.DeSpawn(mode);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            SDS_Rules.UnregisterStructure(this);
            // 拆除不吞物品：缓冲里来不及数字化的实物先入账，仍剩的退回地图。
            if (inputBuffer != null && inputBuffer.Count > 0)
            {
                SDS_EndpointUtility.DrainInputBufferSafely(this, inputBuffer);
                inputBuffer.ClearAndDestroyContents();
            }
            base.Destroy(mode);
        }

        protected override void Tick()
        {
            base.Tick();
            // 插入时已即时数字化；这里只兜底读档内容与绕过 TryAdd 的路径。
            SDS_EndpointUtility.FlushInputBuffer(this);
            int now = GenTicks.TicksGame;
            if (now < nextOperationalPollTick)
            {
                return;
            }
            nextOperationalPollTick = now + OperationalPollIntervalTicks;
            bool operational = Operational;
            if (operational != lastOperational)
            {
                lastOperational = operational;
                RegisterFact();
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref inputBuffer, "inputBuffer", this);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (inputBuffer == null)
                {
                    inputBuffer = new SDS_EndpointBuffer(this);
                }
                else
                {
                    SDS_EndpointUtility.PruneLoadedBuffer(inputBuffer);
                }
            }
        }

        public override string GetInspectString()
        {
            string baseString = base.GetInspectString();
            string status = (Operational ? "SDS.Status.Online" : "SDS.Status.Offline").Translate().ToString();
            return baseString.NullOrEmpty() ? status : baseString + "\n" + status;
        }

        /// <summary>可用性变化时重登记结构事实（Core 的 G 只读这份事实）。</summary>
        private void RegisterFact()
        {
            SDS_Rules.RegisterStructure(BuildFact());
        }

        /// <summary>当前结构事实：周期性对账与 SpawnSetup 共用同一构造，避免两份事实口径。</summary>
        internal SDS_StructureFact BuildFact()
        {
            return new SDS_StructureFact
            {
                Thing = this,
                Map = Map,
                Kind = SDS_StructureKind.Core,
                Operational = Operational
            };
        }
    }

    /// <summary>
    /// 超维空间锚点：与核心共用同一套端点流程；要求本图有可用核心，断电不可用。
    /// </summary>
    public class Building_SDS_Port : Building, ISDS_StorageEndpoint
    {
        private CompPowerTrader cachedPowerComp;
        private CompBreakdownable cachedBreakdownComp;
        private SDS_EndpointBuffer inputBuffer;
        private StorageSettings settings;
        private SDS_EndpointHandle handle;
        private int syncedFilterVersion = -1;

        public Building_SDS_Port()
        {
            inputBuffer = new SDS_EndpointBuffer(this);
        }

        private SDS_EndpointHandle Handle
        {
            get { return handle ?? (handle = SDS_EndpointHandle.ForBuilding(this)); }
        }

        /// <summary>供端点候选枚举复用同一句柄（P5）；句柄无状态，只读视图。</summary>
        internal SDS_EndpointHandle EndpointHandle
        {
            get { return Handle; }
        }

        public bool Operational
        {
            get
            {
                if (!SDS_BuildingUtility.IsOperational(this, SDS_BuildingUtility.PortWatts,
                    cachedPowerComp, cachedBreakdownComp))
                {
                    return false;
                }
                // L 的「本图有可用核心」与芯片 A 共用结构事实表（唯一判据），
                // 电力 / 损坏变化由核心自身的 10 tick 轮询推进事实。
                return SDS_Rules.MapHasOperationalCore(Map);
            }
        }

        // ---------- ISDS_StorageEndpoint ----------

        public ThingOwner InputBuffer
        {
            get { return inputBuffer; }
        }

        public bool HaulDestinationEnabled
        {
            get { return SDS_EndpointUtility.CanReceive(Handle); }
        }

        public bool Accepts(Thing thing)
        {
            return SDS_EndpointUtility.Accepts(Handle, thing, false);
        }

        public int SpaceRemainingFor(ThingDef stuff)
        {
            return SDS_EndpointUtility.SpaceRemainingFor(Handle);
        }

        // ---------- IStoreSettingsParent ----------

        public bool StorageTabVisible
        {
            get { return false; }
        }

        public StorageSettings GetStoreSettings()
        {
            SDS_EndpointStorageSettings.Ensure(ref settings, this);
            SDS_EndpointStorageSettings.SyncGlobalFilter(ref settings, ref syncedFilterVersion);
            return settings;
        }

        public StorageSettings GetParentStoreSettings()
        {
            return null;
        }

        public void Notify_SettingsChanged()
        {
        }

        internal bool SyncStoragePriority()
        {
            return SDS_EndpointStorageSettings.SyncPriority(ref settings, this);
        }

        // ---------- IThingHolder：存入缓冲 ----------

        public ThingOwner GetDirectlyHeldThings()
        {
            return inputBuffer;
        }

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            if (inputBuffer != null)
            {
                ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, inputBuffer);
            }
            if (Operational)
            {
                SDS_ProjectionHolder projection = SDS_ProjectionService.ProjectionFor(this);
                if (projection != null)
                {
                    outChildren.Add(projection);
                }
            }
        }

        // ---------- 生命周期 ----------

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            cachedPowerComp = GetComp<CompPowerTrader>();
            cachedBreakdownComp = GetComp<CompBreakdownable>();
            if (inputBuffer == null)
            {
                inputBuffer = new SDS_EndpointBuffer(this);
            }
            RegisterFact();
            SyncStoragePriority();
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            SDS_Rules.UnregisterStructure(this);
            base.DeSpawn(mode);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            SDS_Rules.UnregisterStructure(this);
            if (inputBuffer != null && inputBuffer.Count > 0)
            {
                SDS_EndpointUtility.DrainInputBufferSafely(this, inputBuffer);
                inputBuffer.ClearAndDestroyContents();
            }
            base.Destroy(mode);
        }

        protected override void Tick()
        {
            base.Tick();
            SDS_EndpointUtility.FlushInputBuffer(this);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref inputBuffer, "inputBuffer", this);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (inputBuffer == null)
                {
                    inputBuffer = new SDS_EndpointBuffer(this);
                }
                else
                {
                    SDS_EndpointUtility.PruneLoadedBuffer(inputBuffer);
                }
            }
        }

        public override string GetInspectString()
        {
            string baseString = base.GetInspectString();
            string status = (Operational ? "SDS.Status.Online" : "SDS.Status.Offline").Translate().ToString();
            return baseString.NullOrEmpty() ? status : baseString + "\n" + status;
        }

        private void RegisterFact()
        {
            SDS_Rules.RegisterStructure(BuildFact());
        }

        /// <summary>当前结构事实：周期性对账与 SpawnSetup 共用同一构造。</summary>
        internal SDS_StructureFact BuildFact()
        {
            return new SDS_StructureFact
            {
                Thing = this,
                Map = Map,
                Kind = SDS_StructureKind.Anchor,
                Operational = Operational
            };
        }
    }

    /// <summary>
    /// 超维空间稳固装置：只提供容量加成；断电时加成失效。
    /// </summary>
    public class Building_SDS_CapacityArray : Building
    {
        private const int OperationalPollIntervalTicks = 30;

        private int nextOperationalPollTick;
        private bool lastOperational;
        private CompPowerTrader cachedPowerComp;
        private CompBreakdownable cachedBreakdownComp;

        public bool Operational
        {
            get
            {
                return SDS_BuildingUtility.IsOperational(this, SDS_BuildingUtility.ArrayWatts,
                    cachedPowerComp, cachedBreakdownComp);
            }
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            cachedPowerComp = GetComp<CompPowerTrader>();
            cachedBreakdownComp = GetComp<CompBreakdownable>();
            RegisterFact();
            lastOperational = Operational;
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            SDS_Rules.UnregisterStructure(this);
            base.DeSpawn(mode);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            SDS_Rules.UnregisterStructure(this);
            base.Destroy(mode);
        }

        protected override void Tick()
        {
            base.Tick();
            int now = GenTicks.TicksGame;
            if (now < nextOperationalPollTick)
            {
                return;
            }
            nextOperationalPollTick = now + OperationalPollIntervalTicks;
            bool operational = Operational;
            if (operational != lastOperational)
            {
                lastOperational = operational;
                RegisterFact();
            }
        }

        public override string GetInspectString()
        {
            string baseString = base.GetInspectString();
            string status = (Operational ? "SDS.Status.Online" : "SDS.Status.Offline").Translate().ToString();
            return baseString.NullOrEmpty() ? status : baseString + "\n" + status;
        }

        private void RegisterFact()
        {
            SDS_Rules.RegisterStructure(BuildFact());
        }

        /// <summary>当前结构事实：周期性对账与 SpawnSetup 共用同一构造。</summary>
        internal SDS_StructureFact BuildFact()
        {
            return new SDS_StructureFact
            {
                Thing = this,
                Map = Map,
                Kind = SDS_StructureKind.CapacityArray,
                Operational = Operational
            };
        }
    }

    /// <summary>
    /// 落点被否的原因（W37 诊断码；None = 可用）。
    /// 判定只由 IsFreeCell 写出；ResolveVaultCell 只负责汇总（取最小 thingIDNumber 核心格的原因）
    /// 与复位，不另立第二套判据。
    /// </summary>
    internal enum SDS_VaultCellBlockReason
    {
        None = 0,
        OutOfBounds,
        Fogged,
        Zone,
        NotStandable,
        Edifice,
        ForeignSlotGroup,
    }

    /// <summary>
    /// 隐藏金库：给镜像提供一个只计数、不收货的储存组；同时负责金库落点 / 搬迁 / 锚点 / 自愈。
    /// 不可选 / 不可拆 / 不绘制 / 不产生财富（Defs 已锁定）。
    /// </summary>
    public class Building_SDS_Vault : Building_Storage, IHaulDestination, IStoreSettingsParent, IHaulSource
    {
        // 规则 W37：金库必须锚定本图可用端点（建筑优先，其次带芯片 Pawn）；
        // 只在锚点身份 / 建筑位置变化或被外来 SlotGroup 占用时重锚；
        // 无可用端点时先撤镜像，仍有结构性端点建筑则保留金库，否则宽限 250 tick 后移除。
        public const string DefName = "SDS_HiddenVault";

        private static readonly Dictionary<Map, Building_SDS_Vault> vaults =
            new Dictionary<Map, Building_SDS_Vault>();
        private static readonly Dictionary<Map, int> noAnchorSince = new Dictionary<Map, int>();
        private static ThingDef vaultDef;
        private static bool vaultDefWarned;
        private const int NoAnchorGraceTicks = 250;
        // C2 / W37：金库落点自愈的唯一实现是 ResolveVaultCell + EnforceAccessInvariant；
        // 600 tick 周期由 SDS_GameComponent_Grid 驱动，这里不再持有第二份节流时钟。
        private ThingOwner<Thing> emptyContents;

        // 只记运行时锚点，不写存档（避免新增存档字段）。
        private Thing anchorThing;

        bool IHaulDestination.HaulDestinationEnabled
        {
            get { return false; }
        }

        bool IStoreSettingsParent.StorageTabVisible
        {
            get { return false; }
        }

        internal static bool IsVault(Thing thing)
        {
            return thing is Building_SDS_Vault;
        }

        internal static void ResetStatics()
        {
            vaults.Clear();
            noAnchorSince.Clear();
        }

        private static ThingDef VaultDef
        {
            get
            {
                if (vaultDef == null && !vaultDefWarned)
                {
                    vaultDef = DefDatabase<ThingDef>.GetNamedSilentFail(DefName);
                    if (vaultDef == null)
                    {
                        vaultDefWarned = true;
                        SDS_Diag.Error("[超维存储] 找不到隐藏金库 ThingDef（" + DefName
                            + "）：镜像不会生成（Game 可正常运行）。请检查 Defs/SDS_Buildings.xml。");
                    }
                }
                return vaultDef;
            }
        }

        internal static Building_SDS_Vault GetOn(Map map)
        {
            if (map == null || map.Disposed)
            {
                return null;
            }
            if (vaults.TryGetValue(map, out Building_SDS_Vault vault) && vault != null
                && !vault.Destroyed && vault.Spawned && vault.Map == map)
            {
                return vault;
            }
            vaults.Remove(map);
            ThingDef def = VaultDef;
            if (def != null && map.listerThings != null)
            {
                List<Thing> list = map.listerThings.ThingsOfDef(def);
                for (int i = 0; i < list.Count; i++)
                {
                    Building_SDS_Vault found = list[i] as Building_SDS_Vault;
                    if (found != null && found.Spawned && !found.Destroyed && found.Map == map)
                    {
                        vaults[map] = found;
                        return found;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// 确保该图存在隐藏金库，并返回镜像应使用的格子。
        /// 落点唯一规则见 ResolveVaultCell（初次进入存档 / 进入地图 / 600 tick 自愈共用同一实现）；
        /// 已有金库不在这里搬迁——搬迁只由 EnforceAccessInvariant 按 600 tick 周期执行。
        /// </summary>
        internal static Building_SDS_Vault EnsureOn(Map map, Thing anchorThing, out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            if (map == null || map.Disposed)
            {
                return null;
            }
            Building_SDS_Vault existing = GetOn(map);
            if (existing != null)
            {
                existing.SetAnchor(anchorThing);
                RepairEdificeRegistration(map, existing);
                cell = existing.Position;
                return existing;
            }
            ThingDef def = VaultDef;
            if (def == null)
            {
                SDS_Diag.Fail("金库/Def缺失", SDS_Diag.Ctx(map, null, null, null, "defName=" + DefName));
                return null;
            }
            IntVec3 spawnCell = ResolveVaultCell(map, includePawnFallback: true, out _);
            if (!spawnCell.IsValid)
            {
                SDS_Diag.Fail("金库/全图无空格", SDS_Diag.Ctx(map, null, null, null,
                    "anchor=" + (anchorThing != null ? anchorThing.Position.ToString() : "无")));
                return null;
            }
            Building_SDS_Vault vault = ThingMaker.MakeThing(def) as Building_SDS_Vault;
            if (vault == null)
            {
                SDS_Diag.Fail("金库/创建失败", SDS_Diag.Ctx(map, null, null, null, "defName=" + DefName));
                return null;
            }
            GenSpawn.Spawn(vault, spawnCell, map);
            if (vault.Destroyed || !vault.Spawned)
            {
                SDS_Diag.Fail("金库/落子失败", SDS_Diag.Ctx(map, null, vault, null,
                    "target=" + spawnCell));
                return null;
            }
            vault.SetAnchor(anchorThing);
            cell = vault.Position;
            return vault;
        }

        internal Thing AnchorThing
        {
            get { return anchorThing; }
        }

        internal static bool IsAnchorUsable(Thing anchor, Map map)
        {
            if (anchor == null || anchor.Destroyed || !anchor.Spawned || anchor.Map != map)
            {
                return false;
            }
            Pawn pawn = anchor as Pawn;
            if (pawn != null)
            {
                return SDS_ImplantUtility.IsPortOperational(pawn);
            }
            return anchor is ISDS_StorageEndpoint;
        }

        private void SetAnchor(Thing anchor)
        {
            anchorThing = anchor;
        }

        /// <summary>本图没有任何可用端点：结构性端点还在就保留；全无则宽限 250 tick 后移除。</summary>
        internal static void HandleNoAnchor(Map map)
        {
            if (map == null || map.Disposed)
            {
                return;
            }
            if (HasStructuralEndpoint(map))
            {
                noAnchorSince.Remove(map);
                return;
            }
            int now = GenTicks.TicksGame;
            if (!noAnchorSince.TryGetValue(map, out int since))
            {
                noAnchorSince[map] = now;
                return;
            }
            if (now - since < NoAnchorGraceTicks)
            {
                return;
            }
            noAnchorSince.Remove(map);
            RemoveOn(map);
        }

        internal static void ClearNoAnchorTimer(Map map)
        {
            if (map != null)
            {
                noAnchorSince.Remove(map);
            }
        }

        private static bool HasStructuralEndpoint(Map map)
        {
            if (map == null || map.listerBuildings == null)
            {
                return false;
            }
            List<Building> buildings = map.listerBuildings.allBuildingsColonist;
            for (int i = 0; i < buildings.Count; i++)
            {
                Building building = buildings[i];
                if (building != null && !building.Destroyed && building is ISDS_StorageEndpoint)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>撤回金库（镜像已由 RemoveMap 清空；账本零写入）。</summary>
        internal static void RemoveOn(Map map)
        {
            if (map == null)
            {
                return;
            }
            Building_SDS_Vault vault = GetOn(map);
            if (vault == null || vault.Destroyed)
            {
                return;
            }
            try
            {
                vault.Destroy(DestroyMode.Vanish);
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("金库/撤回失败（已忽略）", e);
            }
        }

        /// <summary>
        /// 自愈：EdificeGrid.DeRegister 不校验"解登记的是不是自己"，
        /// 金库格被别的建筑离场清空后会掉回单格上限 1；这里重新登记回去。
        /// </summary>
        private static void RepairEdificeRegistration(Map map, Building_SDS_Vault vault)
        {
            if (map == null || map.edificeGrid == null || vault == null || !vault.Spawned)
            {
                return;
            }
            IntVec3 cell = vault.Position;
            if (map.edificeGrid[cell] == vault)
            {
                return;
            }
            Building first = cell.GetFirstBuilding(map);
            if (first != null && first != vault)
            {
                SDS_Diag.Warn("金库/登记跳过", SDS_Diag.Ctx(map, null, vault, null,
                    "cell=" + cell));
                return;
            }
            map.edificeGrid.Register(vault);
            SDS_Diag.Warn("金库/登记自愈", SDS_Diag.Ctx(map, null, vault, null, "cell=" + cell));
        }

        /// <summary>
        /// 把金库搬到指定格并重建镜像引用。目标由调用方按 ResolveVaultCell 解析；
        /// 本方法不做任何二次落点推导（禁止径向 / 全图兜底，避免「自愈落到更远处」）。
        /// </summary>
        private static bool TryRelocate(Map map, Building_SDS_Vault vault, IntVec3 target,
            out IntVec3 newCell)
        {
            newCell = IntVec3.Invalid;
            if (map == null || !target.IsValid || !target.InBounds(map))
            {
                return false;
            }
            IntVec3 old = vault.Position;
            try
            {
                vault.DeSpawn(DestroyMode.Vanish);
                GenSpawn.Spawn(vault, target, map);
                if (vault.Spawned && vault.Position == target)
                {
                    newCell = target;
                    return true;
                }
            }
            catch (Exception e)
            {
                SDS_Diag.Fail("金库/搬迁失败", SDS_Diag.Ctx(map, null, vault, null,
                    "from=" + old + " to=" + target), e);
            }
            try
            {
                if (!vault.Spawned && old.IsValid && old.InBounds(map))
                {
                    GenSpawn.Spawn(vault, old, map);
                }
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("金库/搬退回原格失败（已忽略）", e);
            }
            return false;
        }

        /// <summary>
        /// W37 唯一落点规则：核心交互格 → 带芯片殖民者所在地。金库与锚点不可重合不可共存。
        /// 建库（初次进入存档 / 进入地图）允许两级；自愈只认核心交互格
        /// （<paramref name="includePawnFallback"/> = false）——本图无核心或核心格不可用时保持不动，
        /// 绝不跟随带芯片 Pawn。
        /// 清障与选格在同一个循环里完成、只有一条规则：先取 thingIDNumber 最小的「已可用」核心交互格；
        /// 一个都没有时，才对 thingIDNumber 最小、且**只被储存区挡住**的核心交互格执行一次清障
        /// （TryClearStorageZoneAt），清完按同一判据重判后落地。清障能省则省，且绝不清第二格。
        /// <paramref name="block"/> 只在解析失败时写：最小 thingIDNumber 核心交互格的否决原因（无核心时 None）。
        /// 只接受 IsFreeCell（无区域 / 无外组槽组 / 可站立 / 无 edifice）的候选；同档按
        /// thingIDNumber 升序取第一个（稳定，不随枚举顺序翻转）。
        /// 锚点交互格不参与金库落点（锚点仍是取货端点，但不作为金库候选，因为不可共存）；
        /// 不做径向 / 全图空格兜底。
        /// </summary>
        internal static IntVec3 ResolveVaultCell(Map map, bool includePawnFallback,
            out SDS_VaultCellBlockReason block)
        {
            block = SDS_VaultCellBlockReason.None;
            List<SDS_AccessPoint> points = SDS_AccessPointResolver.GetPoints(map);
            if (points == null || points.Count == 0)
            {
                return IntVec3.Invalid;
            }
            IntVec3 coreCell = IntVec3.Invalid;
            IntVec3 pawnCell = IntVec3.Invalid;
            IntVec3 zonedCoreCell = IntVec3.Invalid;
            int coreId = int.MaxValue;
            int pawnId = int.MaxValue;
            int zonedCoreId = int.MaxValue;
            int blockId = int.MaxValue;
            for (int i = 0; i < points.Count; i++)
            {
                SDS_AccessPoint point = points[i];
                if (point == null || point.thing == null)
                {
                    continue;
                }
                int id = point.thing.thingIDNumber;
                bool isCore = point.thing is Building_SDS_Core;
                if (IsFreeCell(map, point.cell, false, out SDS_VaultCellBlockReason cellBlock))
                {
                    if (isCore)
                    {
                        if (id < coreId)
                        {
                            coreId = id;
                            coreCell = point.cell;
                        }
                    }
                    else if (includePawnFallback && point.thing is Pawn && id < pawnId)
                    {
                        pawnId = id;
                        pawnCell = point.cell;
                    }
                    // 锚点 / 其它建筑端点：仍是取货端点，但不是金库落点候选。
                    continue;
                }
                if (!isCore)
                {
                    continue;
                }
                if (id < blockId)
                {
                    blockId = id;
                    block = cellBlock;
                }
                // 预判模式只收集「除储存区外没有别的障碍」的核心格；最多清一格。
                if (id < zonedCoreId && IsFreeCell(map, point.cell, true, out _))
                {
                    zonedCoreId = id;
                    zonedCoreCell = point.cell;
                }
            }
            if (!coreCell.IsValid && zonedCoreCell.IsValid
                && TryClearStorageZoneAt(map, zonedCoreCell)
                && IsFreeCell(map, zonedCoreCell, false, out _))
            {
                coreCell = zonedCoreCell;
            }
            if (coreCell.IsValid)
            {
                block = SDS_VaultCellBlockReason.None;
                return coreCell;
            }
            if (!includePawnFallback)
            {
                return IntVec3.Invalid;
            }
            // 落到带芯片 Pawn 格时，核心格的否决原因不再代表本次结果。
            block = SDS_VaultCellBlockReason.None;
            return pawnCell;
        }

        /// <summary>该格是否为本图某个核心的交互格（锚点 / Pawn 端点不算）。</summary>
        internal static bool IsOnCoreAccessCell(Map map, IntVec3 cell)
        {
            List<SDS_AccessPoint> points = SDS_AccessPointResolver.GetPoints(map);
            if (points == null || !cell.IsValid)
            {
                return false;
            }
            for (int i = 0; i < points.Count; i++)
            {
                SDS_AccessPoint point = points[i];
                if (point != null && point.cell == cell && point.thing is Building_SDS_Core)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// W37：600 tick 一次的金库落点自愈（由 SDS_GameComponent_Grid 驱动）。
        /// 自愈只搬向「核心交互格」：本图无核心、核心交互格不可用、或金库已在某个核心交互格时
        /// 保持不动；不跟随带芯片 Pawn，锚点也不参与（有锚点不算）。
        /// 无可用核心候选时保持原格，绝不退到径向 / 全图空格。
        /// 核心交互格仍不可用时按可区分原因记一次（只清储存区，不清实物 / 建筑 / 地形）；
        /// 障碍消失后下一轮巡检自动恢复，不需要额外触发。
        /// </summary>
        internal static void EnforceAccessInvariant(Map map)
        {
            // G 关闭时直接跳过：访问点缓存（60 tick）可能残留旧结论，不得据此搬迁金库。
            if (map == null || map.Disposed || !SDS_Rules.Available)
            {
                return;
            }
            Building_SDS_Vault vault = GetOn(map);
            if (vault == null || IsOnCoreAccessCell(map, vault.Position))
            {
                return;
            }
            IntVec3 target = ResolveVaultCell(map, includePawnFallback: false,
                out SDS_VaultCellBlockReason block);
            if (!target.IsValid)
            {
                if (block != SDS_VaultCellBlockReason.None)
                {
                    SDS_Diag.Warn("金库/交互格不可用（" + block + "）",
                        SDS_Diag.Ctx(map, null, vault, null, "cell=" + vault.Position));
                }
                return;
            }
            IntVec3 old = vault.Position;
            if (!TryRelocate(map, vault, target, out IntVec3 moved))
            {
                return;
            }
            SDS_MirrorService.NotifyVaultRelocated(map);
            SDS_Diag.Warn("金库/落点对齐访问格", SDS_Diag.Ctx(map, null, vault, null,
                "from=" + old + " to=" + moved));
        }

        /// <summary>
        /// 落点判据的唯一实现。<paramref name="ignoreZone"/> = true 时把「本格所属的储存区及其槽组」
        /// 视为可清除（其余条件一字不改），只供清障前预判「是否只被储存区挡住」；
        /// 对 edifice / 不可站 / 无法走 / 外来储存建筑的拦截在两种模式下完全一致。
        /// 返回 true 时 <paramref name="reason"/> 恒为 None。
        /// </summary>
        private static bool IsFreeCell(Map map, IntVec3 cell, bool ignoreZone,
            out SDS_VaultCellBlockReason reason)
        {
            if (!cell.IsValid || !cell.InBounds(map))
            {
                reason = SDS_VaultCellBlockReason.OutOfBounds;
                return false;
            }
            if (cell.Fogged(map))
            {
                reason = SDS_VaultCellBlockReason.Fogged;
                return false;
            }
            if (!ignoreZone && cell.GetZone(map) != null)
            {
                reason = SDS_VaultCellBlockReason.Zone;
                return false;
            }
            // 金库自己占着的格不算「被占用」：否则 ResolveVaultCell 会把自己的落点判成
            // 不可用，转去选下一个优先级格，导致每次自愈都搬金库（W37）。
            // 原版 Standable 会扫描格内所有 Thing 的 passability，而镜像（chunk = PassThroughOnly 等）
            // 就 spawn 在金库格上，自格会被永远判成不可站立；自格只保留地形可走判定。
            // 非自格仍走原版 Standable，外来物品 / 建筑照旧拦截。
            Building_SDS_Vault self = GetOn(map);
            bool selfCell = self != null && cell == self.Position;
            if (selfCell)
            {
                if (!cell.Walkable(map))
                {
                    reason = SDS_VaultCellBlockReason.NotStandable;
                    return false;
                }
            }
            else if (!cell.Standable(map))
            {
                reason = SDS_VaultCellBlockReason.NotStandable;
                return false;
            }
            // C1：只有 edifice 建筑真正占格。管线等非 edifice 建筑不进 edificeGrid、不挡人，
            // 且上面的 Standable 已拦下真正挡路的建筑；若仍用 GetFirstBuilding，访问格会被管线这类
            // 可站立的非 edifice 建筑永久判成占用，金库只能退到半径兜底格（W52 / W54 取货随之失效）。
            List<Thing> thingsHere = map.thingGrid.ThingsListAt(cell);
            for (int i = 0; i < thingsHere.Count; i++)
            {
                Thing other = thingsHere[i];
                if (other == null || ReferenceEquals(other, self))
                {
                    continue;
                }
                Building building = other as Building;
                if (building != null && building.def != null && building.def.IsEdifice())
                {
                    reason = SDS_VaultCellBlockReason.Edifice;
                    return false;
                }
            }
            if (map.haulDestinationManager == null)
            {
                reason = SDS_VaultCellBlockReason.None;
                return true;
            }
            // 同一格不能同时属于两个 SlotGroup，否则 ResourceCounter 会数两遍；自己的组除外。
            SlotGroup group = map.haulDestinationManager.SlotGroupAt(cell);
            if (group == null || (self != null && ReferenceEquals(group, self.GetSlotGroup())))
            {
                reason = SDS_VaultCellBlockReason.None;
                return true;
            }
            // 预判模式下，储存区自己的槽组与被清掉的 Zone 同生共死，不算不可清。
            if (ignoreZone && group.parent is Zone)
            {
                reason = SDS_VaultCellBlockReason.None;
                return true;
            }
            reason = SDS_VaultCellBlockReason.ForeignSlotGroup;
            return false;
        }

        /// <summary>
        /// W37 唯一清障实现（建库与自愈共用；由 ResolveVaultCell 在选定该格前调用）。
        /// 只做一件事：把该格从所属储存区摘除（Zone_Stockpile.RemoveCell 会连带
        /// slotGroup.Notify_LostCell，槽组网格立即少这一格，不会双计）。
        /// 不清实物 / 建筑 / 地形；该格是否「值得清」由调用方按 IsFreeCell 预判，这里不重复判定。
        /// </summary>
        private static bool TryClearStorageZoneAt(Map map, IntVec3 cell)
        {
            if (map == null || map.Disposed || map.zoneManager == null || !cell.IsValid)
            {
                return false;
            }
            Zone zone = cell.GetZone(map);
            if (zone == null)
            {
                return false;
            }
            try
            {
                zone.RemoveCell(cell);
                zone.CheckContiguous();
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("金库/清除交互格储存区失败（已忽略）", e);
                return false;
            }
            SDS_Diag.Warn("金库/清除交互格储存区", SDS_Diag.Ctx(map, null, null, null,
                "cell=" + cell));
            return true;
        }

        private void EnsureStorageSettings()
        {
            if (settings == null)
            {
                settings = new StorageSettings(this);
                SDS_Diag.Warn("存档/金库筛选补齐", SDS_Diag.Ctx(Map, null, this, null,
                    "旧存档缺少 settings"));
            }
        }

        public ThingOwner GetDirectlyHeldThings()
        {
            if (emptyContents == null)
            {
                emptyContents = new ThingOwner<Thing>(this, false);
            }
            return emptyContents;
        }

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            // 只把镜像投影挂成子 holder：直接内容物保持为空（只读直接内容的路径看不到库存）。
            SDS_ProjectionHolder projection = SDS_ProjectionService.ProjectionFor(this);
            if (projection != null)
            {
                outChildren.Add(projection);
            }
        }

        public bool HaulSourceEnabled
        {
            get { return true; }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                EnsureStorageSettings();
            }
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            EnsureStorageSettings();
            base.SpawnSetup(map, respawningAfterLoad);
            if (map != null)
            {
                vaults[map] = this;
            }
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            Map map = Map;
            if (map != null && vaults.TryGetValue(map, out Building_SDS_Vault vault) && vault == this)
            {
                vaults.Remove(map);
            }
            // 必须在 base.DeSpawn 之前：原版搬迁循环会把镜像 SplitOff 当成取货扣账。
            if (map != null)
            {
                try
                {
                    SDS_MirrorService.EvacuateForStructureChange(map, "vault-despawn");
                }
                catch (Exception e)
                {
                    SDS_Diag.ErrorOnce("镜像/结构撤离异常（已忽略，继续移除金库）", e);
                }
            }
            base.DeSpawn(mode);
        }
    }

    /// <summary>芯片植入：端点集合 / 芯片缓存失效。</summary>
    [HarmonyPatch(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.AddHediff),
        new[] { typeof(Hediff), typeof(BodyPartRecord), typeof(DamageInfo?), typeof(DamageWorker.DamageResult) })]
    internal static class Patch_SDS_EndpointChipAdded
    {
        public static void Postfix(Hediff hediff)
        {
            try
            {
                if (hediff != null
                    && (hediff.def == SDS_HediffDefOf.ChipA || hediff.def == SDS_HediffDefOf.ChipB))
                {
                    SDS_ImplantUtility.NotifyChipStateChanged();
                    SDS_Rules.NotifyEndpointChanged();
                }
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("端点：芯片植入事件处理失败（已忽略）", e);
            }
        }
    }

    /// <summary>
    /// 芯片取出（手术 / 其他走原版 RemoveHediff 的移除路径）：
    /// 端点集合与芯片缓存失效；芯片识别本身只认 hediff def，不绑定身体部位。
    /// </summary>
    [HarmonyPatch(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.RemoveHediff))]
    internal static class Patch_SDS_EndpointChipRemoved
    {
        public static void Postfix(Hediff hediff)
        {
            try
            {
                if (hediff != null
                    && (hediff.def == SDS_HediffDefOf.ChipA || hediff.def == SDS_HediffDefOf.ChipB))
                {
                    SDS_ImplantUtility.NotifyChipStateChanged();
                    SDS_Rules.NotifyEndpointChanged();
                }
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("端点：芯片取出事件处理失败（已忽略）", e);
            }
        }
    }

    /// <summary>带芯片小人 / 机械体进图：端点候选与可用性都可能变化。</summary>
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.SpawnSetup), new[] { typeof(Map), typeof(bool) })]
    internal static class Patch_SDS_EndpointPawnSpawned
    {
        public static void Postfix(Pawn __instance)
        {
            try
            {
                if (__instance == null)
                {
                    return;
                }
                if (SDS_ImplantUtility.EffectiveChipDef(__instance) != null
                    || __instance.Faction == Faction.OfPlayer)
                {
                    SDS_Rules.NotifyEndpointChanged();
                }
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("端点：小人进图事件处理失败（已忽略）", e);
            }
        }
    }

    /// <summary>玩家派系小人离图：本图可用性与后续暴露口径可能变化。</summary>
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.DeSpawn), new[] { typeof(DestroyMode) })]
    internal static class Patch_SDS_PlayerPresencePawnDespawned
    {
        public static void Prefix(Pawn __instance, out bool __state)
        {
            __state = __instance != null && __instance.Faction == Faction.OfPlayer;
        }

        public static void Postfix(bool __state)
        {
            if (!__state)
            {
                return;
            }
            try
            {
                SDS_Rules.NotifyEndpointChanged();
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("端点：小人离图事件处理失败（已忽略）", e);
            }
        }
    }

    /// <summary>阵营变为 / 不再是玩家：本图可用性与后续暴露口径可能变化。</summary>
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.SetFaction), new[] { typeof(Faction), typeof(Pawn) })]
    internal static class Patch_SDS_PlayerPresenceFactionChanged
    {
        public static void Prefix(Pawn __instance, out bool __state)
        {
            __state = __instance != null && __instance.Faction == Faction.OfPlayer;
        }

        public static void Postfix(Pawn __instance, bool __state)
        {
            try
            {
                bool nowPlayer = __instance != null && __instance.Faction == Faction.OfPlayer;
                if (__state || nowPlayer)
                {
                    SDS_Rules.NotifyEndpointChanged();
                }
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("端点：阵营变化事件处理失败（已忽略）", e);
            }
        }
    }

    /// <summary>
    /// 端点 StorageSettings 同步的唯一实现（核心 / 锚点共用）。
    /// 只镜像原版存储设置，不产生库存 / 事务规则；优先级写入时机仍由调用方决定。
    /// </summary>
    internal static class SDS_EndpointStorageSettings
    {
        internal static void Ensure(ref StorageSettings settings, IStoreSettingsParent owner)
        {
            if (settings == null)
            {
                settings = new StorageSettings(owner);
            }
        }

        internal static bool SyncPriority(ref StorageSettings settings, IStoreSettingsParent owner)
        {
            Ensure(ref settings, owner);
            StoragePriority target = SDS_VanillaState.CurrentStoragePriority;
            if (settings.Priority == target)
            {
                return false;
            }
            settings.Priority = target;
            return true;
        }

        internal static void SyncGlobalFilter(ref StorageSettings settings, ref int syncedFilterVersion)
        {
            SDS_GameComponent_Grid grid = SDS_GameComponent_Grid.Instance;
            SDS_VanillaState state = grid != null ? grid.State : null;
            if (state == null || settings == null || syncedFilterVersion == state.FilterVersion)
            {
                return;
            }
            syncedFilterVersion = state.FilterVersion;
            settings.filter.CopyAllowancesFrom(state.DepositFilter);
        }
    }
}
