using RimWorld;
using Verse;
using Xunit;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// W65 回归：镜像的键只认创建时登记的镜像表，不按当前 RequiresPreservedStorage 反推。
    /// 这里用带 CompArt 的 def 模拟「W33 关闭后实例反推会变保真」的场景。
    /// </summary>
    public class MirrorKeyResolutionTests
    {
        [Fact]
        public void TryGetStockKey_MirrorUsesTableKey_NotCurrentPreservedRule()
        {
            RulesTestEnv env = RulesTestEnv.Create();
            ThingDef def = CoreTestKit.Def("MirrorKeyGear");
            def.comps.Add(new CompProperties_Art());
            Thing mirror = CoreTestKit.Make(def);
            SDS_StockKey tableKey = new SDS_StockKey(def, mirror.Stuff, -1, false);
            env.MirrorQuery.Visible.Add(mirror);
            env.MirrorQuery.Keys[mirror] = tableKey;

            Assert.True(SDS_Rules.TryGetStockKey(mirror, out SDS_StockKey got));
            Assert.Same(tableKey, got);
            Assert.False(got.preserved);
        }
    }
}
