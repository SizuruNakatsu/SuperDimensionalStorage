# SDS.Vanilla Rules

> Purpose: the item-by-item verifiable implementation constraints of this module. The rule bodies of W / R / E are in §10 of this document (authoritative summary); the bodies of the S series are authoritative in §9 of this document; the mirror visibility conclusions are in §11; all other sections of this document only record implementation sites and verification methods.
> Signatures: see [Interfaces.en.md](Interfaces.en.md); global hard constraints: see ModuleRules.en.md; the reasoning behind the rules: see [DesignDecisions.en.md](DesignDecisions.en.md); patch counts and file distribution: see PatchInventory.en.md.

## 1. Rule Master Table

| ID | Rule | Basis | Verification |
|---|---|---|---|
| V1 | No references to `SDS.ThirdModCompat`; no target-mod packageId / type names / adapter branches may appear | ModuleRules.en.md 2.3, 6.4 | `CheckAssemblyBoundaries.ps1` reference graph; `Grep "ThirdModCompat\|Mehni.PickUpAndHaul\|CETeam.CombatExtended"` must return 0 |
| V2 | Do not invent CRUD rules: capacity, shortfall, sorting, reservations, debiting, and rollback call only `SDS_Core` / `SDS_Rules` / Contracts; Vanilla only provides facts and execution | ModuleRules.en.md 6.4 | Manual review; `Grep "SDS_Core\.\|SDS_Rules\."` checked against the whitelist in [Interfaces.en.md](Interfaces.en.md) 2.3; any new `total − reserved` style computation is a failure |
| V3 | No direct references to the internal types of Core / Rules: `SDS_WithdrawExecutor`, `SDS_WithdrawTransaction`, `SDS_ReturnUtility`, `SDS_StockRules`, and the private owners of `SDS_Ledger` (`SDS_ReclaimRegistry` has been internal to this module since C1 and is not on this list) | ModuleRules.en.md 6.4; ModuleInterfaces.en.md 3.1 | `CheckAssemblyBoundaries.ps1` type whitelist; a compile-time CS0122 is a failure |
| V4 | 116 attribute patch classes + 29 registry entries, conserved counts; patch class names unchanged; all in this assembly | ModuleRules.en.md 7 | `VanillaContractTests.PatchInventory_V2ToV5_HasOneHundredTwelvePatchClasses`; `MirrorContractTests.GuardRegistry_HasNineteenEntries` / `ProjectionOwnerBridge_HasTenEntries`; `CheckPatchInventory.ps1` |
| V5 | New vanilla seams default to Postfix + explicit `Priority.Low`; new Prefixes must explicitly declare a priority, be registered as a new row in §2 with a stated reason, and must not change ledger semantics. Existing Prefixes (including dynamic registry handlers) and classes not marked Low are kept as-is, are not retroactively ratified, and must not be cited as precedent for new classes; `Patch_SDS_ResourceCounterFastRefresh` is a throttling Prefix, and frozen-version Prefixes such as `Patch_SDS_PotentiallyMissingIngredients` remain unmarked | [DesignDecisions.en.md](DesignDecisions.en.md) 3.3 item 1; `Patch_VanillaSeams.cs` | `Grep "\[HarmonyPriority\(Priority\.Low\)\]"` + row-by-row comparison of new classes against §2; for legacy exceptions see the §2 note |
| V6 | `SDS_PatchInstaller` scans only `Assembly.GetExecutingAssembly()`, with per-class try/catch; Harmony ID is fixed at `sizuru.sds.vanilla` | ModuleRules.en.md 7, 9 | `VanillaContractTests.PatchInstaller_HarmonyId_IsStable`; `Grep "GetTypesFromAssembly"` must allow exactly 1 occurrence |
| V7 | Mirror physical operations forbid `mirror.SplitOff`, `mirror.TryAbsorbStack`, direct ledger writes, and `DeSpawn` without `Unmark`; partial takes use `SDS_OutputUtility.MakeDisplayThing` | ModuleInterfaces.en.md 4.3; W20 | Code review of the two `SDS_MirrorPhysicalOps` method bodies: no `SplitOff` / `TryAbsorbStack` / ledger writes |
| V8 | Save node names and LookModes locked: `inputBuffer` (Deep), `sdsReclaim` (Deep, owned by this module since C8), `sdsMirrors` (Reference), `depositFilter` (Deep), `coreStoragePriority` (Value), `introNoticeShown` (Value), `sidebarUI` (Deep), `transportLoadRequests` (Deep), `sdsMirrorJobTargets` (Deep, W60) | ModuleInterfaces.en.md 4.1, 4.4; ModuleRules.en.md 3 | `Grep "Scribe_.*Look"` checked against node names; save → load back → re-save verbatim comparison (automation pending) |
| V9 | `SDS_GameComponent_Grid` does not implement `IThingHolder`; `ExposeData` only serializes content — it does not rebuild the ledger or re-attach `SDS_Core` | ModuleInterfaces.en.md 4.1 | `VanillaContractTests.Grid_Shell_CreatesLedgerAndState_WithoutThingHolder` |
| V10 | Runtime static caches are registered only via `SDS_Vanilla.RegisterAll`, 20 entries in total; display-thing caches only clear references and never destroy physical things | E1; DiagnosticsCoverage.en.md M | `Grep "SDS_StaticState.Register" SDS_Vanilla.cs` count = 20; `VanillaContractTests.Vanilla_RegisterAll_IsIdempotent`; startup log "registered N / cleared M" |
| V11 | The 9 host implementation classes are all `internal sealed` with parameterless constructors; they read no `Instance` / `State` / `Find` / `Def` at construction time; every method call reads fresh | ModuleInterfaces.en.md 4.2 | `VanillaContractTests.HostImplementations_ConstructWithoutGameState`, `VanillaServices_Defaults_WithoutSave`, `EndpointProvider_EmptyWithoutSave` |
| V12 | Failure handling: a single patch failure logs `Warn` and continues; runtime exceptions log `ErrorOnce` and then return safe values; `SDS_Diag.Fail` is reserved for data-consistency failures | ModuleInterfaces.en.md 2.1; DiagnosticsCoverage.en.md 4 | Code review of all `catch` branches; `MirrorContractTests` empty-world cases must not throw |
| V13 | The public surface is limited to the §2 whitelist of ModuleResponsibilities.en.md; all other types / members stay internal | ModuleRules.en.md 5 | `CheckAssemblyBoundaries.ps1` type-level whitelist |
| V14 | Constructing projections such as display things / mirrors must copy silently: quality writes only the `CompQuality` storage field, and calling `CompQuality.SetQuality` or any API that triggers def generation hooks (`PostQualitySet`, `PostPostGenerated*`) is forbidden; identity text needed for display (e.g. Book title / description) is copied from the true body; real materialization (partial takes, preserved usage) still goes through Core's real quality semantics | W19; `SDS_OutputUtility` | `Grep "ApplyQualitySilent"`: display / proxy construction may only use that entry; `Grep "SDS_Core.ApplyQuality"` may only appear in the real materialization branch |

## 2. Patch Rules and Prefix Whitelist

> This table is a **category whitelist**, not a per-class inventory: existing Prefixes are spread across multiple business files; the authoritative full list is the source-level `Grep "public static bool Prefix"`; any new Prefix must add a row to this table with a stated reason.

| Category | Allowed Prefixes / Postfixes / Finalizers | Location | Constraint |
|---|---|---|---|
| Throttled refresh | `Patch_SDS_ResourceCounterFastRefresh.Prefix` | `Patch_VanillaSeams.cs` | Only fires `UpdateResourceCounts()` once per 30-tick throttle window, without changing the return value; no `HarmonyPriority` (frozen-version behavior preserved) |
| Intercepting guards | The 19 `SDS_MirrorGuardRegistry` Prefixes / Postfixes | `SDS_MirrorGuardRegistry.cs` | Each entry declares an explicit `Priority`; only returns false / filters, never writes the ledger |
| Projection owner translation | The 10 `SDS_ProjectionOwnerBridge` Prefixes / Postfixes / Finalizers | `SDS_ProjectionOwnerBridge.cs` | Only translates take primitives; failures go through `SDS_TakeService.ReturnToGridOrDrop` |
| Write takeover / validation | `TradeDealValidate`, `TradeableResolveTrade`, `BeaconLaunchTake`, `SettlementGiveBought`, `CaravanGiveBought`, `CaravanValidate`, `CaravanBlockInstant`, `OwnerTryAdd`, `OwnerTryAddOrTransfer`, `JobMirrorTargets`, `NoWearMirror`, `ReclaimJobTargets`, `TransporterDepositIdentity`, `PortalDepositIdentity` | Individual business files | Prefixes perform a single decision / single transaction; new entries must explicitly declare a priority (default Low) |
| Search / reachability | `ClosestGlobal`, `ClosestGlobalReachable`, `ReachabilityMirror` (Prefix); `ClosestReachable`, `ClosestRegionwisePrioritized`, `StealValueIgnoresHiddenGrid` (Postfix) | `SDS_Search.cs` | Only recompute / supplement candidates / translate reachability, never touch the ledger; region priority is enforced only by Prefix-type adapters (S9) |
| Storage-state decisions | `MirrorIsInValidStorage`, `MirrorStoragePriority` (Prefix); `MirrorIsInAnyStorage`, `MirrorHaulDestination` (Postfix) | `SDS_MirrorBehavior.cs` | Only answer storage facts, never write the ledger |
| Mirror take / absorb / carry | `MirrorAbsorb` / `MirrorAbsorbWithComps`, `MirrorTakeOnSplitOff`, `MirrorCarry` / `MirrorCarryCounted` (Prefix); `StartCarryAlreadyCarried` (Postfix) | `Patch_Mirrors.cs`, `SDS_StartCarryDepositFold.cs` | Take the true body first, then hand off to vanilla; `StartCarryAlreadyCarried` additionally carries the W62 self-deposit posting |
| Non-exclusive reservations | `MirrorReserveNonExclusiveCanReserve` / `...CanReserveStack` (Prefix) | `SDS_MirrorReservations.cs` | Only admits mirror reservations; refuses / returns 0 when G is off (W61) |
| Consume-point materialization | `WearConsumeSeam`, `EquipConsumeSeam`, `UseItemConsumeSeam`, `IngestConsumeSeam` (Prefix) | `SDS_MirrorConsumeSeams.cs` | Swaps in the true body at the consume point; on failure does not take over (W59) |
| Preserved-only materialization | `XenogermMaterialize`, `GrowthVatSelectEmbryo`, `CasketAcceptPreservedCorpse`, `PlaceBlueprintForInstall` (Prefix / Finalizer) | `SDS_PreservedUsage.cs` | Materializes the true body first, then hands off to vanilla; on failure blocks or returns |
| Medical gate | `MedicalIngredientGate` (Prefix) | `SDS_PreservedBill.cs` | Filters only by medicine level; the sole decision lives in `SDS_MedicalGate` (S17) |
| Player possession / hotkeys | `PlayerHasDef` (Prefix), `Hotkeys` (Prefix) | `SDS_Selection.cs`, `SDS_Hotkeys.cs` | Read-only recomputation / UI input; never touches the ledger |
| Wealth filter | `WealthItemsFilterProjection` (Prefix) | `Patch_Mirrors.cs` | Filters projections only by the vanilla pawn standard |
| Map-exit allowance | The `MapDeinitAllowMirrorDespawn` Prefix + Finalizer | `Patch_Mirrors.cs` | Temporarily permits `AllowDeSpawn` during map unload and restores it afterwards; no debiting |
| Destroy guards | The `MirrorDestroyConsume` / `MirrorDestroyConsumeWithComps` Prefix + Finalizer | `Patch_Mirrors.cs` | W19 external destruction: enters a single close-out transaction, then debits the whole stack per the mirror's current `stackCount`, closes out the Job, `Unmark`s, and allows; within the transaction a repeated `Destroy` of the same mirror is intercepted directly, other mirrors only settle the ledger without ending the Job; failure rollback (including average HP / rot); internal cleanup `Unmark`s first |

