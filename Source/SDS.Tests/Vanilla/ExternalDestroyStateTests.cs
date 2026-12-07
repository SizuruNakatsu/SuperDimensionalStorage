using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Xunit;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// W19 方案 A：Destroy 补丁链的状态机口径（§5 测试矩阵 1-9）。
    /// 测试宿主不装 Harmony、地图壳也没有各 Manager，因此直接驱动 TryBegin / Finish。
    /// </summary>
    public class ExternalDestroyStateTests
    {
        [Fact]
        public void ExternalDestroy_FullStack()
        {
            ProgramState previous = Current.ProgramState;
            Fixture f = Create("ExtDestroyFull", stock: 30, mirrorCount: 30);
            try
            {
                Current.ProgramState = ProgramState.Playing;
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState state));
                Assert.True(state.active);
                Assert.Equal(30, state.consumed);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));
                Assert.False(SDS_MirrorRegistry.IsMirror(f.mirror));

                SDS_MirrorConsume.Finish(f.mirror, state, true, null);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));
            }
            finally
            {
                Current.ProgramState = previous;
                Release(f);
            }
        }

        [Fact]
        public void ExternalDestroy_LedgerShort()
        {
            ProgramState previous = Current.ProgramState;
            // 镜像显示 40，账本只有 30：按现有量扣，仍放行。
            Fixture f = Create("ExtDestroyShort", stock: 30, mirrorCount: 40);
            try
            {
                Current.ProgramState = ProgramState.Playing;
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState state));
                Assert.True(state.active);
                Assert.Equal(30, state.consumed);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));

                SDS_MirrorConsume.Finish(f.mirror, state, true, null);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));
            }
            finally
            {
                Current.ProgramState = previous;
                Release(f);
            }
        }

        [Fact]
        public void ExternalDestroy_ZeroStock()
        {
            ProgramState previous = Current.ProgramState;
            Fixture f = Create("ExtDestroyZero", stock: 0, mirrorCount: 5, deposit: false);
            Thing zero = CoreTestKit.Make(f.def, 0);
            ApiTestKit.Spawn(zero, f.map);
            SDS_MirrorRegistry.Mark(zero);
            try
            {
                Current.ProgramState = ProgramState.Playing;
                // 账本 0、镜像 5：允许销毁，实扣 0，不为负。
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState state));
                Assert.True(state.active);
                Assert.Equal(0, state.consumed);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));
                SDS_MirrorConsume.Finish(f.mirror, state, true, null);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));

                // 零栈镜像：只摘标记，不进入扣账状态机。
                Assert.True(SDS_MirrorConsume.TryBegin(zero, out SDS_ExternalDestroyState zeroState));
                Assert.False(zeroState.active);
                Assert.False(SDS_MirrorRegistry.IsMirror(zero));
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));
            }
            finally
            {
                Current.ProgramState = previous;
                Release(f);
            }
        }

        [Fact]
        public void ExternalDestroy_DoubleDestroy_ConsumesOnce()
        {
            ProgramState previous = Current.ProgramState;
            Fixture f = Create("ExtDestroyDouble", stock: 30, mirrorCount: 30);
            try
            {
                Current.ProgramState = ProgramState.Playing;
                // 模拟 ThingWithComps.Destroy → Thing.Destroy 的两层 Prefix。
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState outer));
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState inner));

                Assert.True(outer.active);
                Assert.False(inner.active);
                Assert.Equal(30, outer.consumed);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));

                // 内层 Finalizer 先跑（从未扣账）；外层按成功销毁保留扣账。
                SDS_MirrorConsume.Finish(f.mirror, inner, false, null);
                SDS_MirrorConsume.Finish(f.mirror, outer, true, null);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));
                Assert.False(SDS_MirrorRegistry.IsMirror(f.mirror));
            }
            finally
            {
                Current.ProgramState = previous;
                Release(f);
            }
        }

        [Fact]
        public void ExternalDestroy_Rollback_PreservesVitals()
        {
            ProgramState previous = Current.ProgramState;
            Fixture f = Create("ExtDestroyRollback", stock: 30, mirrorCount: 30);
            try
            {
                Current.ProgramState = ProgramState.Playing;
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState state));
                Assert.True(state.active);
                Assert.Equal(30, state.consumed);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));

                // 注入 Destroy 未生效：Finalizer 必须回滚数量与平均状态并重新登记镜像。
                SDS_MirrorConsume.Finish(f.mirror, state, false,
                    new InvalidOperationException("inject destroy failure"));

                Assert.Equal(30L, f.env.Ledger.GetCount(f.key));
                SDS_StockEntry entry = FindEntry(f.env, f.key);
                Assert.NotNull(entry);
                Assert.Equal(0.5f, entry.avgRotProgress, 3);
                Assert.True(SDS_MirrorRegistry.IsMirror(f.mirror));
            }
            finally
            {
                Current.ProgramState = previous;
                Release(f);
            }
        }

        [Fact]
        public void ExternalDestroy_InternalCleanup_NoConsume()
        {
            ProgramState previous = Current.ProgramState;
            Fixture f = Create("ExtDestroyInternal", stock: 30, mirrorCount: 30);
            try
            {
                Current.ProgramState = ProgramState.Playing;
                // 内部清理必须先 Unmark；之后不再进入外部消费。
                SDS_MirrorRegistry.Unmark(f.mirror);
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState state));
                Assert.False(state.active);
                Assert.Equal(30L, f.env.Ledger.GetCount(f.key));
            }
            finally
            {
                Current.ProgramState = previous;
                Release(f);
            }
        }

        [Fact]
        public void ExternalDestroy_NotPlaying_MapUnload_NoConsume()
        {
            ProgramState previous = Current.ProgramState;
            Fixture f = Create("ExtDestroyNotPlaying", stock: 30, mirrorCount: 30);
            try
            {
                // 非 Playing（读档）：不扣账。
                Current.ProgramState = ProgramState.Entry;
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState loadState));
                Assert.False(loadState.active);
                Assert.Equal(30L, f.env.Ledger.GetCount(f.key));
                Assert.True(SDS_MirrorRegistry.IsMirror(f.mirror));

                // 地图卸载窗口（AllowDeSpawn）：不扣账。
                Current.ProgramState = ProgramState.Playing;
                SDS_MirrorRegistry.AllowDeSpawn = true;
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState unloadState));
                Assert.False(unloadState.active);
                Assert.Equal(30L, f.env.Ledger.GetCount(f.key));
            }
            finally
            {
                SDS_MirrorRegistry.AllowDeSpawn = false;
                Current.ProgramState = previous;
                Release(f);
            }
        }

        [Fact]
        public void ExternalDestroy_NonDestroyable_NoConsume()
        {
            ProgramState previous = Current.ProgramState;
            Fixture f = Create("ExtDestroyNonDestroyable", stock: 30, mirrorCount: 30);
            Thing unspawned = CoreTestKit.Make(f.def, 10);
            SDS_MirrorRegistry.Mark(unspawned);
            try
            {
                Current.ProgramState = ProgramState.Playing;
                f.def.destroyable = false;
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState state));
                Assert.False(state.active);
                Assert.Equal(30L, f.env.Ledger.GetCount(f.key));
                Assert.True(SDS_MirrorRegistry.IsMirror(f.mirror));

                // 未 spawn：只摘标记，不涉及账本。
                f.def.destroyable = true;
                Assert.True(SDS_MirrorConsume.TryBegin(unspawned, out SDS_ExternalDestroyState unspawnedState));
                Assert.False(unspawnedState.active);
                Assert.False(SDS_MirrorRegistry.IsMirror(unspawned));
                Assert.Equal(30L, f.env.Ledger.GetCount(f.key));
            }
            finally
            {
                Current.ProgramState = previous;
                Release(f);
            }
        }

        [Fact]
        public void ExternalDestroy_MultiMap_GlobalKey()
        {
            ProgramState previous = Current.ProgramState;
            Fixture f = Create("ExtDestroyMultiMap", stock: 30, mirrorCount: 30);
            Map secondMap = ApiTestKit.NewMap();
            ApiTestKit.RegisterMap(secondMap);
            Thing secondMirror = CoreTestKit.Make(f.def, 30);
            ApiTestKit.Spawn(secondMirror, secondMap);
            SDS_MirrorRegistry.Mark(secondMirror);
            try
            {
                Current.ProgramState = ProgramState.Playing;
                Assert.True(SDS_MirrorConsume.TryBegin(f.mirror, out SDS_ExternalDestroyState first));
                Assert.True(first.active);
                Assert.Equal(30, first.consumed);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));

                // 同键在第二张图：账本已归零，按现有量 0 扣，但仍放行。
                Assert.True(SDS_MirrorConsume.TryBegin(secondMirror,
                    out SDS_ExternalDestroyState second));
                Assert.True(second.active);
                Assert.Equal(0, second.consumed);

                SDS_MirrorConsume.Finish(secondMirror, second, true, null);
                SDS_MirrorConsume.Finish(f.mirror, first, true, null);
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));
            }
            finally
            {
                Current.ProgramState = previous;
                Release(f);
                ApiTestKit.ReleaseMap(secondMap);
            }
        }

        private sealed class Fixture
        {
            internal RulesTestEnv env;
            internal ThingDef def;
            internal SDS_StockKey key;
            internal Map map;
            internal Thing mirror;
        }

        private static Fixture Create(string defName, int stock, int mirrorCount,
            bool deposit = true)
        {
            SDS_MirrorService.Reset();
            RulesTestEnv env = RulesTestEnv.Create();
            env.AddStructure(SDS_StructureKind.Core);
            env.Ports.LocalUsable = true;
            ThingDef def = RottingDef(defName);
            SDS_StockKey key = new SDS_StockKey(def, null, -1);
            if (deposit)
            {
                Assert.True(SDS_Rules.TryDeposit(CoreTestKit.Make(def, stock), env.Port, out _));
            }

            Map map = ApiTestKit.NewMap();
            ApiTestKit.RegisterMap(map);
            Thing mirror = CoreTestKit.Make(def, mirrorCount);
            SetRot(mirror, 0.5f);
            ApiTestKit.Spawn(mirror, map);
            SDS_MirrorRegistry.Mark(mirror);

            Fixture fixture = new Fixture();
            fixture.env = env;
            fixture.def = def;
            fixture.key = key;
            fixture.map = map;
            fixture.mirror = mirror;
            return fixture;
        }

        private static void Release(Fixture f)
        {
            SDS_MirrorService.Reset();
            ApiTestKit.ReleaseMap(f.map);
        }

        private static ThingDef RottingDef(string name)
        {
            ThingDef def = CoreTestKit.Def(name);
            def.thingClass = typeof(ThingWithComps);
            def.comps.Add(new CompProperties_Rottable { daysToRotStart = 1f });
            return def;
        }

        private static void SetRot(Thing thing, float rotProgress)
        {
            CompRottable rottable = thing.TryGetComp<CompRottable>();
            Assert.NotNull(rottable);
            rottable.RotProgress = rotProgress;
        }

        private static SDS_StockEntry FindEntry(RulesTestEnv env, SDS_StockKey key)
        {
            List<SDS_StockEntry> snapshot = env.Ledger.Snapshot(0);
            for (int i = 0; i < snapshot.Count; i++)
            {
                SDS_StockEntry entry = snapshot[i];
                if (entry != null && entry.key != null && entry.key.Equals(key))
                {
                    return entry;
                }
            }
            return null;
        }
    }
}
