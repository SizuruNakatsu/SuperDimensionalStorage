using System.Collections.Generic;
using RimWorld;
using Verse;
using Xunit;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// W19 方案 A：外部销毁扣账必须携带扣账前的平均状态，供失败回滚。
    /// 只验证 Rules 门面与账本口径；Destroy 补丁链在 Vanilla 镜像用例中覆盖。
    /// 测试宿主未加载 Def 数据库：血量用例临时注入一个合成 MaxHitPoints StatDef，
    /// 只覆盖 MakeThing / 设置 HP 的瞬间，随后立即恢复。
    /// </summary>
    public class ExternalDestroyVitalsTests
    {
        [Fact]
        public void TryConsumeMirror_ReturnsPreDebitRot_AndRollbackRestoresIt()
        {
            RulesTestEnv env = RulesTestEnv.Create();
            env.AddStructure(SDS_StructureKind.Core);
            env.Ports.LocalUsable = true;
            ThingDef def = RottingDef("ExtDestroyRot");
            SDS_StockKey key = new SDS_StockKey(def, null, -1);
            Thing source = CoreTestKit.Make(def, 30);
            SetRot(source, 0.5f);
            Assert.True(SDS_Rules.TryDeposit(source, env.Port, out _));

            Map map = ApiTestKit.NewMap();
            ApiTestKit.RegisterMap(map);
            try
            {
                Thing mirror = CoreTestKit.Make(def, 30);
                SetRot(mirror, 0.5f);
                ApiTestKit.Spawn(mirror, map);

                Assert.True(SDS_Rules.TryConsumeMirror(mirror, out int consumed,
                    out SDS_StockVitals vitals));
                Assert.Equal(30, consumed);
                Assert.Equal(0L, env.Ledger.GetCount(key));
                Assert.NotNull(vitals);
                Assert.Equal(-1f, vitals.hitPoints, 3);
                Assert.Equal(0.5f, vitals.rotProgress, 3);

                Assert.True(SDS_Rules.ReturnVirtualCount(key, consumed, vitals));
                Assert.Equal(30L, env.Ledger.GetCount(key));
                SDS_StockEntry entry = FindEntry(env, key);
                Assert.NotNull(entry);
                Assert.Equal(-1f, entry.avgHitPoints, 3);
                Assert.Equal(0.5f, entry.avgRotProgress, 3);
            }
            finally
            {
                ApiTestKit.ReleaseMap(map);
            }
        }

        [Fact]
        public void TryConsumeMirror_ReturnsPreDebitHitPoints_AndRollbackRestoresThem()
        {
            RulesTestEnv env = RulesTestEnv.Create();
            env.AddStructure(SDS_StructureKind.Core);
            env.Ports.LocalUsable = true;
            ThingDef def = HpDef("ExtDestroyHp");
            SDS_StockKey key = new SDS_StockKey(def, null, -1);
            Thing source = MakeWithHp(def, 30, 4);
            Assert.True(SDS_Rules.TryDeposit(source, env.Port, out _));

            Map map = ApiTestKit.NewMap();
            ApiTestKit.RegisterMap(map);
            try
            {
                Thing mirror = MakeWithHp(def, 30, 4);
                ApiTestKit.Spawn(mirror, map);

                Assert.True(SDS_Rules.TryConsumeMirror(mirror, out int consumed,
                    out SDS_StockVitals vitals));
                Assert.Equal(30, consumed);
                Assert.Equal(0L, env.Ledger.GetCount(key));
                Assert.NotNull(vitals);
                Assert.Equal(4f, vitals.hitPoints, 3);

                Assert.True(SDS_Rules.ReturnVirtualCount(key, consumed, vitals));
                Assert.Equal(30L, env.Ledger.GetCount(key));
                SDS_StockEntry entry = FindEntry(env, key);
                Assert.NotNull(entry);
                Assert.Equal(4f, entry.avgHitPoints, 3);
            }
            finally
            {
                ApiTestKit.ReleaseMap(map);
            }
        }

        [Fact]
        public void TryConsumeMirror_OldOverload_StillConsumesFullStack()
        {
            RulesTestEnv env = RulesTestEnv.Create();
            env.AddStructure(SDS_StructureKind.Core);
            env.Ports.LocalUsable = true;
            ThingDef def = CoreTestKit.Def("ExtDestroyOldOverload");
            SDS_StockKey key = new SDS_StockKey(def, null, -1);
            Assert.True(SDS_Rules.TryDeposit(CoreTestKit.Make(def, 30), env.Port, out _));

            Map map = ApiTestKit.NewMap();
            ApiTestKit.RegisterMap(map);
            try
            {
                Thing mirror = CoreTestKit.Make(def, 30);
                ApiTestKit.Spawn(mirror, map);

                Assert.True(SDS_Rules.TryConsumeMirror(mirror, out int consumed));
                Assert.Equal(30, consumed);
                Assert.Equal(0L, env.Ledger.GetCount(key));
            }
            finally
            {
                ApiTestKit.ReleaseMap(map);
            }
        }

        private static ThingDef RottingDef(string name)
        {
            ThingDef def = CoreTestKit.Def(name);
            def.thingClass = typeof(ThingWithComps);
            def.comps.Add(new CompProperties_Rottable { daysToRotStart = 1f });
            return def;
        }

        private static ThingDef HpDef(string name)
        {
            ThingDef def = CoreTestKit.Def(name);
            def.thingClass = typeof(ThingWithComps);
            def.useHitPoints = true;
            return def;
        }

        private static Thing MakeWithHp(ThingDef def, int count, int hitPoints)
        {
            StatDef saved = StatDefOf.MaxHitPoints;
            StatDef stat = new StatDef
            {
                defName = "SDS_Test_MaxHitPoints",
                defaultBaseValue = 10f,
                // 测试宿主没有 Find.TickManager；immutable 走无 tick 的缓存分支。
                immutable = true
            };
            // Def 数据库未加载，StatDef.ResolveReferences 不会替我们初始化缓存。
            stat.Worker.SetCacheability(true);
            StatDefOf.MaxHitPoints = stat;
            try
            {
                Thing thing = CoreTestKit.Make(def, count);
                thing.HitPoints = hitPoints;
                return thing;
            }
            finally
            {
                StatDefOf.MaxHitPoints = saved;
            }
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