**Legacy exceptions (2026-11-17)**: the module-wide Prefix method count is reconciled against the source (including dynamic registry handlers; 48 of the 116 attribute classes lack `HarmonyPriority`), kept as-is and must not be cited as precedent for new classes. The 8 currently unmarked-Low entries in the "Write takeover / validation" row: `TradeDealValidate`, `BeaconLaunchTake`, `SettlementGiveBought`, `CaravanGiveBought`, `CaravanValidate`, `CaravanBlockInstant`, `TransporterDepositIdentity`, `PortalDepositIdentity`. Other unmarked classes include 9 in `SDS_PreservedUsage`, 9 in `Patch_Trade`, 6 in `Patch_CaravanTransport`, 5 in `Patch_TransportLoad`, 4 in `SDS_MirrorConsumeSeams`, 4 in `SDS_Buildings`, etc.; reconcile the full list against the source.

Any new Prefix / Finalizer must simultaneously satisfy: a single purpose, explainability as a "vanilla contract gap", and no second debiting / job-assignment / rollback path. Check: `CheckPatchInventory.ps1` + manual diff.

## 3. Harmony Installation Scope

- Installs only `SDS.Vanilla`: `SDS_PatchInstaller.Install` uses `AccessTools.GetTypesFromAssembly(Assembly.GetExecutingAssembly())`; repeated calls are idempotent.
- Order: the 116 attribute classes are patched one by one via `CreateClassProcessor(type).Patch()` → `SDS_MirrorGuardRegistry.Apply` → `SDS_ProjectionOwnerBridge.Apply` → `SDS_CellOnlyWorkGiverPatches.Apply`. Attribute classes get per-class try/catch; the two registries use per-entry try/catch internally; the three `Apply` calls themselves have no outer try/catch (an exception thrown outside the per-entry loops aborts the subsequent segments).
- Runtime additions: `SDS_PatchInstaller.ApplyRuntimeHooks()` and `SDS_CellOnlyWorkGiverBootstrap` re-run the W63 site guard after defs load; `Applied` guarantees idempotence.
- Reporting: `SDS_Diag.Message` prints "A/B = applied/declared"; the failure list goes through `SDS_Diag.Warning`; each registry prints its own A/B.
- Check: `CheckPatchInventory.ps1` (reconciled per assembly), `VanillaContractTests.V4_PatchClasses_ArePresent` / `V5_PatchClasses_ArePresent`, startup logs.

## 4. Mirror and Projection Prohibitions

| Prohibited | Reason | Check |
|---|---|---|
| `mirror.SplitOff(count)` | `Patch_SDS_MirrorTakeOnSplitOff` would translate it back into a take transaction, recursing | `Grep "SplitOff" SDS_Mirrors.cs`; 0 within the physical class |
| `mirror.TryAbsorbStack(...)` | `Patch_SDS_MirrorAbsorb` translates mirror absorption into take-first-then-merge | Same as above |
| Direct `Ledger.TryDebitVirtual` / ledger writes | Debiting and rollback are allowed only via Core transactions | `Grep "Ledger\.(Try|Get)"`; read-only only |
| `DeSpawn` without `SDS_MirrorRegistry.Unmark` | `Patch_SDS_MirrorNoDeSpawn` intercepts, and the mirror table leaks stale entries | Review `TryTakeWholePhysical` / `EvacuateForStructureChange` |
| Creating display things directly with `ThingMaker.MakeThing` | Loses keys / vitals / quality materials | Always go through `SDS_OutputUtility.MakeDisplayThing` / `MakePreservedDisplayThingFrom` |
| Calling `CompQuality.SetQuality` on display-thing / mirror construction | It triggers the def's `PostQualitySet`: Book generates its author pawn — one manifest open spawned 60+ pawns in a batch | Projections always go through `SDS_OutputUtility.ApplyQualitySilent`; only real materialization may call `SDS_Core.ApplyQuality` (V14) |
| Mirrors double-counted by `ResourceCounter` | The same mirrors are counted once via endpoint projections and once via the spawned list | `Patch_SDS_MapChildHoldersExposure` detaches endpoints / vaults; `MirrorContractTests.Exposure_NoWorld_ReturnsZero` |

## 5. Save Rules

| Object | Node / Field | Rule | Check |
|---|---|---|---|
| `Building_SDS_Core` / `Building_SDS_Port` | `inputBuffer` (`Scribe_Deep`, owner=this) | Rebuilds on load when empty in `PostLoadInit`; buffer contents are digitized by the Tick fallback | `Grep "inputBuffer" SDS_Buildings.cs` |
| `SDS_GameComponent_Grid` | `sdsReclaim` (`Deep`) | Read and written only by this component (sibling of this ledger node, same read path for old and new saves): `PostLoadInit` → `ImportFrom`; `FinalizeInit` re-imports as a fallback → `AuditRestored` (job-target audit + protected-output sweep). **The ledger must not read this node**, otherwise duplication | `Grep "sdsReclaim" SDS_GameComponent_Grid.cs`; `LedgerStructureTests` |
| `SDS_VanillaState` | `sdsMirrors` (`Reference`) | Loaded data may contain nulls; only destroys stale projections, never writes the ledger; then `NotifyStockChanged` | [Interfaces.en.md](Interfaces.en.md) 1.8; `MirrorContractTests` empty world |
| `SDS_VanillaState` | `depositFilter` (`Deep`) | `ThingFilter` callbacks are not persisted; after load, rebuild with `NotifyFilterChanged` and `CopyAllowancesFrom` | `Grep "CopyAllowancesFrom" SDS_VanillaState.cs` |
| `SDS_VanillaState` | `coreStoragePriority` (`Value`, default -1) | -1 falls back to mod settings; `SDS_Config.Clamp` before writing; `NotifyEndpointChanged` after changes | `Grep "coreStoragePriority"` |
| `SDS_VanillaState` | `sidebarUI` / `transportLoadScratch` | `Deep`; on load, default objects are supplied when empty | `Grep "sidebarUI\|transportLoadRequests"` |
| Legacy save migration | Unknown defs / missing fields | Keep unresolved entries, lose no data; one `Warn` then continue. The player can "clear" the stock panel's unresolved section after a second confirmation (permanent, irreversible; entry point `SDS_Core.ClearUnresolved`) | Code review + manual load verification |

Forbidden: `new SDS_Ledger()` inside `ExposeData`, `SDS_Core.Attach`, clearing the ledger, or reordering nodes.

## 6. The 20 Static-Cleanup Entries (`SDS_Vanilla.RegisterAll`)

| # | Cleanup entry | What is cleared |
|---|---|---|
| 1 | `SDS_MirrorService.Reset` | Mirror table, dirty flags, version, vault-anchor cache, access points, exposure cache, display-thing cache |
| 2 | `SDS_ReclaimRegistry.Reset` | Reclaim ledger entries (migrated into this module at C1) |
| 3 | `SDS_ProjectionService.Reset` | Projection owner / holder caches |
| 4 | `SDS_OutputUtility.ResetDisplayCaches` | Display-thing key tables and cached references (physical things are not destroyed) |
| 5 | `SDS_MirrorHaulDestination.Reset` | Per-map warehouse proxies |
| 6 | `SDS_Exposure.Reset` | Resource-bar refresh cache and reusable buffers |
| 7 | `SDS_DepositDispatchLedger.Reset` | In-transit / failure backoff (keyed by pawnID / thingID) |
| 8 | `SDS_Selection.Reset` | Accessibility count caches |
| 9 | `SDS_CaravanVirtual.Reset` | Caravan-formation display things and bucket bindings |
| 10 | `SDS_TransportVirtual.Reset` | Loading plans, same-tick snapshots, bucket bindings |
| 11 | `SDS_OfferBridge.Reset` | The dual-channel supply offer table (shared by preserved / virtual) |
| 12 | `SDS_PreservedUsage.Reset` | Preserved-usage caches |
| 13 | `SDS_TradeVirtual.Reset` | Trade display things and buckets |
| 14 | `SDS_ReadOnlyUI.Reset` | Read-only list count caches |
| 15 | `SDS_CellOnlyDestinationFold.Reset` | W63 cell-only destination registrations (job instance → port / self) |
| 16 | `SDS_CellOnlyWorkGiverPatches.ResetDiagnostics` | W63 rewrite / probe / yield diagnostic counters (not accumulated across saves) |
| 17 | `SDS_EndpointProvider.ResetHandleCaches` | Building / pawn endpoint handle caches (F1 P5) |
| 18 | `SDS_BillIngredientQuery.ResetScratch` | Reused collections of the ingredient-shortage query (P16) |
| 19 | `SDS_PreservedBillDispatch.ResetScratch` | Candidate / plan / dedup scratch sets of preserved resupply (P16) |
| 20 | `SDS_MirrorReachGate.Reset` | The per-Pawn memoization and searched-scope Pawns of the W68 bill-ingredient reachability gate |

Additionally, `SDS_SelfCheck.Register(new SDS_VanillaDiagnostics())` only registers a diagnostics provider and is not counted among the 20. Check: the `Grep "SDS_StaticState.Register"` count, `VanillaContractTests.Vanilla_RegisterAll_IsIdempotent`, startup logs.

## 7. Hosts and Failure Policy

