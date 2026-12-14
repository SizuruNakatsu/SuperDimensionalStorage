# SuperDimensional Storage · Performance Maintenance Reference

> Positioning: records only the performance mechanisms **already implemented in the current code** and their code locations, serving as a maintenance index; it defines no gameplay rules and does not restate the history of past optimizations.
> Governing constraint: DesignPrinciples.en.md Guideline 3 (one process, one logic) means this mod has exactly one tick driver and one set of invalidation clocks; performance mechanisms are maintained by module ownership.
> Snapshot: 2026-12-09. Paths are relative to the repository root.

---

## 1. Architecture Invariants

1. **Single driver**: periodic work is centralized in `SDS_GameComponent_Grid.GameComponentTick`, tiered at 10 / 30 / 60 / 250 / 300 / 600 ticks; buildings' own `Tick` only serves as buffer fallback and power polling, never carrying heavy periodic work.
2. **Invalidation before refresh**: read-side caches are driven by version numbers / dirty flags / map signatures; the cost of a static game converges to integer comparisons.
3. **Zero cost without endpoints**: the first gate of every query patch is "is this map viewable (W69) and does it have a usable endpoint"; maps not using this mod run at nearly zero overhead.
4. **Space for time**: Def judgments, display things, endpoint buildings, chip signatures, ledger-derived indexes, UI preserved lists, mirror indexes, and projection holders all have invalidation clocks and capacity caps.
5. **Allocation discipline**: zero LINQ on hot paths; static scratch reuse; reflection probes resolved once; diagnostics build strings only on failure branches.

---

## 2. Shared Single Sources (read this before adding any cache)

| Rule / data | Sole implementation | Constraints |
|---|---|---|
| Ledger virtual snapshot | `SDS_Ledger.SnapshotView` / `BuildVirtualEntries` | Caches whole-table entries and ordering by `StockVersion`; read-only contract — callers must not add/remove / reorder / modify entries; `Snapshot(int)` still returns an independent copy |
| Read-side version snapshot | `SDS_Rules.CaptureReadVersions` / `SameReadVersions` | The sole capture and comparison of mirror / endpoint / stock / reservation / filter versions + tick; shared by the resource counter / UI / public API |
| Single-key entry read | `SDS_Core.TryGetStockEntry` → `SDS_Ledger.BuildEntry` | Display things / mirrors / incremental sync share the same construction measure |
| Single-map available core | `SDS_Rules.MapHasOperationalCore` | Reads the structure facts table; shared by L and chip A; power changes are advanced by the 10-tick poll |
| Vanilla ingredient probe | `SDS_BillAlgorithmProbeImpl` (via `SDS_Rules.TryGetBillIngredientFinder` / `SDS_API.TryGetBillIngredientFinder`) | Signatures resolved only once; shared by Vanilla and ThirdModCompat |
| Endpoint settings sync | `SDS_EndpointStorageSettings` | The sole implementation of the core / anchor `EnsureSettings` / `SyncStoragePriority` / `SyncGlobalFilter` |
| Preserved dedup | `SDS_Ledger.AcceptPreservedInstance` | Same reference / same thingID takes only the first; the self-check expectation set is an independent oracle |
| Mirror validity | `SDS_MirrorService.IsLiveOn` | Alive / spawned / same map / not unloaded; inlining a second copy is forbidden |
| Endpoint enumeration | `SDS_VanillaState.StructuresOn` | Enumerates precisely by core / anchor Def, rebuilt by `EndpointVersion` |
| Available / tradable count | `SDS_Availability` | The sole measure; `GetTradableCount` is not zeroed by category disabling |
| Exposure measure | `SDS_Exposure.MapExposesGrid` | Passes the W69 viewable check first (`Find.CurrentMap` / world-object table `Contains`, O(1)), then delegates to `ISDS_PortProvider.IsLocalUsable`, memoized by same tick + `EndpointVersion` |

---

## 3. Tick Budget

