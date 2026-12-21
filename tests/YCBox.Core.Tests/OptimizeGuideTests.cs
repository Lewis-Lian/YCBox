using System.Linq;
using Xunit;
using YCBox.Core.Optimize;

namespace YCBox.Core.Tests
{
    public class OptimizeGuideTests
    {
        [Fact]
        public void Every_optimize_item_appears_in_exactly_one_guide_step()
        {
            var ids = OptimizeGuide.Steps.SelectMany(s => s.Entries).Select(e => e.Id).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
            foreach (var item in OptimizeCatalog.All)
                Assert.Contains(item.Id, ids);
            foreach (var id in ids)
                Assert.Contains(OptimizeCatalog.All, i => i.Id == id);
        }

        [Fact]
        public void Items_that_are_not_recommended_explain_who_they_suit()
        {
            foreach (var item in OptimizeCatalog.All.Where(i => !i.Recommended))
                Assert.False(string.IsNullOrWhiteSpace(OptimizeGuide.AdviceFor(item)), item.Id);
            Assert.All(OptimizeCatalog.All, i => Assert.NotNull(OptimizeGuide.AdviceFor(i)));
        }

        [Fact]
        public void With_no_answers_only_recommended_items_are_checked()
        {
            foreach (var item in OptimizeCatalog.All)
                Assert.Equal(item.Recommended, OptimizeGuide.DefaultOn(item, OptimizeProfile.None));
        }

        [Fact]
        public void Answers_check_the_matching_advanced_items()
        {
            var mouse = OptimizeCatalog.All.First(i => i.Id == "input-mouse-accel");
            Assert.True(OptimizeGuide.DefaultOn(mouse, OptimizeProfile.Gamer));
            Assert.False(OptimizeGuide.DefaultOn(mouse, OptimizeProfile.Privacy));

            var telemetry = OptimizeCatalog.All.First(i => i.Id == "privacy-telemetry");
            Assert.True(OptimizeGuide.DefaultOn(telemetry, OptimizeProfile.Privacy | OptimizeProfile.Laptop));

            // 有明显副作用的几项不因为任何回答自动勾上
            foreach (var id in new[] { "system-hibernate-off", "system-fast-startup", "input-numlock", "update-no-mrt", "system-no-driver-updates" })
            {
                var item = OptimizeCatalog.All.First(i => i.Id == id);
                Assert.False(OptimizeGuide.DefaultOn(item, (OptimizeProfile)31), id);
            }
        }

        [Fact]
        public void Each_step_has_a_title_and_an_explanation()
        {
            Assert.All(OptimizeGuide.Steps, s =>
            {
                Assert.False(string.IsNullOrWhiteSpace(s.Title));
                Assert.False(string.IsNullOrWhiteSpace(s.Heading));
                Assert.False(string.IsNullOrWhiteSpace(s.Intro));
                Assert.All(s.Entries, e => Assert.False(string.IsNullOrWhiteSpace(e.Group), e.Id));
            });
        }
    }
}