- The 9 host implementation classes are all `internal sealed` with parameterless constructors; `SDS_Host.Install` may run before `SDS_GameComponent_Grid`, and must never produce an NRE.
- Host methods should avoid throwing upward wherever possible; implementations that are exception-dense or touch vanilla objects use `try/catch` + `SDS_Diag.ErrorOnce` + a safe return value. The current simple value-forwarding implementations (`SDS_MedicalCareAdapter.Allows`, `SDS_VanillaServices.Allows/Priority/TryPlace/TryGiveToPawn`) add no extra catch and rely on callees not throwing; new host methods must handle exceptions explicitly.
- Patch installation failure: `SDS_Diag.Warn` + continue; runtime patch exceptions: `ErrorOnce` + keep the vanilla result.
- `SDS_Diag.Fail` scope: data-consistency issues such as missing vault def / no free cell / creation failure, projection take or drop failure; normal refusals (no stock, unreachable, filter rejection, endpoint concurrently occupied) stay silent.
- Check: `VanillaContractTests.HostImplementations_ConstructWithoutGameState`, `MirrorContractTests.*_NullInputs_AreSafe`, code review of all `catch` blocks.

## 8. The Sole Implementation of the Medicine-Level Criterion (S17)

- The criterion lives only in `SDS_MedicalCareAdapter.Allows`: `WorkGiver_DoBill.GetMedicalCareCategory(billGiver).AllowsMedicine(def)`; non-medicine / non-Pawn billGivers are always allowed (vanilla standard = Best).
- The sole entry point is Contracts' `SDS_MedicalGate.Allows(billGiver, def)`: bill job assignment (the `IsUsableIngredient` patch, preserved / virtual ingredient filtering) and preserved medicine supply (the `HealthAIUtility.FindBestMedicine` fallback) all go through it; do not write any further `GetMedicalCareCategory` / `AllowsMedicine` / `playerSettings.medCare.AllowsMedicine`.
- The former "patient self-selected level" branch was removed: when `patient.playerSettings == null`, treat as the vanilla `GetMedicalCareCategory` Best instead of refusing as `NoMeds`.
- On the ingredient-resupply side, the medicine gate is read by Vanilla / Api via `SDS_MedicalGate.Allows(billGiver, def)` and injected into `SDS_Rules` as `extraAllows` (from P2 onward; previously Core); `SDS_BillSupplyPlanner` neither reads `SDS_Host.MedicalCare` nor duplicates the decision.
- `Patch_SDS_MedicalIngredientGate` continues to intercept only `Bill_Medical` + pawn patients; all other shapes pass through, preserving vanilla behavior.
- When no host is injected, allow (treat the feature as unavailable); never throw or block job assignment.
- Check: `grep "GetMedicalCareCategory\|AllowsMedicine"` should only hit `SDS_MedicalCareAdapter.cs` (comments excluded); `BillMedicalGateTests.VanillaMedicineHelper_DelegatesToHostPolicy`, `VanillaContractTests.MedicalCare_NonMedicineAndNonPawnBillGiver_Allow`.

## 9. S Series: Search Adapter Rules

> This section is the authoritative body for S4 / S9 / S10 / S12 (originally published in VanillaSupport.md §6; that file has been merged into [Interfaces.en.md](Interfaces.en.md) 4.6); R2 is in `SDS.Core/Rules.en.md` §12.26. The S-series "Basis" column of the top-level RuleIndex.en.md is verified against this section. The adapters' vanilla contact surface is in [Interfaces.en.md](Interfaces.en.md) 4.6.

| ID | Normative statement | Site | Verification |
|---|---|---|---|
| S4 | No search adapter may re-implement the distance formula; access-point translation goes through the sole implementation. | `Patch_SDS_ClosestGlobal`, `Patch_SDS_ClosestGlobalReachable`; the sole distance-translation implementation is in `SDS_AccessPoints.cs` | Code review |
| S9 | Region priority constrains only adapters that can control the phase and the candidate set (Prefix-type); `ClosestThingReachable` and `ClosestThing_Regionwise_ReachablePrioritized` are Postfix-type and cannot distinguish the Region / Global phases, so they uniformly pick between the Global-semantics candidate and the vanilla best (comparison key = `priorityGetter → effectiveDistance → tieBreaker`), and may replace a non-empty vanilla region result only when the mirror is strictly better; this is a recorded deviation. If strict region priority is ever needed, only new Prefix-type adapters are allowed; region BFS must not be replicated inside Postfixes. | `Patch_SDS_ClosestReachable`, `Patch_SDS_ClosestRegionwisePrioritized` (`SDS_Search.cs`) | Code review |
| S10 | EffectiveCell is kept separate for Source / Destination; the source's mirror / preserved side depends on root. | `Patch_SDS_ReachabilityMirror`, `Patch_SDS_MirrorTargetGoto` | Code review |
| S12 | Postfix-type adapters perform only the either/or comparison of "supplement candidates vs vanilla best"; they do not reorder region candidates or cross Region / Global; without a `priorityGetter` (`ClosestThingReachable`) it is a direct either/or comparison, and with a `priorityGetter` (`ClosestThing_Regionwise_ReachablePrioritized`) the comparison key = `priorityGetter → effectiveDistance → tieBreaker`. | `Patch_SDS_ClosestReachable`, `Patch_SDS_ClosestRegionwisePrioritized` (`SDS_Search.cs`) | Code review |

## 10. Rule Bodies (Authoritative)

> This section summarizes the rule bodies of R / W / E and S15 / S17 / S18. The top-level RuleIndex.en.md is verified against this section.

