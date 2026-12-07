using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;
using Xunit;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// P4：投影 owner 的 Remove = 整件取走整堆（方案 A）。
    /// 测试宿主没有金库 / 暴露锚点，镜像表用反射注入；镜像物理转换走 RulesTestEnv 的替身。
    /// </summary>
    public class ProjectionRemoveTests
    {
        [Fact]
        public void ProjectionRemove_FullStack_ConsumesAll()
        {
            // stackLimit 20 < stackCount 30：旧实现会因超上限直接 false，本用例锁定整件语义。
            Fixture f = CreateFixture("ProjRemoveFull", stock: 30, stackLimit: 20,
                mirrorCount: 30, markMirror: true);
            try
            {
                Assert.Equal(1, f.owner.Count);
                Assert.True(f.owner.Remove(f.mirror));
                Assert.Equal(0L, f.env.Ledger.GetCount(f.key));
                Assert.Equal(0, f.owner.Count);
            }
            finally
            {
                Release(f);
            }
        }

        [Fact]
        public void ProjectionRemove_ViewOp_NoConsume()
        {
            Fixture f = CreateFixture("ProjRemoveViewOp", stock: 30, stackLimit: 20,
                mirrorCount: 30, markMirror: true);
            try
            {
                Assert.Equal(1, f.owner.Count);
                SDS_ProjectionViewOps.Begin(f.owner);
                try
                {
                    Assert.True(f.owner.Remove(f.mirror));
                }
                finally
                {
                    SDS_ProjectionViewOps.End(f.owner, null);
                }
                Assert.Equal(30L, f.env.Ledger.GetCount(f.key));
                Assert.True(SDS_MirrorRegistry.IsMirror(f.mirror));
                Assert.Equal(1, f.owner.Count);
            }
            finally
            {
                Release(f);
            }
        }

        [Fact]
        public void ProjectionRemove_NonMirror_BaseBehavior()
        {
            Fixture f = CreateFixture("ProjRemoveNonMirror", stock: 30, stackLimit: 20,
                mirrorCount: 5, markMirror: false);
            try
            {
                Assert.Equal(1, f.owner.Count);
                // 非镜像走 base.Remove：投影不改 holdingOwner，原版判定返回 false 且不扣账。
                Assert.False(f.owner.Remove(f.mirror));
                Assert.Equal(30L, f.env.Ledger.GetCount(f.key));
                Assert.Equal(1, f.owner.Count);
            }
            finally
            {
                Release(f);
            }
        }

        private sealed class Fixture
        {
            internal RulesTestEnv env;
            internal SDS_StockKey key;
            internal Map map;
            internal Thing mirror;
            internal SDS_ProjectionOwner owner;
        }

        private static Fixture CreateFixture(string defName, int stock, int stackLimit,
            int mirrorCount, bool markMirror)
        {
            SDS_MirrorService.Reset();
            RulesTestEnv env = RulesTestEnv.Create(capacity: 30);
            env.AddStructure(SDS_StructureKind.Core);
            env.Ports.LocalUsable = true;
            ThingDef def = CoreTestKit.Def(defName, stackLimit);
            SDS_StockKey key = new SDS_StockKey(def, null, -1);
            Assert.True(SDS_Rules.TryDeposit(CoreTestKit.Make(def, stock), env.Port, out _));

            Map map = ApiTestKit.NewMap();
            ApiTestKit.RegisterMap(map);
            Thing endpoint = CoreTestKit.Make(CoreTestKit.Def(defName + "Port"));
            ApiTestKit.Spawn(endpoint, map);
            Thing mirror = CoreTestKit.Make(def, mirrorCount);
            ApiTestKit.Spawn(mirror, map);
            if (markMirror)
            {
                SDS_MirrorRegistry.Mark(mirror);
            }
            RegisterMirror(map, key, mirror);
            SDS_MirrorService.MarkChanged();

            SDS_ProjectionHolder holder = new SDS_ProjectionHolder(endpoint);
            Fixture fixture = new Fixture();
            fixture.env = env;
            fixture.key = key;
            fixture.map = map;
            fixture.mirror = mirror;
            fixture.owner = (SDS_ProjectionOwner)holder.GetDirectlyHeldThings();
            return fixture;
        }

        /// <summary>镜像表是私有运行期缓存；测试宿主无法走 SyncAll，按引用注入一条。</summary>
        private static void RegisterMirror(Map map, SDS_StockKey key, Thing thing)
        {
            FieldInfo field = typeof(SDS_MirrorService).GetField("mirrors",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(field);
            Dictionary<Map, Dictionary<SDS_StockKey, Thing>> table =
                field.GetValue(null) as Dictionary<Map, Dictionary<SDS_StockKey, Thing>>;
            Assert.NotNull(table);
            if (!table.TryGetValue(map, out Dictionary<SDS_StockKey, Thing> byKey) || byKey == null)
            {
                byKey = new Dictionary<SDS_StockKey, Thing>();
                table[map] = byKey;
            }
            byKey[key] = thing;
        }

        private static void Release(Fixture f)
        {
            SDS_MirrorService.Reset();
            ApiTestKit.ReleaseMap(f.map);
        }
    }
}
