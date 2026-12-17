using Xunit;
using YCBox.Core.Machine;

namespace YCBox.Core.Tests
{
    public class MachineInfoTests
    {
        [Theory]
        [InlineData("Intel(R) Core(TM) i7-10700 CPU @ 2.90GHz", "Intel Core i7-10700 @ 2.90GHz")]
        [InlineData("AMD Ryzen 7 5800H with Radeon Graphics         ", "AMD Ryzen 7 5800H with Radeon Graphics")]
        [InlineData("AMD Ryzen 9 5900X 12-Core Processor", "AMD Ryzen 9 5900X")]
        [InlineData("13th Gen Intel(R) Core(TM) i5-13400F", "13th Gen Intel Core i5-13400F")]
        public void Cpu_names_are_tidied(string raw, string expected)
        {
            Assert.Equal(expected, MachineInfo.CleanCpuName(raw));
        }

        [Theory]
        [InlineData(17179869184L, "16 GB")]
        [InlineData(8589934592L + 4294967296L, "12 GB")]
        [InlineData(17044094976L, "15.9 GB")]
        [InlineData(536870912L, "512 MB")]
        public void Memory_uses_binary_units(long bytes, string expected)
        {
            Assert.Equal(expected, MachineInfo.FormatMemory(bytes));
        }

        [Theory]
        [InlineData(512110190592L, "512 GB")]
        [InlineData(1000204886016L, "1 TB")]
        [InlineData(2000398934016L, "2 TB")]
        [InlineData(256060514304L, "256 GB")]
        public void Disks_use_the_size_on_the_box(long bytes, string expected)
        {
            Assert.Equal(expected, MachineInfo.FormatDiskSize(bytes));
        }

        [Theory]
        [InlineData(26, 0, "DDR4")]
        [InlineData(34, 0, "DDR5")]
        [InlineData(0, 24, "DDR3")]
        [InlineData(2, 0, null)]
        public void Memory_types(int smbios, int legacy, string expected)
        {
            Assert.Equal(expected, MachineInfo.MemoryTypeName(smbios, legacy));
        }

        [Theory]
        [InlineData(4, 17, "NVMe 固态")]
        [InlineData(4, 11, "固态")]
        [InlineData(3, 11, "机械")]
        [InlineData(0, 7, "USB")]
        [InlineData(0, 11, null)]
        public void Disk_kinds(int media, int bus, string expected)
        {
            Assert.Equal(expected, MachineInfo.DiskKind(media, bus));
        }

        [Theory]
        [InlineData("LENOVO", "LENOVO 20XW", "LENOVO 20XW")]
        [InlineData("ASUSTeK COMPUTER INC.", "ROG STRIX B550-F GAMING", "ASUSTeK ROG STRIX B550-F GAMING")]
        [InlineData("Dell Inc.", "XPS 13 9310", "Dell XPS 13 9310")]
        [InlineData(null, "Surface Laptop 4", "Surface Laptop 4")]
        public void Vendor_and_model_are_joined(string maker, string model, string expected)
        {
            Assert.Equal(expected, MachineInfo.JoinVendor(maker, model));
        }

        [Theory]
        [InlineData("To Be Filled By O.E.M.")]
        [InlineData("Default string")]
        [InlineData("   ")]
        public void Placeholder_text_is_dropped(string raw)
        {
            Assert.Null(MachineInfo.Clean(raw));
        }

        [Fact]
        public void Copied_text_has_one_line_per_spec()
        {
            var text = MachineInfo.ToText(new[]
            {
                new MachineSpec("处理器", "Intel Core i5-12400", "6 核 12 线程"),
                new MachineSpec("硬盘", "A（512 GB）\nB（1 TB）"),
            });
            Assert.Equal("处理器：Intel Core i5-12400（6 核 12 线程）\r\n硬盘：A（512 GB）；B（1 TB）", text);
        }

        [Fact]
        public void Remote_and_virtual_adapters_are_not_real_cards()
        {
            Assert.True(MachineInfo.IsVirtualAdapter("Microsoft Remote Display Adapter", @"SWD\REMOTEDISPLAYENUM"));
            Assert.True(MachineInfo.IsVirtualAdapter("Some Card", @"ROOT\DISPLAY\0000"));
            Assert.False(MachineInfo.IsVirtualAdapter("NVIDIA GeForce RTX 3060", @"PCI\VEN_10DE&DEV_2503"));
        }
    }
}