| ID | Normative statement summary | Sites in this module |
|---|---|---|
| R15 | Trade / gifting / launch read "physical stock − transaction reservations" and are not zeroed by category disabling | `SDS_Trade.cs`, `SDS_Availability.GetTradableCount` |
| R17 | When G is off, all read-side availability is zeroed; the ledger is retained | `SDS_Exposure.cs`, `SDS_EndpointProvider.IsLocalUsable` |
| S15 | Mirrors / vaults never enter NPC stealing targets or steal values | `SDS_Search.cs` |
| S17 | This mod's medicine candidates must pass the vanilla medicine-level criterion | `SDS_BillIngredientQuery.cs`, `SDS_PreservedBill.cs`, `SDS_VirtualBillFallback.cs` |
| S18 | When the setting is on, non-player factions must not take from Hyperdimensional Space stock: mirror candidate supplements, mirror reachability, job-target materialization, carrying, equipment / apparel / inventory acceptance, and endpoint withdrawal are all uniformly refused via `SDS_AccessRules.BlocksNonPlayer`; behavior is unchanged for player factions and when the setting is off | `SDS_AccessRules.cs`, `SDS_Search.cs`, `SDS_AccessPoints.cs`, `SDS_JobTargets.cs`, `SDS_Mirrors.cs`, `SDS_Transmission.cs`, `SDS_EndpointHandle.cs` |
| W2 | Projection owner takes / materialization go through the unified take | `SDS_ProjectionOwnerBridge.cs`, `SDS_Mirrors.cs` |
| W19 | Mirrors without `Unmark` refuse `DeSpawn`; map unload temporarily allows (W18 merged in). External destruction of a mirror = external consumption: deduct from the ledger per that mirror's current `stackCount` (debit against the current amount when short, pass at 0, never rewrite reservations), then converge Jobs referencing it, `Unmark`, remove it from the mirror table, request a sync, and allow the destruction; the whole flow is a single close-out transaction: within the transaction a repeated `Destroy` of the same mirror is intercepted directly, other mirrors only settle the ledger without ending the Job; loading, map unload, non-`Playing`, not spawned, `stackCount ≤ 0`, and non-destroyable defs still pass without debit; internal cleanup must `Unmark` first; if `Destroy` did not take effect or threw, roll back the debit (including average HP / rot) and re-register the mirror | `SDS_MirrorConsume`, `Patch_SDS_MirrorDestroyConsume*` |
| W20 | Mirrors do not participate in merge semantics; absorption takes first | `SDS_MirrorAbsorb`, `Patch_SDS_MirrorNotMergeable` |
| W23 / W24 | Trade deals are validated per row; preserved true bodies are picked only from the same group bucket | `SDS_Trade.cs`, `SDS_PreservedBuckets` |
| W25 | Caravan-formation shortfall and loading shortfall are two different measures: formation (departure validation) = `CountToTransfer − physical amount in the row not held by any holder` (display things excluded); loading (job assignment) = `CountToTransfer − the amount already claimed by vanilla in-flight jobs for that container` (the `initialCount` of `HaulToTransporter` / `HaulToPortal`, excluding this mod's pending assignments). The two must not be swapped: loading is not reduced by map physical amounts, because vanilla hands over to Hyperdimensional Space only when no loadable physical thing can be found; at the formation stage there are no vanilla in-flight jobs for that container, so the second term is 0. Validation handles only rows of "items + rows carrying this mod's display things"; pawn rows and purely vanilla rows go to the vanilla `CheckForErrors` (W28 merged in) | `SDS_CaravanTransport.cs` (formation); `SDS_TransportVirtual.cs` (loading) |
| W26 | Old saves stay readable; no data loss outranks format stability | `SDS_VanillaState.cs` |
| W27 | Rollback uses the channel-specific fallback | This module only calls `SDS_Rules.ReturnThing` / `SDS_TakeService.ReturnToGridOrDrop` |
| W30 | When mirrors are job / carry / split targets, taking the true body happens at consume seams (W58 / W59) or take primitives, never during `StartJob` assignment materialization (W5 merged in). Mirror targets of direct-consume jobs are not materialized during job assignment; the default delivery form = Hand. The sole exception: escape-hatch jobs explicitly registered as `SpawnedTarget` (currently only `BottleFeedBaby`) materialize at the endpoint per the shortfall `WillIngestStackCountOf` without clamping the carry amount; inside the escape hatch, `job.count ≤ 0` counts as 1; count shortfalls for unregistered jobs are handled by W58 and must not fall back to 1; explicit `count = 1` is the caller's decision | `SDS_JobTargets.cs` |
| W31 / W32 | Installable minified output is fixed at 1; the install blueprint is unique | `SDS_UI.cs`, `SDS_PreservedUsage.cs` |
| W34 | Forced virtualization of weapons / apparel is a one-time migration, never silent conversion | `SDS_Rules.ConvertPreservedGearToVirtual` (called directly by Bootstrap); Vanilla's `SDS_GameComponent_Grid` shell no longer serves as the module-surface entry |
| W35 | `IsStudiable` is always preserved and precedes the default virtual decision | This module only consumes via `SDS_Rules.TryGetStockKey` / display-thing keys |
| W36 | Mirrors are never registered in the studiable cache | `Patch_SDS_MirrorNotStudiable` |
| W37 | Vault drop-cell rule: cell selection has exactly one rule — take the smallest-`thingIDNumber` available core interaction cell first; only when none is available, perform one clearing pass on the smallest-`thingIDNumber` core interaction cell that is blocked only by a storage zone (sole implementation `TryClearStorageZoneAt`: clears only the Zone and its slot groups, never real things / buildings / terrain, at most one cell), then re-judge with the same criterion, and if still unavailable keep the original cell and log the reason via `SDS_VaultCellBlockReason` (given by the out parameter of `ResolveVaultCell`); creation (first save entry / entering a map) = core interaction cell → location of a chip-carrying colonist (the anchor does not participate in drop-cell selection); self-heal (every 600 ticks / map, sweeping only **player-viewable** maps (W69); does not require the map to already have mirrors) **only moves toward core interaction cells**, and when no vault exists rebuilds it via `TryPrepareMirrorCell` and schedules one full sync; keeps still when the map has no core, the core cell is unavailable, or the vault is already on a core interaction cell, and does not follow the chip-carrying Pawn (having an anchor does not count). Only idle cells are accepted, ties broken by the smallest `thingIDNumber`, no radial / whole-map fallback; the destruction mechanism is unchanged | `SDS_Buildings.cs` (`ResolveVaultCell` / `TryClearStorageZoneAt` / `EnforceAccessInvariant`), `SDS_Mirrors.cs` (`EnforceVaultAccessInvariant`), `SDS_GameComponent_Grid.cs` (`SweepVaultAccessInvariants`) |
| W38 | Loading rows take true bodies only from the vanilla group bucket that the row's display thing belongs to; autoload rows without a registered bucket resolve their own single bucket via "display thing + `TransferAsOne(PodsOrCaravanPacking)`" and must not aggregate multiple buckets by key; `HasJob` and `JobOn` share the same "plannable units > 0 and key availability > 0 and pickup point resolvable" test; an unservable row is skipped, and that must not be used to green-light the whole transport pod | `SDS_TransportVirtual.cs` (`TrySelectLoadRow` / `ResolveRowBucket`), `Patch_TransportLoad.cs` (`HasJobOnTransporter` / `JobOnTransporter`) |
| W40 | Load-deposit posting locates the row by "true body → vanilla loading row" identity: first the registered bucket of the display thing containing that true body, then the sealed category key equal to the true body's key; on a hit the true body is placed back into that row's `things`, while count deduction / row removal / completion messages remain the vanilla's job; transport pods / map portals / shuttles share the same identity rule and must not rely on a `TransferAsOne` same-def fallback | `SDS_TransportVirtual.cs` (`NormalizeDepositedThing`), `Patch_TransportLoad.cs` (`SubtractFromToLoadList` prefix) |
| W42 | Loading job assignment must use the same-tick decision snapshot: `HasJob` produces and registers the selection result, `JobOn` only consumes that snapshot; mutable runtime state (including `FindThingToLoad`) must not be re-evaluated in `JobOn` | `SDS_TransportVirtual.cs` (`RememberSelection` / `TryTakeSelection`), `Patch_TransportLoad.cs` |
| W43 | A loading plan counts as occupied only when "created this tick" or "still some pawn's current job (including the pending queue)"; otherwise it is reclaimed at row selection; **pickup endpoints (buildings / chip-carrying Pawns / the self port) do not participate in exclusive reservations**; the `TryMakePreToilReservations` of the loading leg and the preserved-manifest leg only does job-switch drops and workbench / interaction-cell reservations (the latter same scope as vanilla `DoBill`: the workbench and interaction cell are production resources, not pickup entries); **cargo mutual exclusion is carried solely by ledger reservations** (W11 / W22), and a second lock on the endpoint physical object is forbidden; if a failure branch is ever reintroduced at that stage, the plan must likewise be released explicitly in the same tick and wired into failure backoff; during the `JobOnThing` probe of the destination-cell guard no plan may be registered (the `IsProbing` gate) | `SDS_TransportVirtual.cs` (`BuildPendingBusy` / `MakeLoadJob`), `JobDriver_SDS_CaravanJob.cs` (`TryMakePreToilReservations`), `SDS_PreservedBill.cs` (`TryMakePreToilReservations`), `Patch_VanillaSeams.cs` (`SDS_CellOnlyWorkGiverPatches.IsProbing`) |
| W44 | The loading dialog refresh clears only display-thing identity registrations; it must not wipe other containers' job-assignment plans / same-tick snapshots / preserved bucket bindings; global cleanup may be triggered only by `SDS_StaticState.ResetAll` | `SDS_TransportVirtual.cs` (`ResetForDialog` / `Reset`) |
| W45 | Preserved bucket identity is decided by "any overlapping true body inside the bucket means same bucket"; dialog-injection dedup, reopen-and-reuse during loading, and cross-container display-thing isolation all share this decision; the bucket's first element must never stand in for bucket identity | `SDS_Trade.cs` (`SDS_PreservedBuckets.SameBucket`), `SDS_TransportVirtual.cs` (`ResolveBucketDisplay`), `SDS_CaravanTransport.cs` (`TryScanRowIdentities`) |
| W46 | The loading pick-amount measure is uniformly "availability after reservations" (`SDS_Availability`: Total − Reserved, zeroed when disabled); the row-selection threshold / per-trip clamp / dialog injection / shuttle autoload share one entry point and must not compute physical stock separately; per-trip clamp = `min(owed amount, carry cap MaxStackSpaceEver) ∩ availability (sole implementation W56)`: the carry part's sole implementation is `ClampCarry` (shared by `ClampLoadTake` and the driver), availability goes only through `SDS_Availability`, and the same formula must not be inlined | `SDS_TransportVirtual.cs` (`ClampCarry` / `ClampLoadTake` / `LoadAvailable`), `JobDriver_SDS_CaravanJob.cs` |
| W47 | After a mid-loading save load, job-assignment identity takes the reservation ledger as the sole authority: before materializing, the driver must rebuild the preserved plan from the one vanilla group bucket in the container that owns the `job.loadID` reservation key; runtime plans / pending keys do not survive saves, must not degrade to grabbing any thing of the def, and must not aggregate multiple buckets by key. When one key maps to several distinct buckets, no bucket can be found, or the bucket's plannable units fall short, the result must fail-closed (stock and reservations untouched) | `JobDriver_SDS_CaravanJob.cs`, `SDS_TransportVirtual.cs` |
| W48 | Loading-row restore treats caravan hauls / transport pods / map portals identically: a row's owed amount is `CountToTransfer − unloaded physical amount`; display-thing references do not survive saves, so rebuild by identity + owed amount, binding to the group bucket with the same key that is not occupied by another row within the same container; never take the first bucket by key, and never let multiple rows share one display thing; containers whose loads drop purely-hyperdimensional rows on load must locate by category or rebuild rows by owed amount, never force-fit by row number (W39 merged in) | `SDS_TransportVirtual.cs` (`TryGetRestorableRowKey` / `TryGetRestoreDisplay` / `BuildRestoreBuckets`), `SDS_VanillaState.cs` (`CollectTransportLoadRows` / `TryRestoreTransportLoadRows`), `SDS_CaravanTransport.cs` (formation row identity) |
| W49 | In-transit materialization marks are valid only during delivery; return / drop / failure fallbacks must revoke them | `SDS_Implants.cs` (revoked uniformly via Core), `SDS_Use.cs` |
| W50 | Third-party self-built lists go only through the sole injection implementation | `SDS_CompatHosts.cs`, `SDS_TransportVirtual` |
| W52 | When "allow priority outflow" is on and "highest priority" is off, mirrors enter the vanilla hauling candidates; outflow happens only when there is a strictly higher-priority storage destination that admits entry **and the mirror's cell is an access cell of some in-place endpoint on the map**, the ledger spends only total − reserved, and destination cells / containers and mirror job reservations follow vanilla; no outflow when the setting is off, "highest priority" is on, or the vault's cell is not an access cell (with only Pawn endpoints, the pickup point drifts with the pawn); outflow precondition = the vault cell is currently an access cell of some in-place endpoint on the map (W37 does not guarantee this holds forever; if it fails, no candidacy), and `IsFreeCell` treats only edifice buildings as cell-occupying (standable non-edifice buildings such as pipes do not occupy cells); this row is a map-level precondition (in place = Operational and the access cell can serve as a mirror drop cell), and per-Pawn usability is judged by W70 | `Patch_Mirrors.cs`, `SDS_Mirrors.cs` |
| W53 | Mirrors represent the ledger itself, not re-depositable physical things: `SDS_EndpointUtility.IsDepositable` is the sole criterion for "depositable physical thing"; endpoint acceptance (`IHaulDestination.Accepts`), deposit competition, and manual deposits uniformly refuse mirrors; a mirror's storage facts come solely from the per-map warehouse proxy (`CurrentHaulDestinationOf` returns the proxy, `CurrentStoragePriorityOf` reads the save-level priority, `IsInAnyStorage` / `IsInValidStorage` are true); this is what grounds W52's "outflow only to strictly higher priority" | `SDS_EndpointUtility.cs`, `SDS_Destinations.cs`, `SDS_MirrorBehavior.cs` |
| W54 | A mirror's true-body location (the hidden vault) is never a pickup point: mirror pathing, carrying, and deposit executors must never move by true-body coordinates under any circumstances, and true-body coordinates must likewise not participate in vanilla activity-area / forbiddance judgments (endpoint usability see W70); **a job targeting a mirror must not end with `Incompletable`** (it would re-dispatch in the same tick; uniformly re-judged as `ErroredPather` with the vanilla `Wait 250` cooldown); with no available endpoint, end the job with the vanilla "pathing failure" semantics (`JobCondition.ErroredPather`, re-dispatched by vanilla to a `Wait 250` cooldown, no same-tick re-dispatch; fail-closed); pickups outside port range are always refused; mirrors must not enter a pawn's own owner (inventory / equipment / apparel) via `ThingOwner`; third-party hauling (including PUAH) candidates and assignments always exclude mirrors; mirror references in unload lists map back to inventory true bodies by category key | `SDS_JobTargets.cs`, `SDS_Mirrors.cs`, `SDS_Destinations.cs`, `SDS_Transmission.cs`, `SDS_ModCompat_PUAH.cs` |
| W55 | When the "highest priority" setting is on, Hyperdimensional Space counts as top-priority storage in every hauling decision for depositable physical things: `ListerHaulables.ShouldBeHaulable` returns true for things that are "spawned, not mirrors, not forbidden, without an in-transit product mark, depositable, and with an available endpoint on this map"; `SDS_DepositService`'s deposit competition also ignores the "already in best storage" refusal; `SDS_DestinationResolver.TryDecideCore`'s deposit decision no longer compares priority against vanilla destinations and adopts the hyperdimensional endpoint directly. Functional destinations and owner-type container contents are outside coverage; mirrors are still handled per W52/W53/W54, and with the setting off there is zero behavior change | `Patch_Mirrors.cs`, `SDS_Destinations.cs` |
| W57 | All player-initiated manual deposit entry points (right-click menu, deposit-to-inventory, forced assignment from third-party player UIs) must share the single manual decision `SDS_DepositService.TryResolveManualDeposit`: manual = forced, permitted through the in-transit materialization mark gate (`SDS_EndpointUtility.AcceptsForManual`); auto hauling / return / delivery paths only allow `AcceptsForAuto`; new manual entry points must not write their own decision | `SDS_Destinations.cs`, `SDS_EndpointUtility.cs` |
| W58 | The sole shortfall-repair point = `Toils_Haul.ErrorCheckForCarry`: with mirror-only + `job.count ≤ 0`, restore from that job's `Reservation.StackCount` for the mirror (-1 = whole stack); without a reservation keep 1; read-only, no ledger writes, no reservations; after restoration, vanilla clamping and W56 still close out the amount | `SDS_HaulCountIntent.cs` |
| W59 | The sole consume-point materialization implementation = the pre-`Notify_Starting` hook of direct-consume drivers: Wear / Equip / UseItem take 1; Ingest for non-tool users takes `max(1, job.count)`; drop point = the nearest reachable endpoint access point; with no endpoint / on failure, do not take over and hand back to the vanilla failure conditions | `SDS_MirrorConsumeSeams.cs` |
| W60 | Mirror job-target remapping and invalidation closure (shared by save / load / runtime removal): persisted as "job loadID + slot + category key"; after a mirror rebuild, swap in the new mirror; replacing an invalid mirror under the same key first builds the new mirror, re-points by exact reference, then removes the old mirror (if building / placement / swap fails, fall back to closing the old target and removing it); process only slots still pointing at the old mirror (already `Destroyed` after load cleanup) or invalidated to null; when the job has advanced (the slot already holds a live thing such as a true body), skip, do not overwrite, do not end; on key invalidation, the current job's core slot ends the job first, queue slots only remove that entry, and queued jobs discard the target after dequeuing (countQueue removed in sync); never write `LocalTargetInfo.Invalid` under any circumstances; saves without the node are treated as empty | `SDS_VanillaState.cs` |
| W61 | Mirror reservations are non-exclusive: `CanReserve` always admits mirrors (ignoring `maxPawns` / other reservations) and vanilla `Reserve` registers accordingly; `CanReserveStack` returns the mirror stack amount; **when G is off, both refuse / return 0** (prevents job loops); exclusivity is guaranteed by ledger transactions; the non-mirror path has zero changes | `SDS_MirrorReservations.cs` |
| W62 | For any deposit-into / withdraw-from Hyperdimensional Space decision where the actor is an available port satisfying the endpoint condition for that direction (deposit = can accept the real thing, withdraw = can supply that key), the delivery point / pickup point must fold to the actor itself; a deposit is posted immediately through the sole deposit entry once the thing is in hand, and a withdraw does no pathing, no endpoint-invalidation judgment, no endpoint reservation — it materializes directly; folding is judged at the moment of resolution, and when the actor is not an endpoint the regular endpoint decision with walking always applies; folding itself does not change endpoint ordering or priority comparison; explicitly designated endpoints, non-Pawn actors, and internal return are exempt | `SDS_SelfDepositFold.cs`, `SDS_Destinations.cs`, `SDS_TransportVirtual.cs` |
| W63 | When a cell-only job's best destination is a hyperdimensional building endpoint and the actor's own port is unavailable, the destination must be rewritten to that endpoint's `AccessCellOf` (basic standing standard; falls back to the building cell when not standable, walkability not guaranteed) and posted through the sole cell-placement entry; when the site is unreachable, unresolvable, or posting fails, yield or drop per vanilla "no free storage space"; the best-destination baseline = `StoragePriority.Unstored` (same standard as the cell-only WorkGiver) | `SDS_CellOnlyDestinationFold.cs`, `Patch_VanillaSeams.cs` |
| W64 | The reservation phase of the self-built `SDS_DepositToGrid` only reserves and never prunes: `targetQueueA` / `countQueue` / `targetA` are fixed at dispatch time, and `TryMakePreToilReservations` must not alter the queue; invalid / stolen targets are skipped by `StartNextPickup` with a failure cooldown; a single-target reservation failure must not make a non-queued Job fail to start (the vanilla `TryMakePreToilReservations returned false` warning must not be triggered); endpoint invalidation is ended by the first Toil as incompletable | `SDS_Destinations.cs` (`JobDriver_SDS_DepositToGrid`) |
| W67 | Mirrors may leave vanilla lists only through the list-level valve: ① trading (local traders / orbital / remote settlements and caravans / gifting) strips mirrors after `TradeDeal.Reset` and before display-thing injection; ② comms beacon / orbital launching strips at the return of `TradeUtility.AllLaunchableThingsForTrade`; ③ caravan formation strips at the return of `CaravanFormingUtility.AllReachableColonyItems`; ④ transport pod / map portal loading reuses the same list as ③ (`TransporterUtility.AllSendableItems`) and sets no additional hook point. The four scenarios share `SDS_MirrorValve`'s sole criterion and sole stripping implementation; the criterion looks only at the identity registered in `SDS_MirrorRegistry.IsMirror` (including physical-class mirrors from the custom `thingClass` fallback), and must not judge by the `ISDS_ProxyThing` type, the `PlayerSellableNow` predicate, or proxy instance fields; after the trade strip, only rows where "a mirror was actually removed and both sides are empty" are deleted | `SDS_MirrorBehavior.cs` (`SDS_MirrorValve`), `SDS_Trade.cs` (`Inject`) |
| W68 | Mirror bill-ingredient candidates must follow the same criterion as W54 take: the two ingredient intake entries of `WorkGiver_DoBill` (recipe ingredients covered by `TryFindBestBillIngredients`, fixed ingredients covered by `TryFindBestFixedIngredients`) must not select a mirror when the Pawn has no usable access point (W70: cell legal ∧ physically reachable; `SDS_AccessPointResolver.TryGetNearestReachable` fails, including the self port); when rejected, treat it as vanilla missing ingredients / unreachable — no Job is created and nothing is logged; non-mirrors, Hyperdimensional Space unavailable (already rejected by W61), and chip-carrying Pawns (self port distance 0) behave unchanged; sole implementation = `SDS_MirrorReachGate`, with the criterion memoized per Pawn per tick | `SDS_MirrorReachGate.cs` (`SDS_MirrorReachGate`, `Patch_SDS_BillIngredientReachScope`, `Patch_SDS_MirrorIngredientReachGate`, `Patch_SDS_FixedIngredientReachGate`) |
| W69 | Player-viewable maps = maps corresponding to a `MapParent` that exists on the world map, can currently be selected by the player (`WorldObject.SelectableNow`), and still holds a map, plus the map the player is currently viewing; pocket maps that cannot be re-entered from the world map do not count. Except for mirror removal / evacuation, every mechanism of this Mod that maintains, counts, or diagnoses per map processes only player-viewable maps | `SDS_Exposure.cs` (`IsPlayerViewable` / `MapExposesGrid`), `SDS_GameComponent_Grid.cs` (`SweepVaultAccessInvariants`), `SDS_VanillaDiagnostics.cs` (load-time reporting / per-map self-check) |
| W70 | Endpoint usability = the endpoint's access cell is not judged forbidden by vanilla for that Pawn (`IntVec3.IsForbidden(pawn)`, activity areas / caravan distance included) and is physically reachable from that Pawn (W54); all vanilla position-class judgments about mirrors / the vault (the thing overload and the cell overload of `ForbidUtility.IsForbidden`, etc.) answer only by "whether that Pawn has a usable endpoint", never by the true-body cell (hidden vault); the cell overload takes over only when the target of that Pawn's current Job is the mirror on that cell, and resolution internals never re-enter the projection; the takeover applies only where vanilla would judge forbidden by position (pawns that don't care about forbiddance / manual forbid flags by the player or host / the pawn's own held things are always handed back to vanilla, so a port must not be more restricted than an ordinary container at the same spot); if any usable endpoint exists it is usable, and when all are unusable the vanilla forbidden / unreachable fail-closed applies; the self port does not participate in position legality (W62), and non-mirror paths have zero change; activity-area changes take effect within at most 60 ticks (access-point cache TTL) | `SDS_AccessPoints.cs` (`IsUsable` / `IsCellLegal` / `CanUse` / `TryForbidByEndpoint`), `SDS_EndpointHandle.cs` (`CanReach` forwarding), `SDS_Search.cs` (`Patch_SDS_ForbidMirrorByEndpoint`) |
| E1 / E2 | Static caches are registry-managed; dev-time assertions log Error only | `SDS_Vanilla.RegisterAll`, `SDS_Diag` |

> R1 (reads are read-only, including the sole trade-registry write point) is authoritative in `SDS.Rules/Rules.en.md` §12.17; R2–R14 are authoritative in `SDS.Core/Rules.en.md` §12.26; this section does not repeat them.

### 10.1 Formation / Loading Chain Index (W25–W48)

> This table is phase navigation only and defines no rules; the normative statements are in the table above and RuleIndex.en.md. Ordered by execution phase.

| Phase | Rule | One-line responsibility |
|---|---|---|
| Shortfall and scope | W25 (incl. W28) | formation / loading shortfall + only item rows carrying display things are handled |
| Bucket identity | W45 | any overlapping true body inside the bucket means same bucket |
| Row selection | W38 | take true bodies only from the vanilla group bucket the row's display thing belongs to |
| Load-deposit posting | W40 | locate by "true body → vanilla loading row" identity, without the same-def fallback |
| Dispatch snapshot | W42 | HasJob produces and JobOn consumes the same-tick snapshot |
| Plan occupancy | W43 | only this tick / current job counts as occupied; endpoints not reserved (mutual exclusion lives only in the ledger); no registration while probing |
| Refresh scope | W44 | the dialog refresh clears only display-thing identity, not other containers' plans |
| Per-trip amount | W46 | availability after reservations + carry-cap clamp (sole clamp implementation W56) |
| Post-load dispatch | W47 | rebuild the plan from the unique bucket per the loadID reservation key, fail-closed |
| Post-load row restore | W48 (incl. W39) | owed amount + same-container bucket exclusivity + display things created per row |

### 10.2 Mirror Visibility / Storage Priority Family Index

> This table is scenario navigation only and defines no rules; W53 is the factual foundation, W52 / W55 are consumers under different settings, and they must not be merged into one.

| Scenario | Rule | Responsibility |
|---|---|---|
| Stealing targets / steal value | S15 | mirrors / vaults never enter NPC stealing |
| Studiable cache | W36 | proxy mirrors are not registered |
| Storage facts / non-depositable | W53 | mirrors represent the ledger, not depositable physical things |
| Priority outflow | W52 | outflow only to strictly higher priority |
| Highest-priority mode | W55 | all depositable physical things count as top-priority storage |
| List valve | W67 | trading / launching / formation / loading strip uniformly |
| True-body location / owner isolation | W54 | the true body is not a pickup point and never enters a pawn's owner |
| External destruction debit | W19 | external `Destroy` debits the whole stack |

## 11. Mirror Visibility Conclusions (Authoritative)

> This section is the authoritative definition of the mirror visibility rules. Distances, ordering, and filter boundaries for search and reachability are authoritative in §9 and §12.6 of this document and are not repeated here.

### 6.1 Counting / Accessibility Measures

**Measure distinction**: the APIs in this table ask "do we own it / how many in total" and use physical totals (no reservation deduction); `SDS_Availability` (Total − Reserved) asks "how many can be taken now". The two measures must not replace each other.

| Vanilla API | Virtual mirror | Preserved true body | This mod's handling |
|---|---|---|---|
| `ResourceCounter.UpdateResourceCounts` / `GetCount` | 1 per category (`stackCount` holds the ledger amount) | Only `CountAsResource` adds extra | Vault group + `MirrorExposure` correction ([Interfaces.en.md](Interfaces.en.md) 4.3) |
| `WealthWatcher.CalculateWealthItems` | By default kept only on canonical maps; with `excludeGridFromWealth`, every map subtracts mirrors | Adds 1 only on canonical maps | Canonical maps `+PreservedWealth`; non-canonical endpoint maps `−MirrorWealthOn`; result clamped to 0 ([Interfaces.en.md](Interfaces.en.md) 4.4) |
| `RecipeWorkerCounter.CountProducts` | The resource branch relies on `ResourceCounter`; non-resource 1 mirror = 1 item | Per true-body properties | `UsesResourceCounter` skipped; `CountGridProducts` adds N−1 / full amount |
| `CountValidThings(List<Thing>)` / `(ThingOwner)` | 1 per mirror; vault direct contents empty | True bodies item by item | Delta patch |
| `Alert_NeedWarmClothes.FreeWarmClothesSetsCount` | 1 per mirror (adds N−1) | True bodies item by item | With mirrors adds `entry.count − 1`, without mirrors adds `entry.count` |
| `PlayerItemAccessibilityUtility.Accessible` / `PossiblyAccessible` / `PlayerCanMake` | Mirrors visible | Derived from true bodies | Patches add ledger + preserved: `Patch_SDS_PossiblyAccessible` (owned amount + derived amount × `entry.count`), `Patch_SDS_PlayerCanMake` |
| `PlayerItemAccessibilityUtility.PlayerOrQuestRewardHas(def,count)` / `(filter)` | Mirrors (1 per category) | Supplemented by `LedgerTotalForDef` / `HasPreservedMatching` | Patch recomputes wholesale / supplements preserved matching |
| `RecipeDef.PotentiallyMissingIngredients` | — | — | Per-slot precise filtering (`Patch_VanillaSeams.cs`) |
| `Bill_Production.GetRepeatInfo` / `ShouldDoNow` / `CanUnpause` | Same as `CountProducts` | Same | Covered indirectly |

### 6.2 AI / Room / Building Perspectives (Side Effects)

| Vanilla API | Impact | This mod's handling |
|---|---|---|
| `Room.ContainedAndAdjacentThings` / `GetStat` / `ContainsThing` / `ContainedThings` / `ThingCount` | Mirrors affect room beauty / cleanliness / space / roles | `Patch_SDS_RoomIgnoresHiddenGrid` + the three filter patches `RoomContainsThing` / `RoomContainedThings` / `RoomThingCount` |
| `ListerBuildings` / `ListerArtificialBuildingsForMeditation` / `ListerBuldingOfDefInProximity` | Vaults are real buildings and may enter building stats / meditation / proximity queries | **No actual impact, no patch**: vaults have `MarketValue=0` / `Beauty=0`, no comps, no `buildingTags` |
| `TantrumMentalStateUtility` | Tantrum pawns may treat mirrors as smash targets | `CanSmash` returns false for mirrors / vaults |
| `JobGiver_FireStartingSpree` | May try to ignite mirrors | `TryFindRandomIgniteTarget` filters out mirrors / vaults |
| `PawnObserver` | Observation / horrifying thoughts may lock onto mirrors / vaults | `Patch_SDS_ObserverIgnoresHiddenGrid` filters `PossibleToObserve` |
| `StealAIUtility` / `Trigger_HighValueThingsAround` | A mirror's `stackCount` represents a whole category → falsely triggers "raid turns to stealing" | S15: the stealing group gets no mirror candidates; `GetValue` reads 0 for mirrors / vaults |
| `Find.StudyManager.UpdateStudiableCache` | Hidden vault proxies treated as study subjects | W36: `Patch_SDS_MirrorNotStudiable` never registers mirrors |
| `RoomRequirement_ForbiddenBuildings` | Vaults may affect room requirements | **No actual impact**: the vault def has no `buildingTags` |

### 6.3 Per-API "Visibility Count" Conclusions

| Measure | Virtual stock | Preserved stock |
|---|---|---|
| `ListerThings` (def / group) | 1 per category (`stackCount` holds the ledger amount) | 0 |
| `ListerThings.HaulableEver` region scan | 1 per category (vault region) | 0 |
| `Region.ListerThings` / `ThingGrid` | 1 per category (vault region / vault cell) | 0 |
| `Map.GetChildHolders` → map-level enumeration | 0 (endpoints / vaults detached; counted 1 via `spawnedThings`) | 0 |
| `Map.spawnedThings` / `GetAllThingsRecursively(map)` | 1 per category | 0 |
| `ThingOwnerUtility.GetAllThingsRecursively(vault/endpoint/pawn)` | 1 per category (projections) | 0 |
| `SlotGroup.HeldThings` | 1 per category (vault group) | 0 |
| `AllHaulSourcesListForReading` direct contents | 0 (vault direct contents empty) | 0 |
| `WealthWatcher` / `ResourceCounter` | 1 per category (patch-corrected) | Added only on canonical maps / extra via `CountAsResource` |
| `RecipeWorkerCounter` | Slow path 1 per category + delta patch | Supplemented per true body |
| Trade / caravan formation / loading lists | 0 (mirrors filtered out) | Display things, one row each |
| `Find.StudyManager` studiable cache | 0 (W36) | 0 (true bodies never spawn) |
| Display things | 0 (three base measures; no spawn / holder) | 0 (exist only in list UIs) |

**Preserved consume-bridge exception (Plan A)**: physical things materialized by `SDS_OfferBridge` are ordinary spawned things for the offer's lifetime and count as 1; after the timeout return to stock they count as 0 again. They were already debited from the corresponding channel at materialization, so they are not a second copy of stock.

## 12. Supplementary Measures (Still in Force, No Standalone Rule IDs)

> This section records criteria and facts only and introduces no new rule IDs; on conflict with §1–§11, the earlier text of this document prevails.

### 12.1 Category Disabling and Capacity

- Disabled ≠ deleted: disabled categories still count toward capacity / wealth / tradable amounts; R15 only zeroes the read side — the ledger and physical stock do not vanish with it.
- New categories are usable by default; the disabling granularity is the category key (not the def, not the individual item).
- `ThingDef.EverHaulable` only decides default checkmarks in the deposit filter: corpses / minified things default unchecked; gene carriers such as gene packs / xenogerms default checked. Never treat it as a "depositable" decision.
- Disabled categories build no mirrors and join no search enumeration; the search side needs a second filter to cover the 30-tick sync window.

### 12.2 Mirror Building and Sync

- Mirror-building conditions: non-preserved + resolved + count > 0; never filter legacy-save virtual entries by "rebuildable"; unresolved entries build no mirrors and join no enumeration.
- Generation order: set the mirror stack amount via `Math.Min(count, stackLimit)` first, then spawn; after a successful spawn, if the stack amount differs from the ledger amount, immediately write the full amount back into the mirror's `stackCount` and mark dirty (the ledger is not written by this path); on load, `CollectMirrors` clamps mirrors above `stackLimit` back to the cap. Count increments trigger sync; structural changes trigger full rebuilds; with no dirty flags it returns in O(1).
- Sync period 30 ticks; when G goes off, withdraw all mirrors; when L goes off for this map, withdraw that map's mirrors and enter the W37 grace period; when a map leaves `Find.Maps`, clear its table.
- Post-load mirror cleanup must run in `SDS_GameComponent_Grid.FinalizeInit` (after maps spawn); never `Destroy` early in `SDS_VanillaState.ExposeData/PostLoadInit`, or it triggers `Spawning destroyed thing` and zero-stack errors.
- G / L criteria: G = the world contains a player-faction, spawned, undestroyed core building; if power consumption > 0 it must also be powered, consumption = 0 counts as usable. L = G plus this map having an available core or an available chip pawn. This map's "available core" shares the same structure facts as chip A (`SDS_Rules.MapHasOperationalCore`); core power / damage changes are advanced by the 10-tick poll, with a lag of at most 10 ticks.
- Accessibility and fog follow vanilla exactly; this mod only supplies the "total-amount delta" and never derives reachable ranges itself.
- `ThingsInGroup(HaulableEver)` includes mirrors while `ListerHaulables` excludes them — two independent registries; do not mix them.
- Pocket maps (where the player is located, and the map the player is on) also participate in mirrors / exposure.
- Preserved invisible-group bridges: corpses (resurrecting mechanoids needs map corpses), minified things, Apparel / Medicine / Weapon / Food have bridges; Art / Book have none — no bridge means vanilla cannot see them; never assume visibility.
- W53 warehouse-proxy measure: a mirror's storage facts come solely from the per-map `SDS_MirrorHaulDestination` — `Patch_SDS_MirrorHaulDestination` makes `CurrentHaulDestinationOf(mirror)` return the proxy (`Accepts` always true), so `IsInAnyStorage` / `IsInValidStorage` are true and `CurrentStoragePriorityOf` reads the save-level priority; this is what grounds W52's "outflow only to strictly higher priority". The vault's own `StorageSettings` do not participate in that decision; never write another "vault filter / priority". `HaulDestinationEnabled=false` keeps vaults out of hauling destinations.
- W53 mirrors are not depositable: mirrors represent the ledger itself, not new goods to re-deposit. `SDS_EndpointUtility.IsDepositable` is the sole criterion; endpoint acceptance (`IHaulDestination.Accepts`), deposit competition (`SDS_DepositService`), and manual deposits uniformly refuse mirrors, and no entry point may write its own mirror check; otherwise outflow jobs would be rewritten into deposit jobs and endpoints would become outflow destinations.
- W55 highest priority: when `SDS_Config.IgnorePriorityMode` is on, `Patch_SDS_MirrorNotHaulable` puts things that are "spawned, not mirrors, not forbidden, without an in-transit product mark, depositable, and with an available endpoint on this map" back into hauling candidates; `SDS_DepositService.AutoOnlyGates` also ignores `IsInValidBestStorage` refusals; `SDS_DestinationResolver.TryDecideCore`'s deposit decision skips the priority comparison against vanilla destinations and adopts the hyperdimensional endpoint directly (then folds to self per W62). Owner-type container contents (caskets / hoppers / transporter interiors) and functional destinations are outside coverage; with the setting off there is zero behavior change.

### 12.3 Structure Departure and Single-Cell Self-Healing

- Structure-departure evacuation: zero ledger writes, no physical products, repeatable; local buffering prevents re-entry; counts inside the window fall back to the ledger; it and single-cell self-healing do not replace each other.
- W19's allow branches (not counted as "external destruction"): def not destroyable, not spawned, `stackCount <= 0` (the latter two `Unmark` first, then allow), `AllowDeSpawn` (map unload), not `Playing` (loading); all other in-play external `Destroy` is debited per the mirror's current `stackCount` (whole stack) and allowed, with failure rollback (including average HP / rot) and re-registration. The debit = the whole stack the caller sees; "debit only a few" must be expressed by the caller via `SplitOff(n)` / count-aware APIs — the destruction interface never guesses quantities.
- W19 re-entry constraint: one external destruction = one single close-out transaction (`SDS_MirrorRegistry.BeginClose` + `SDS_MirrorConsume.closingDepth`). Within the transaction, a repeated `Destroy` of **the same mirror** is always intercepted and completed by the outer `Destroy` (otherwise it would debit twice and trigger Job close-out again); a `Destroy` of **other mirrors** inside the transaction only settles the ledger and `Unmark`s, and must not end the Job again — vanilla `CleanupCurrentJob` has not yet nulled `curJob` during the callback, so a second `EndCurrentJob` would really run `Toil.Cleanup` again, forming a Cleanup → Destroy → close-out → Cleanup recursion.
- A mirror's ledger key is provided only by the mirror table (W65); the W19 / W58 / W60 and pickup paths must not infer the channel again from `RequiresPreservedStorage` or def / stuff / quality.
- W37 placement priority: core interaction cell → anchor (Port) interaction cell → location of a colonist carrying a chip → other pawns carrying a chip; only candidates where the vault can currently be placed are taken, and only when none are usable does it fall back to other access cells / radial / whole-map fallbacks. On map entry and on the first sync after loading, alignment follows this order once; at runtime, if the vault already has a usable anchor it is kept, and pawn walking does not cause jitter.
- Single-cell cap self-healing: `EdificeGrid.DeRegister` does not validate ownership → the cap can drop back to 1; rebuilding goes through `GenSpawn` relocation, and `DeSpawn` triggers the protection error; always check `GetMaxItemsAllowedInCell` before placing.

### 12.4 Deposit / Job-Assignment Atomicity

- Deposit commit atomically writes `targetB` / `targetQueueB` / the label — all items or none; destinations must not be re-picked during execution.
- Multi-item deposits go only to building endpoints; own ports are the exception; non-self pawn / mechanoid ports accept single items only.
- The reservation phase of the self-built deposit Job only reserves and never prunes (W64): the queue is fixed at dispatch time; invalid / stolen targets are skipped by the Driver with a recorded failure backoff; clearing the queue via a `TryMakePreToilReservations` false return is forbidden, otherwise vanilla voids the whole order and logs the "not reserved before start" warning.
- The ledger registers the job's exact `Thing` reference; delete on invalidation; recovering by (def, stuff, quality, count) is forbidden; inventory contents outside the ledger are never touched.
- Cleanup touches only "ledger items still in the inventory"; suspended jobs do not drop goods; only terminated-and-unsuccessful jobs drop.
- Default delivery form = Hand: mirror targets are not materialized in `StartJob`; `targetA/B/C` and `targetQueueA/B` are kept as-is, and true bodies are swapped in at the consume point by W58 / W59 / take primitives; only escape-hatch jobs explicitly registered as `SpawnedTarget` rewrite `targetA/B/C` and `job.count` and set the mark (currently only bottle-feeding); on failure, never re-route.
- Single-item owners take exactly 1 true body; stuffing the whole stack would turn "equip one" into "haul away the whole stack".
- On load, endpoint `inputBuffer` must be cleared of three classes of stale residue: duplicate copies sharing a `thingID` with a live preserved true body, `Destroyed` things, and zero stacks; the cleanup lives only in `SDS_EndpointUtility.PruneLoadedBuffer` — discarded copies are not Split, not Destroyed, and their counts are not changed.
- When `FlushInputBufferItem` encounters `Destroyed` / zero-stack / already-owned-by-another-owner entries, it only removes them from the buffer and must not re-post them.
- While `FlushInputBufferItem` is running, `SDS_EndpointBuffer.TryAdd` on the same endpoint only records and must not trigger another flush (non-reentrant gate); a failed posting can only return to the map via `EjectToMap` — feeding back into the input buffer to form a retry loop is forbidden.
- Take-amount measures: see RuleIndex.en.md W30 / W58 / W59; the sole implementations are `SDS_JobTargetAdapter.TakeCountForSlot` (escape hatch), `SDS_HaulCountIntent` (count shortfall), and `SDS_MirrorConsumeSeam` (consume-point materialization); this section does not restate them.
- Translation criterion: would the same action, applied to real container contents, make them leave? `DeSpawn` / loading / unloading are exempt.
- `Wear`: `DeSpawnOrDeselect` first, then validate body part / biocode / `PawnCanWear`; equipment goes `AddEquipment → TryAdd`, on the Container channel.
- Flush residue only while loading / not `Playing`; process item by item, never in batches.

### 12.5 Use Commands

- Use gating has four levels 0 / 0.5 / 1 / 2: own ports only, humanoid and player faction, the six usable categories, and synchronous spawn → decision → return within the same callback.
- JobDef white / blacklists; unknown defs are accepted by default; no job produced means no return; task-type jobs are canceled and returned.

### 12.6 Search Measures (Supplementing §9)

- Distance ordering does not decide reachability; movement / delivery use "nearest reachable point"; the two are not interchangeable.
- The sole rule for reachable access points: `SDS_AccessPointResolver.TryGetNearestReachableAccess` is the sole implementation (S4), shared by mirror movement, job materialization, the preserved bridge, and reachability decisions; no one may write their own; when the origin is the pawn's own cell and the own port is available, the own port is the distance-0 access point (including reachability). Pickup-point folding (including "the self is the endpoint, so no walking") is covered by W62 and is not restated in this section.
- W54: a mirror's true body (the hidden vault) is never a pickup point. When `Patch_SDS_MirrorTargetGoto` cannot resolve an endpoint, end the job as target unreachable — never fall back to true-body coordinates; `SDS_MirrorCarry` requires non-chip pawns to stand within the resolved access point's hit range, otherwise it refuses the take; deposit executors must never move by true-body coordinates. Mirrors must not enter a pawn's own owner (inventory / equipment / apparel) via `ThingOwner` — picking up can only go through `SDS_MirrorCarry`; third-party hauling (including PUAH) candidates / assignments always exclude mirrors, mirror references in unload lists map back to inventory true bodies by category key, and third parties must never choose the destination themselves.
- Tie-breaking measure: endpoint vs vanilla destination takes the endpoint; between endpoints use the `thingIDNumber` stable key (own ports no longer get priority).
- On equal distance take the mirror; give up beyond `maxDistance²`; comparison-key order follows S12.
- `searchRegionsMax` is intentionally bypassed, for the same reason as "supplementing candidates by Global semantics" (Postfixes cannot distinguish phases).
- Region / Global two-stage filter order: region candidates → global fallback → `CanReach` last; source reachable ≠ destination reachable.
- Candidates and takes are layered: search / bill candidates enter vanilla ingredient selection at the mirror total (`total`), and only the actual take clamps to `available`. This layering is intentional (it preserves vanilla ingredient selection / failure window-locking behavior); never change candidates directly to `available`.
- Caravan-formation row identity: a row holds **at most** **one virtual key + one preserved bucket**. Vanilla `TransferAsOne` groups rows by def / stuff / quality / HP etc. and **does not distinguish channels**, so a virtual display thing and a preserved-bucket display thing of the same def / stuff / quality may land in the same row. `TryScanRowIdentities` and `MaterializeForCaravan` handle only these two identities; with multiple virtual keys or multiple preserved buckets the result must fail-closed (record `Fail`, strip the virtual display thing, zero the row) — never silently take the first, and never aggregate multiple preserved buckets by key (W45 / W47).
- Loading row identity: when a row has multiple virtual display-thing keys, `TrySelectLoadRow` takes the first key with "availability > 0"; with multiple preserved buckets it tries each and picks any bucket from which "this trip can take the whole bucket's true bodies", **no fail-closed, no zeroing**. Bucket resolution itself stays fail-closed (0 or >1 bucket hits return null; never aggregate by key); the preserved per-trip take is also capped by the display thing's representable-unit limit.

### 12.7 Periodic Safety Nets and Debounce
- Map signature and stock nudges check once per **30 ticks**: `CheckMapSignature` + `TickStockNudges`; map changes converge within at most 30 ticks, and the wealth / apparel alerts themselves have 300 / 600-tick debounce.
- The structure safety net remains **250 ticks** but fetches buildings precisely by the three defs `SDS_BuildingCore` / `SDS_BuildingPort` / `SDS_BuildingCapacityArray`, no longer scanning all `BuildingArtificial`.
- The safety net calls `SDS_MirrorService.NotifyStockChanged()` and `SDS_AccessPointResolver.Invalidate()` only when `ReconcileStructures` returns `changed`; `Reconcile` already compares `Operational`, so core power loss / recovery goes through the `changed` branch and needs no unconditional re-evaluation.
- With `excludeGridFromWealth = true`, stock changes do not trigger the 300-tick `WealthWatcher.ForceRecount`; the toggle itself is backstopped by `SDS_SettingsApplier.RefreshWealth`.
- Toggling `separateByQuality` / `separateByStuff` must call `SDS_Core.NotifyCapacitySettingsChanged()` and discard ledger-derived indexes; otherwise capacity grouping carries over until the next stock change.
- Reservation retirement is driven by this module: `SDS_GameComponent_Grid.FinalizeInit` calls `SDS_Core.AuditReservations(ownerAlive)` once immediately, then once every **250 ticks**; the ledger only provides snapshots and release-by-owner-id, while liveness facts (`ISDS_ReclaimWorld.JobExists` + `Pawn.Destroyed`) are passed in by this module as delegates — the ledger must not read job / pawn liveness semantics itself.

## 13. Known Boundaries and Stable Facts

> This section records old design conclusions verified as still applicable, supplementing only boundaries not covered by §12; it introduces no new rule IDs, and on conflict with §1–§12 the earlier text prevails.

### 13.1 Visibility / Mirror Boundaries

0. Three access measures: ① `ListerThings` (`ThingsInGroup` / `ThingsOfDef` / `ThingsMatching`, spawned top-level things only); ② the holder tree (`Map.GetChildHolders` → `IThingHolder` → `ThingOwner` → `GetAllThingsRecursively`, including container interiors); ③ `SlotGroup` (`AllGroupsListForReading` / `HeldThings`, `ResourceCounter`'s main measure). There are also the `IHaulSource` / `IHaulDestination` registries and `ListerHaulables`, each with different mirror visibility.
1. Preserved true bodies never spawn and are not in the holder tree; invisible under all three measures.
2. Endpoints and vaults are detached from map-level holders; third parties that directly read endpoint / vault containers can still see them.
3. Mirrors are invisible to player rendering / selection / hauling / merging / damage / deconstruction but visible to queries and AI; with the setting on, non-players can still be seen by queries, but the regular take entries (search / reachability / jobs / carrying / containers / endpoints) are refused by S18.
4. Virtual deposit ⇒ `CanRebuildDef = true`; `CanRebuildDef` does not participate in mirror-building filters.
5. With G off, `SyncAll` takes the `RemoveAll` path; data is retained and rebuilt after recovery.
6. Trade / caravan formation / loading lists hold display things only, never mirrors.
7. `ListerBuildings` etc. still see vault buildings, but their market value / beauty are 0, with no comps and no `buildingTags`.
8. `GenRadial.RadialDistinctThingsAround` / `ThingGrid.ThingsAt` work by vault cell only, with no access-point adaptation.
9. Multi-colony wealth counts `PreservedWealth` only on "canonical maps"; non-canonical maps subtract their own mirrors.
10. Compatibility scope = vanilla implementation paths; third-party self-made products / direct `stackCount` edits are incompatible, with no polling reconciliation.
11. Projections are not real containers: `TryAdd` / `GetCountCanAccept` are always false / 0; `Remove` / `RemoveAt` beyond `stackLimit` return false; `Contains` is not guaranteed false (the internal list is empty before the first read; after any read that triggers `EnsureFresh` it can hit mirror references).
12. ProjectE instant transmutation bypasses the vanilla pipeline: swap in true bodies first, preserved takes no part, area transmutation excludes mirrors; fail-closed when the hook point is not in effect.
13. Mirror-build failure window: `MapExposesGrid` does not judge L off due to placement failure; within the window, counts / accessibility read from the ledger while enumeration / search see no mirrors; `ScheduleRetry` does a full retry after a 250-tick backoff.
14. Projections are not persisted: `SDS_ProjectionOwner.ExposeData` is empty, and loads rebuild from the ledger; `TryAdd` / `GetCountCanAccept` are always 0 / false; changes to `SDS_MirrorService.Version` force projection snapshot rebuilds.
15. Only when W52 priority outflow is on and "highest priority" is off do mirrors enter `ListerHaulables`; whether they stay is decided by vanilla `IsInValidBestStorage` (strictly higher priority and entry allowed), refreshed by `SDS_MirrorService` every 30 ticks; with the setting off or highest priority on, the refresh removes candidates. That decision's "current priority" comes from the warehouse proxy (W53); mirrors cannot be deposited into any endpoint (W53), so endpoints cannot become outflow destinations.
16. Display-thing identity: sealed by the factory at creation; after load, unsealed persisted display things inside container rows are sealed by `SDS_TransportVirtual.RebindLoadedDisplayKeys` (unique preserved bucket first, then virtual key; with no preserved candidate, fall back by virtual key — stale preserved display things may be classed as virtual, stock untouched); when identity cannot be uniquely resolved it stays unbound and fails closed as a non-display thing. The sole criterion is `SDS_OutputUtility.IsDisplay`; the sole key-resolution entry is `KeyOfDisplay`.

### 13.2 Representation × Measure Matrix

| Representation | Enumeration | Search | Counting | Wealth | Reachability |
|---|---|---|---|---|---|
| Mirror | 1 per category (vault cell / region / vault group); 0 at map level, counted 1 via `spawnedThings` | 1 candidate, distance translated to access point | 1, = ledger amount after patch correction | Kept on canonical maps, subtracted as own-map mirrors on non-canonical maps | Any usable access point (cell legal ∧ reachable, W70) |
| Projection | 1 in direct subtree, 0 at map level | 0 | 0 | 0 | — |
| Preserved true body | 0 | 0 | Only `CountAsResource` adds extra | Added 1 only on canonical maps | 0 |
| Display thing | 0 | 0 | 0 (read-only lists supplement separately) | 0 | 0 |
| Numeric delta | 0 | 0 | Target amount − exposure already counted by vanilla | Ledger virtual + preserved − this map's actual mirrors, clamped to 0 | Produces no candidates |

### 13.3 Known Search Boundaries (Supplementing §9 / §12.6)

- No candidate supplementation when `thingReq` is Undefined / Nothing / Everything.
- Unsupported `thingClass` falls back to the vanilla-class mirror; forced casts to subclasses may mismatch.
- Pickup / access points: chip-carrying pawns / mechanoids' own ports participate by their real distance (0 when the origin is the pawn's own cell), and ordering gives no self priority; folding and "the self is the endpoint, so no walking" are covered by W62.
- Mirror true-body coordinates (the hidden vault) serve only counting / exposure, never pathing or takes, and never activity-area / forbiddance judgments (W70: usability is judged by the endpoint access cell; the vanilla `FailOnForbidden` cell-level entry that asks `Target.Cell` directly answers the same way, and takes over only when that job's target is the mirror on that cell); with no available endpoint, end as target unreachable (W54), and a job targeting a mirror must not end with `Incompletable` either (uniformly `ErroredPather`, W54).
- Preserved categories never enter `GenClosest`; a dedicated bridge takes over.
- `RegionwiseBFSWorker` is not patched separately; third-party direct calls see only the vault region.
- Atomic refueling goes through region BFS with no access-point fallback (not taken over).
- DoBill ingredients measure distance / radius from the vault cell; on failure the virtual / preserved fallback takes over, and `HasReachableEndpointWithin` respects the radius. Radius and fog still use the true-body cell (not translated to access points), which is a known boundary of this section; "whether it can be used" is not decided by them (position legality see W70).
- Merge-on-the-way may pick a mirror, so it is switched to taking at the endpoint.
- `ThingGrid` / `GenRadial` do not translate access-point distances.
- Postfix-type adapters pick between Global-semantics candidates and the vanilla best; only Prefix-type adapters can enforce region priority (S9).
- The warehouse proxy has `Accepts` always true, `HaulDestinationEnabled = false`, priority following global.
- Endpoints are visible only in non-`SlotGroup` container chains.
- The same mirror may be produced simultaneously by `Region.ListerThings`, global collections, and search-time projections; dedupe by `Thing` reference and compare only once.

### 13.4 Work Type × Integration Matrix

> This table records conclusions and reasons for "vanilla work type → whether items can be taken via this mod's endpoints"; the "Criterion" column states vanilla conditions and does not necessarily correspond to this module's code. Actual integration points follow PatchInventory.en.md and [Interfaces.en.md](Interfaces.en.md) §4.5 / §4.6.

| Work type | Integrated | Criterion or reason |
|---|---|---|
| Construction materials | Yes | Does not go through `IsInValidStorage` |
| Repair | Yes | `IsForbidden` (W70: mirrors / the vault judged by usable endpoints) + `CanReserve` |
| Fermenter filling | Yes | — |
| Biosculpter pod | Yes | `CanAcceptNutrition` |
| Growth vat | Yes | Thresholds 2.5 / 0 in two segments |
| Subcore scanner | Yes | — |
| Gene bank loading | No | It looks for a target gene bank; genepacks go through the preserved bridge |
| Prisoner hemogen pack | Yes | — |
| Making xenogerms | Yes | — |
| Hair dyeing / styling | Yes | `Global_Reachable` |
| Medicine fetching | Yes | Has a `priorityGetter` |
| Food fetching | Yes | Humans -1, animals 100 / pens, internal budget 30; when S18 is on, non-player factions are not integrated |
| Delivering prisoners / guests | Yes | — |
| Generic reservables | Yes | — |
| Turret ammo loading | Yes | — |
| Single-item refueling | Yes | — |
| Atomic refueling | No | No `RegionTraverser` fallback |
| Hopper filling | Yes | Patched with `IsInValidStorage` |
| Dyeing | Yes | `CanReach` patch in effect |
| Automatic dressing | Yes | Patched with `IsInAnyStorage` |
| DoBill | Limited | Visible only within `ingredientSearchRadius` |
| Merge-on-the-way | Limited | May go take at the endpoint |
| Loading containers / loading | Yes | Does not call `GenClosest` itself; loading goes through `LoadTransportersJobUtility` |

## 14. Channel Split (Mutual No-Reference Between Virtual / Preserved)

> Per DesignPrinciples.en.md: channel rules are uniquely converged in Core / Rules (channel decisions / ledger / availability); ports / UI / saves / reclaim / vanilla hook points must be shared per Principle 1 / Corollary 3. The only thing that can be fixed at the file level is direct dependencies between the two **channel-exclusive directories**; the remaining interweavings are structural sharing and must not be split (the assembly-level two-split plan was rejected at the 2026-11-16 review).

| Directory | Channel ownership | Constraint |
|---|---|---|
| `Mirrors/` | Virtual-exclusive | Must not reference top-level types declared in `Preserve/` |
| `Preserve/` | Preserved-exclusive | Must not reference top-level types declared in `Mirrors/` |
| `Endpoints/` `Foundation/` `Jobs/` `Query/` `TradeTransport/` `UI/` `Install/` | Shared (the only legal bridge) | May reference both sides; channel-exclusive members may live only in the exclusive directories or this layer, and moving the other side's exclusive types into the shared layer to bypass checks is forbidden |

- Channel-exclusive member ownership is by "directory + type": `Preserve/SDS_PreservedBill.cs` carries only the preserved fallback and the preserved-take JobDriver; the sole implementation of the virtual-mirror ingredient fallback is `Jobs/SDS_VirtualBillFallback.cs`; the vanilla ingredient-algorithm reflection probe shared by both channels has been consolidated into `SDS.Rules` (`SDS_Rules.TryGetBillIngredientFinder` / `TryGetNoMixBillIngredientFinder`, the sole resolution point), while `RootCell` remains in the shared layer `SDS_VirtualBillFallback`; the preserved side only calls it, never re-implements.
- `Patch_SDS_PreservedBillIngredients` is a **dual-channel hook point** (virtual mirrors first, then preserved true bodies, W51 multi-slot materialization): it may live in `Preserve/`, but the virtual leg must call the shared-layer `SDS_VirtualBillFallback`, and mirror facts must not be copied into preserved files.
- `SDS_PreservedOffer` carries only preserved selection and preserved hook points; the dual-channel supply offer table, placement, rot freezing, timeout-return-to-source, and the virtual leg are implemented solely in the shared layer `Foundation/SDS_OfferBridge.cs` (the preserved leg only calls `TryGetAccess` / `TrackPlaced` / `RollbackOrWarn` / `InCooldown` and must not build a second offer table; splitting into two means a second lifecycle, violating Principle 3). Source: 2026-11-16 Plan B.
- The channel decision lives uniquely in `SDS.Rules` (the `RequiresPreservedStorage` instance overload / the `key.preserved` key bit); this section constrains only contact-surface file ownership and adds no second channel criterion.

Verification: `CheckAssemblyBoundaries.ps1` §10 (extracts the top-level type names of the two directories, strips comments line by line, then scans symbols in both directions; any hit fails). Source: the 2026-11-16 plan review (assembly-level two-split rejected; Plan A adopted).