| Cadence | Work | Early exit | Code location |
|---|---|---|---|
| Every tick | The single global driver: ledger Tick → state Tick → nudges → inspection | `GameComponentTick` | `SDS_GameComponent_Grid.cs` |
| Every tick (O(1)) | Save-load mirror Job remapping / loading-row restoration / Offer bridge | Returns immediately when pending is false; returns immediately when the Offer table is empty | `SDS_VanillaState.cs`, `SDS_OfferBridge.cs` |
| Every 300 ticks (O(1)) | Save-entered notice (first-save operation guide + update notice) | Checks `noticeLettersDone` first; returns immediately when the counter has not reached its tick; permanently early-exits once both letters are handled | `SDS_VanillaState.cs` |
| Every tick (O(1)) | Endpoint buffer fallback drain | Returns immediately when the buffer is empty | `SDS_EndpointUtility.cs` |
| 10 ticks | Core availability poll (truth source of global switch G) | `RegisterFact` only on change | `SDS_Buildings.cs` |
| 30 ticks | Mirror sync effective cap; stock nudges; resource counter minimum interval; load retry; Milira hint | Each gated by its own `next*Tick` | `SDS_Mirrors.cs`, `SDS_GameComponent_Grid.cs`, `SDS_Exposure.cs`, `SDS_VanillaState.cs` |
| 30 ticks | Anchor availability poll | `RegisterFact` only on change | `SDS_Buildings.cs` |
| 60 ticks | Access point usability cache (reachability + cell legality) | `ReachCacheTicks = 60` + version + capacity 128; activity-area changes take effect within at most 60 ticks (W70) | `SDS_AccessPoints.cs` |
| Every call (O(1)) | W70 position-class forbid forwarding | Only mirrors / the vault enter; checks the `IsMirror` hash first, then reuses the access-point cache | `SDS_Search.cs`, `SDS_AccessPoints.cs` |
| Every call (O(slot count)) | W70 cell-level forbid forwarding (hot path) | Fixed gate order: `SDS_MirrorRegistry.Any` → whether the current Job's slots contain "a mirror on that cell" → only then resolve endpoints; other cells / real things cost nothing extra | `SDS_Search.cs`, `SDS_AccessPoints.cs` |
| Every tick (per Pawn) | W68 bill-ingredient reachability gate memoization | Returns immediately when same tick + `EndpointVersion` hits | `SDS_MirrorReachGate.cs` |
| 60 ticks | Offer timeout reclamation / preserved supply cleanup | Returns immediately when the table is empty | `SDS_OfferBridge.cs` |
| 60 ticks | UI preserved-list fallback refresh | `VersionTickThreshold = 60` | `SDS_UI.cs` |
| 60 ticks | Access point building list cache cap | `CacheTicks = 60` + `EndpointVersion` | `SDS_AccessPoints.cs` |
| 60 ticks | CE reload availability positive cache | `PriorityCacheTicks = 60` | `SDS_ModCompat_CE.cs` |
| 204 ticks | Yields to the vanilla ResourceCounter whole-table recount | Skips when `now % 204 == 0` | `SDS_Exposure.cs` |
| 250 ticks | Structure reconciliation / reservation aging-out / reclaim inspection / ledger preserved inspection / pruning of caches holding map references | Each independently gated | `SDS_GameComponent_Grid.cs`, `SDS_Ledger.cs`, `SDS_VanillaState.cs` |
| 250 ticks | Mirror build-failure retry | `RetryIntervalTicks = 250` | `SDS_Mirrors.cs` |
| 250 ticks | CE reload check cooldown | `CheckCooldownTicks = 250` | `SDS_ModCompat_CE.cs` |
| 300 / 600 ticks | Wealth recount / apparel optimization nudge debounce | `WealthRecountIntervalTicks` / `ApparelNudgeIntervalTicks` | `SDS_GameComponent_Grid.cs` |
| 600 ticks | Vault drop-point self-heal (W37, sweeping only player-viewable maps (W69)) | Early exit: this map is not viewable / no core / already on the core interaction cell / no free core cell; the sweep no longer requires the map to already have mirrors; only processes core interaction cells (only when no usable core cell exists does it clear one cell's storage zone), no radial / whole-map scan | `SDS_GameComponent_Grid.cs` (`SweepVaultAccessInvariants`), `SDS_Mirrors.cs` (`EnforceVaultAccessInvariant`), `SDS_Buildings.cs` (`ResolveVaultCell` / `TryClearStorageZoneAt` / `EnforceAccessInvariant`) |
| 500 ticks | Source-exclusion markers / hauling transit table pruning | Clears immediately when full, ignoring the interval | `SDS_ProducedThingMarker.cs`, `SDS_Destinations.cs` |
| 6000 ticks | W55 "category full" one-shot notice | `CapacityNoticeTicks = 6000` | `SDS_Destinations.cs` |
| 60000 ticks | Source-exclusion marker lifetime / protected output lifetime | Expired cleanup | `SDS_ProducedThingMarker.cs`, `SDS_ReclaimRegistry.cs` |
| Event-driven | StockVersion / ReservationVersion / FilterVersion / EndpointVersion / map set signature / Harmony hook points | Invalidates on change | See §4 |

---

## 4. Caches and Invalidation Clocks

### 4.1 Ledger / Rules

| Cache | Invalidation source | Cleanup | Location |
|---|---|---|---|
| `stock` / `stockVitals` / `snapshotView` | `StockVersion` | The ledger is replaced with the save | `SDS_Ledger.cs` |
| `preservedByKey` / `preservedKeysByInnerDef` / member references and ID sets | `preservedIndexDirty`; `MarkPreservedIndexDirty` / ownership changes / load | `ClearPreservedOwner` + ledger replacement | `SDS_Ledger.cs` |
| `categoryKeys` / `keysByDef` | `categoryDirty` / `categoryVersion` / `keysByDefVersion` | `InvalidateDerivedIndexes` | `SDS_Ledger.cs` |
| `changedStockKeys` / `stockDirtyAll` | Write path `MarkStockKeyChanged`; load / over 4096 keys / endpoint changes escalate to full sync | `DrainChangedStockKeys` | `SDS_Ledger.cs` |
| Structure facts / `availableCore` | `Register` / `Unregister` / `Reconcile` / `Clear` | `structures.Clear` (E1) | `SDS_StructureRegistry.cs` |
| Endpoint clocks | `NotifyEndpointsChanged` / `Reset` | `SDS_EndpointContractCache.Reset` (E1) | `SDS_EndpointContractCache.cs` |
| `rebuildCache` / `gearRebuildCache` | Cleared on Def / setting changes | `SDS_StockRules` | `SDS_StockRules.cs` |
| Chip signature cache | Chip state changes / `NotifyChipStateChanged` / pruned when over 512 | `ResetChipCache` (E1) | `SDS_ImplantUtility.cs` |
| Vanilla ingredient probe | Resolved once per process | Not registered in `ResetAll` (process-level constant) | `SDS_BillAlgorithmProbe.cs` |

### 4.2 Vanilla Queries / UI / Mirrors

| Cache | Invalidation source | Cleanup / cap | Location |
|---|---|---|---|
| `counterVersions` (resource counter) | Five-dimension versions + `% 204` yield + 30-tick minimum interval | Full clear across 32 maps; `SDS_Exposure.Reset` | `SDS_Exposure.cs` |
| `mapVisibilityCache` | Same tick + `EndpointVersion`; host replacement invalidates the whole table | Full clear at 64 entries | `SDS_Exposure.cs` |
| `preservedCountByDef` / `groupCoverCache` | Valid within a single resource counter refresh | Cleared when the refresh ends | `SDS_Exposure.cs` |
| `counterMaps` (ResourceCounter → Map) | Reflection only on miss | Full clear at 64 entries; `Reset` | `SDS_Exposure.cs` |
| UI preserved list `cachedPreserved` | Five-dimension versions + 60-tick fallback | `SDS_ReadOnlyUI.Reset` (E1) | `SDS_UI.cs` |
| `displayCache` / `displayKeys` / `bucketDisplayCache` | A stale representative true body only releases the reference, never destroys it | `ResetDisplayCaches` (E1) | `SDS_OutputUtility.cs` |
| `mirrors` / `mirrorKeys` / `Version` | Mark / Unmark / RemoveMap / Sync / Reset | `SDS_MirrorService.Reset` (E1) | `SDS_Mirrors.cs` |
| Per-map mirror index `mirrorsOnMap` / `mirrorMapOf` | Mark / IndexOn / Unmark / Clear | `SDS_MirrorRegistry.Clear` | `SDS_Mirrors.cs` |
| `endpointCaches` (`StructuresOn`) | `EndpointVersion` | Map unload / `Reset` | `SDS_VanillaState.cs` |
| Access point building / reachability caches | 60 / 30 ticks + `EndpointVersion` + version | Pruned at 128 entries | `SDS_AccessPoints.cs` |
| W68 bill-ingredient reachability gate | Same tick + `EndpointVersion` | Pruned at 128 entries; `SDS_MirrorReachGate.Reset` (E1) | `SDS_MirrorReachGate.cs` |
| Projection holder cache | Object references + pruned at 256 | `SDS_ProjectionService.Reset` (E1, including `tmpMirrors`) | `SDS_Projection.cs` |
| Derived quantities `derivedCounts` / `derivedMakeable` | `RealTime.frameCount` | `SDS_Selection.Reset` (E1) | `SDS_Selection.cs` |
| `tickLoadSelections` / failure cooldown | Same tick / 250 ticks | `SDS_TransportVirtual.Reset` (E1) | `SDS_TransportVirtual.cs` |
| Offer table | 60-tick reclamation / early exit on empty | `SDS_OfferBridge.Reset` (E1) | `SDS_OfferBridge.cs` |
| Hauling transit table | 500 ticks / 4096 cap | Cleared immediately when full | `SDS_Destinations.cs` |
| Source-exclusion markers | 500-tick pruning / 60000 lifetime | `SDS_ProducedThingMarker.Reset` (E1) | `SDS_ProducedThingMarker.cs` |
| Protected outputs | 60000 lifetime | `SDS_ReclaimRegistry.Reset` (E1) | `SDS_ReclaimRegistry.cs` |
| CE / Milira throttle tables | Their own cooldowns / 30 ticks | Adapter `ResetStatics` | `SDS_ModCompat_CE.cs`, `SDS_ModCompat_MiliraExpanded.cs` |

### 4.3 Static Cleanup (E1)

- Sole entry: `SDS_StaticState.ResetAll`, called from the `SDS_GameComponent_Grid` constructor; each module registers in `RegisterAll`.
- Must register: caches and scratch that vary by Map / physical reference / current save; only references are cleared, physical things are never destroyed.
- Not registered: process-level constants (reflection `MethodInfo` / `FieldInfo`, Provider instances), transient re-entry guards.

---

## 5. Hot-Path Costs and Guardrails

| Path | Frequency | Complexity | Main allocations | Guardrails | Location |
|---|---|---|---|---|---|
| Take / ingredients / hauling judgment | Every item query | O(structure facts) + O(endpoints) | Endpoint handles, candidate Lists | Endpoint buildings cached by version; single-map available core reads the structure facts | `SDS_EndpointResolver.cs`, `SDS_EndpointProvider.cs` |
| Resource counter refresh | ≤ 30 ticks / map | O(defs × keys × groups × cells) + O(defs × preserved) | Per-def preserved temp amounts | Five-dimension versions + `% 204` + 30 ticks + 32 maps | `SDS_Exposure.cs` |
| Bill ingredient check | Every frame of the bill UI / every check | O(entries + preserved) + sort (once per version) | Shared snapshot + preserved List | UI preserved-list version cache | `SDS_BillIngredientQuery.cs`, `SDS_UI.cs` |
| Bill-ingredient candidates (W68 gate) | Per ingredient candidate item | O(1) (hit: per-Pawn per-tick cache; miss: falls to the 30-tick reachability cache) | None | Applies only to mirrors and valid Pawns | `SDS_MirrorReachGate.cs` |
| Mirror sync | 30 ticks (when dirty) | Incremental O(changed keys × viewable maps); full on load / endpoint changes | Changed-key List + single-key entries | Version + dirty + 30 ticks + full sync on overflow | `SDS_Mirrors.cs` |
| 250-tick reconciliation / priority sync | 250 ticks | O(SDS buildings) | Fact Lists | Precise enumeration by core / anchor Def | `SDS_GameComponent_Grid.cs`, `SDS_Buildings.cs` |
| Vault drop-point ownership judgment | Every `IsFreeCell` (creation / self-heal, ≤600 ticks / map) | O(1) | None | Single-cell query via `HaulDestinationManager.SlotGroupAt` (one slot group per cell; overlap is an illegal state) | `SDS_Buildings.cs` (`IsFreeCell`) |
| Core interaction cell clearing (W37) | Per drop-cell resolution (creation / self-heal, ≤600 ticks / map), and only when the map has no usable core cell, triggered once | O(core endpoints) | None | Only on the cell with the smallest `thingIDNumber` and no obstacle other than a storage zone: `Zone.RemoveCell` + `CheckContiguous`; at most one cell cleared; never touches real things / buildings / terrain | `SDS_Buildings.cs` (`TryClearStorageZoneAt`) |
| Vault drop-point self-heal (W37) | Every 600 ticks / player-viewable map (W69) | O(enabled endpoints); an actual relocation is one-shot O(all mirror keys) | None | Returns immediately when this map is not viewable / no core / already on the core interaction cell / no free core cell; when no vault exists, rebuilds via `TryPrepareMirrorCell` and schedules one full sync; never enters radial / whole-map fallback | `SDS_GameComponent_Grid.cs` (`SweepVaultAccessInvariants`), `SDS_Mirrors.cs` (`EnforceVaultAccessInvariant`), `SDS_Buildings.cs` (`EnforceAccessInvariant` / `ResolveVaultCell`) |
| Window drawing | Every frame | O(visible rows) | Row objects (on rebuild) | Four-condition rebuild + virtual scrolling | `Window_SuperSpace.cs` |
| Endpoint availability judgment | Every port query | O(structure facts) / O(1) | None | Chip signature cache; structure facts maintained as booleans | `SDS_StructureRegistry.cs`, `SDS_ImplantUtility.cs` |

---

## 6. Maintenance Conventions

1. **Every new cache must answer**: who advances its invalidation clock; whether it is registered under E1; its capacity cap; whether it crosses saves.
2. **Shared snapshots go only through `SnapshotView`**: no second whole-table dictionary / second snapshot may be built; `Snapshot(int)`'s independent-copy semantics are reserved for the public contract.
3. **Read versions go only through `SDS_Rules.CaptureReadVersions`**: do not copy the `SDS_ReadVersions` structure or write another Capture.
4. **Shared single sources must not be inlined**: the single-map available core, the ingredient probe, endpoint settings sync, mirror validity, and preserved dedup may only be called through the §2 entries.
5. **The public contract is not deleted based on in-repo call counts**: `Snapshot(int max)` / the `SDS_API` adapter bridge remain external contracts even with no in-repo callers.
6. **Process-level constants stay out of `ResetAll`**: reflection probes, Provider instances; caches that vary by Map / physical reference / save must be registered.

---

## 7. Landing Data of Read-Side / Transaction Invariants (R1–R14 / W1–W16)

> This section only registers the **concrete landing points, guardrails, and verification evidence** of these invariants; for the normative sentences and authoritative documents see RuleIndex.en.md; this section does not restate the rule text (Guideline 3).

| ID | Constraint essentials | Code landing points | Invalidation / cap / guardrail | Verification evidence |
|---|---|---|---|---|
| R1 | Reads are read-only; the trade registration is the sole write point | `SDS_Trade.cs`, `SDS_Search.cs`, `SDS_Exposure.cs` | Read sessions end at Freeze; writes happen only in display-thing construction and the executor | Code review |
| R2 | Same candidates + same projection = same result | `SDS_Search.cs` (`SDS_SearchRanker`), `SDS_AccessPoints.cs` | One projection function; candidates keyed by `Thing` reference | Code review |
| R3 | Sort keys are conditionalized | `SDS_Search.cs` (`SDS_SearchRanker`) | `priorityGetter` is read once per candidate and cached | Code review |
| R4 | Distance uses the nearest access point | `SDS_AccessPoints.cs` | `TryGetNearestReachableAccess` is the sole implementation | Code review |
| R5 | Source / destination reachability are separate | `SDS_AccessPoints.cs`, `SDS_Search.cs` | Source-reachable ≠ destination-reachable; `CanReachViaAccess` is the sole entry | Code review |
| R6 | Available-count measure | `SDS_Availability.cs` (W22) | `GetAvailableCount` / `GetTradableCount`; results clamped to 0 | Self-check `AssertAvailableWithinTotal` |
| R7 | Total reads the ledger / live true bodies | `SDS_Ledger.cs`, `SDS_Exposure.cs` | `EnsurePreservedIndex` dedupes by reference + thingID | `LedgerTests` |
| R8 | Snapshots are versioned | `SDS_ReadVersionsCapture.cs`, Contracts `SDS_ReadVersions` | tick / mirror / endpoint / stock decide invalidation; 60-tick fallback | `ContractTests` |
| R9 | Snapshots are not reservations | `SDS_WithdrawTransaction.cs` | The transaction rechecks before executing | `TransactionTests` |
| R10 | Candidates dedupe by `Thing` reference | `SDS_Search.cs` | The same mirror is compared only once across multiple entries | Code review |
| R11 | Holder read depth is explicit | `SDS_Ledger.cs`, `SDS_Exposure.cs` | `SDS_PreservedHolder` is single-level; recursion goes only through `GetChildHolders` | `LedgerStructureTests` |
| R12 | Saves store only verifiable state | `SDS_Ledger.cs`, `SDS_VanillaState.cs` | Audit on the first tick after load; no rebuild by def | `LedgerStructureTests` |
| R13 | Unresolved defaults to preserved | `SDS_Ledger.cs`, `SDS_StockData.cs` | Supply zeroed, vitals kept; clearing goes only through `SDS_Core.ClearUnresolved` | `LedgerTests` / `MigrationTests` |
| R14 | Display aggregation keys stay out of read paths | `SDS_OutputUtility.cs`, `SDS_TransportVirtual.cs` | `TryNormalizeRowKey` is the sole resolver | Code review |
| W1 | Single debit point | `SDS_WithdrawTransaction.cs`, `SDS_Ledger.cs` | The W1 call graph of `CheckRuleSingleSource.ps1` | `TransactionTests` |
| W3 | Delivery mode is fixed | `SDS_WithdrawTransaction.cs` | No switching after `Begin`; `VirtualHandoff` is refused | `TransactionTests` |
| W4 | Failure rolls back only the undelivered | `SDS_WithdrawTransaction.cs` (`Rollback`) | Exact to the item; nothing duplicated, nothing lost | `ReturnTests` |
| W6 | The search layer is read-only | `SDS_Search.cs` | No materialization, no debiting | Code review |
| W7 | Settlement goes through transactions | `SDS_Trade.cs`, `SDS_CaravanTransport.cs`, `SDS_TransportVirtual.cs` | No cross-dialog reservations | Code review |
| W8 | Writes are refused when G is off | `SDS_WithdrawTransaction.cs`, `SDS_RulesImpl.cs` | The G gate; deposits are not restricted | `TransactionTests` |
| W9 | Delivery form is decided by the vanilla contract | `SDS_JobTargets.cs`, `SDS_Mirrors.cs` | Default Hand; `SpawnedTarget` is the escape hatch only | `TripCountTests` |
| W10 | Multi-key all-or-nothing | `SDS_WithdrawTransaction.cs` | Multiple passes = multiple transactions; no cramming when capacity is insufficient | `TransactionTests` |
| W11 | Multi-key reservations are atomic | `SDS_Ledger.cs`, `SDS_WithdrawTransaction.cs` | Validate all first, then write together | `ReservationTests` |
| W12 | Debiting goes through the reservation-aware executor | `SDS_WithdrawExecutor.cs` | Scattered `TryWithdraw` forbidden; external consumption is the exception | The W1 call graph of `CheckRuleSingleSource.ps1` |
| W13 | Ground materialization uses exact references | `SDS_WithdrawTransaction.cs`, `SDS_Mirrors.cs` | Rollback is exact to the item | `ReturnTests` |
| W14 | Transaction objects are not persisted | `SDS_VanillaState.cs`, `SDS_Ledger.cs` | `jobLoadID` rebuilt; reclaimed by `AuditReservations` | `LedgerStructureTests` |
| W15 | Scope is fixed at `Begin` | `SDS_WithdrawTransaction.cs` | Instant / Job; Session has merged into Instant | Code review |
| W16 | Saves store only verifiable reservations | `SDS_Ledger.cs` | Plan rebuilt on load; preserved true bodies persisted by the private owner | `LedgerStructureTests` |

**Maintenance constraint**: when adding / modifying any invariant above, first update the normative sentences in RuleIndex.en.md and the authoritative documents, then sync this table's landing points; this table must not add a second set of criteria.
