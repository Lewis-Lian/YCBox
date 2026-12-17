using System.IO;
using System.Linq;
using RogueCleanerV2;
using Xunit;

namespace YCBox.Core.Tests
{
    /// <summary>
    /// 流氓软件克星（third_party/RogueCleaner）编成库以后在 YCBox 里能正常跑：只读扫描和读取右键菜单，不做任何修改。
    /// </summary>
    [Collection("RogueRules")]
    public class RogueCleanerTests
    {
        private static DataStore TempStore(TempDirectory temp)
        {
            var store = DataStore.CreateForExecutable(Path.Combine(temp.Path, "YCBox.exe"));
            store.Ensure();
            Logger.Initialize(store);
            return store;
        }

        [Fact]
        public void DataStoreGoesNextToGivenExe()
        {
            using (var temp = new TempDirectory())
            {
                var store = TempStore(temp);
                Assert.StartsWith(temp.Path, store.Backups);
                Assert.True(Directory.Exists(store.Backups));
            }
        }

        [Fact]
        public void ScanRunsReadOnly()
        {
            var engine = new ScannerEngine();
            var findings = engine.ScanAll(null);
            Assert.NotNull(findings);
            Assert.All(findings, f => Assert.False(string.IsNullOrWhiteSpace(f.Category)));
        }

        [Fact]
        public void ContextMenusEnumerate()
        {
            using (var temp = new TempDirectory())
            {
                var store = TempStore(temp);
                var basic = new ContextMenuInventoryService().Enumerate();
                Assert.NotNull(basic.Entries);
                Assert.NotEmpty(basic.Entries); // Windows 自带的右键菜单一定有
                Assert.NotNull(new SpecialMenuInventoryService(store).Enumerate().Entries);
                Assert.NotNull(new AdvancedMenuInventoryService(store).Enumerate().Entries);
            }
        }

        [Fact]
        public void NoBatchesInNewStore()
        {
            using (var temp = new TempDirectory())
            {
                var store = TempStore(temp);
                Assert.Empty(new CleanerEngine(store).LoadBatches());
            }
        }
    }
}
