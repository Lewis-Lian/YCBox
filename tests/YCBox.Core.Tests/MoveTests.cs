using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using YCBox.Core.Moving;

namespace YCBox.Core.Tests
{
    public class MoveTests
    {
        private sealed class Setup : IDisposable
        {
            public readonly TempDirectory Temp = new TempDirectory();
            public string Source => Path.Combine(Temp.Path, "src", "AppData", "Local", "SomeApp");
            public string Root => Path.Combine(Temp.Path, "dest", "YCBoxMoving");
            public string Target => Path.Combine(Root, "C", "SomeApp");

            public Setup()
            {
                Temp.CreateFile(@"src\AppData\Local\SomeApp\settings.json", 120);
                Temp.CreateFile(@"src\AppData\Local\SomeApp\Cache\a.bin", 5000);
                Temp.CreateFile(@"src\AppData\Local\SomeApp\Cache\deep\b.bin", 7000);
                var hidden = Temp.CreateFile(@"src\AppData\Local\SomeApp\hidden.dat", 10);
                File.SetAttributes(hidden, FileAttributes.Hidden | FileAttributes.System);
                Directory.CreateDirectory(Path.Combine(Source, "empty"));
            }

            public Task<MoveRecord> Move(bool deleteBackup = false) =>
                MoveEngine.MoveAsync(Source, Target, Root, MoveKind.Data, null, deleteBackup, null, CancellationToken.None);

            public void Dispose()
            {
                try
                {
                    if (Junction.IsJunction(Source))
                        Junction.Remove(Source);
                }
                catch (Exception)
                {
                    // 清理
                }
                Temp.Dispose();
            }
        }

        [Fact]
        public void Junction_CreateReadRemove()
        {
            using (var temp = new TempDirectory())
            {
                var target = Path.Combine(temp.Path, "目标 文件夹");
                temp.CreateFile(@"目标 文件夹\x.txt", 3);
                var link = Path.Combine(temp.Path, "link");
                Junction.Create(link, target);
                Assert.Equal(target, Junction.GetTarget(link), StringComparer.OrdinalIgnoreCase);
                Assert.True(File.Exists(Path.Combine(link, "x.txt")));
                Assert.Null(Junction.GetTarget(target));
                Junction.Remove(link);
                Assert.False(Directory.Exists(link));
                Assert.True(File.Exists(Path.Combine(target, "x.txt")));
            }
        }

        [Fact]
        public async Task MoveWithLink_ThenMoveBack()
        {
            using (var s = new Setup())
            {
                var record = await s.Move();

                Assert.Equal(s.Target, Junction.GetTarget(s.Source), StringComparer.OrdinalIgnoreCase);
                Assert.Equal(MoveHealth.Ok, MoveEngine.Inspect(record));
                Assert.Equal(4, record.Files);
                Assert.Equal(120 + 5000 + 7000 + 10, record.Bytes);
                Assert.True(File.Exists(Path.Combine(s.Target, @"Cache\deep\b.bin")));
                Assert.True(Directory.Exists(Path.Combine(s.Target, "empty")));
                Assert.True((File.GetAttributes(Path.Combine(s.Target, "hidden.dat")) & FileAttributes.Hidden) != 0);
                // 原来的文件改名留作备份
                Assert.True(record.HasBackup);
                Assert.True(File.Exists(Path.Combine(record.Backup, "settings.json")));
                Assert.True(File.Exists(Path.Combine(s.Root, "请先看我 - YCBox 搬家说明.txt")));

                // 软件照常通过原路径读写，文件落在新位置
                File.WriteAllText(Path.Combine(s.Source, "new.txt"), "hello");
                Assert.True(File.Exists(Path.Combine(s.Target, "new.txt")));

                await MoveEngine.MoveBackAsync(record, null, CancellationToken.None);
                Assert.Null(Junction.GetTarget(s.Source));
                Assert.Equal("hello", File.ReadAllText(Path.Combine(s.Source, "new.txt")));
                Assert.True(File.Exists(Path.Combine(s.Source, @"Cache\deep\b.bin")));
                Assert.False(Directory.Exists(s.Target));
                Assert.False(Directory.Exists(record.Backup));
                Assert.True(Directory.Exists(s.Root)); // 只清理到目标文件夹为止
                Assert.False(Directory.Exists(Path.Combine(s.Root, "C")));
            }
        }

        [Fact]
        public async Task Move_DeleteBackupRightAway()
        {
            using (var s = new Setup())
            {
                var backup = s.Source + MoveEngine.BackupSuffix;
                var record = await s.Move(deleteBackup: true);
                Assert.Null(record.Backup);
                Assert.False(Directory.Exists(backup));
                Assert.True(File.Exists(Path.Combine(s.Source, "settings.json")));
            }
        }

        [Fact]
        public async Task Move_FailsCleanlyWhenFileIsOpen()
        {
            using (var s = new Setup())
            using (new FileStream(Path.Combine(s.Source, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var error = await Assert.ThrowsAsync<MoveException>(() => s.Move());
                Assert.Contains("关闭", error.Message);
                Assert.False(Junction.IsJunction(s.Source));
                Assert.True(File.Exists(Path.Combine(s.Source, @"Cache\deep\b.bin")));
                Assert.False(Directory.Exists(s.Target));
                Assert.False(Directory.Exists(s.Source + MoveEngine.BackupSuffix));
            }
        }

        [Fact]
        public async Task Move_RefusesNonEmptyTarget()
        {
            using (var s = new Setup())
            {
                s.Temp.CreateFile(@"dest\YCBoxMoving\C\SomeApp\other.txt", 1);
                await Assert.ThrowsAsync<MoveException>(() => s.Move());
                Assert.False(Junction.IsJunction(s.Source));
                Assert.True(File.Exists(Path.Combine(s.Target, "other.txt")));
                Assert.True(File.Exists(Path.Combine(s.Source, "settings.json")));
            }
        }

        [Fact]
        public async Task Move_RefusesFolderWithLinksInside()
        {
            using (var s = new Setup())
            {
                var elsewhere = Path.Combine(s.Temp.Path, "elsewhere");
                Directory.CreateDirectory(elsewhere);
                Junction.Create(Path.Combine(s.Source, "link"), elsewhere);
                var error = await Assert.ThrowsAsync<MoveException>(() => s.Move());
                Assert.Contains("链接", error.Message);
                Junction.Remove(Path.Combine(s.Source, "link"));
            }
        }

        [Fact]
        public async Task Repair_AfterAppUpdateReplacedTheLink()
        {
            using (var s = new Setup())
            {
                var record = await s.Move();
                // 模拟软件更新：删掉链接，重新建了普通文件夹并写入新文件
                Junction.Remove(s.Source);
                Directory.CreateDirectory(s.Source);
                File.WriteAllText(Path.Combine(s.Source, "after-update.txt"), "new");
                Assert.Equal(MoveHealth.LinkReplaced, MoveEngine.Inspect(record));

                await MoveEngine.RepairAsync(record, null, CancellationToken.None);
                Assert.Equal(MoveHealth.Ok, MoveEngine.Inspect(record));
                Assert.Equal("new", File.ReadAllText(Path.Combine(s.Target, "after-update.txt")));
                Assert.True(File.Exists(Path.Combine(s.Source, "settings.json")));
            }
        }

        [Fact]
        public async Task Repair_RecreatesMissingLink_AndRestoreFromBackup()
        {
            using (var s = new Setup())
            {
                var record = await s.Move();
                Junction.Remove(s.Source);
                Assert.Equal(MoveHealth.LinkMissing, MoveEngine.Inspect(record));
                await MoveEngine.RepairAsync(record, null, CancellationToken.None);
                Assert.Equal(MoveHealth.Ok, MoveEngine.Inspect(record));

                // 目标盘上的文件没了：用备份恢复
                Directory.Move(s.Target, s.Target + "-gone");
                Assert.Equal(MoveHealth.TargetMissing, MoveEngine.Inspect(record));
                await MoveEngine.RestoreFromBackupAsync(record);
                Assert.Null(Junction.GetTarget(s.Source));
                Assert.True(File.Exists(Path.Combine(s.Source, @"Cache\a.bin")));
            }
        }

        [Fact]
        public async Task DeleteBackup_FreesSpace()
        {
            using (var s = new Setup())
            {
                var record = await s.Move();
                var backup = record.Backup;
                await MoveEngine.DeleteBackupAsync(record);
                Assert.Null(record.Backup);
                Assert.False(Directory.Exists(backup));
                Assert.Equal(MoveHealth.Ok, MoveEngine.Inspect(record));
            }
        }

        /// <summary>
        /// 真的搬一次个人文件夹“音乐”。会改当前用户的设置，所以只在云端的临时测试机上跑（CI=true）。
        /// </summary>
        [Fact]
        public async Task KnownFolder_Music_MoveRepairAndBack()
        {
            if (Environment.GetEnvironmentVariable("CI") != "true")
                return;
            var source = KnownFolders.Music.CurrentPath;
            Assert.NotNull(source);
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "song.txt"), "la");
            using (var temp = new TempDirectory())
            {
                var root = Path.Combine(temp.Path, "YCBoxMoving");
                var target = MoveRules.TargetFor(source, root);
                var record = await MoveEngine.MoveAsync(source, target, root, MoveKind.Personal, KnownFolders.Music, false, null, CancellationToken.None);
                try
                {
                    Assert.Equal(target, KnownFolders.Music.CurrentPath, StringComparer.OrdinalIgnoreCase);
                    // 旧路径留着链接，快速访问等地方不会“位置不可用”
                    Assert.Equal(target, Junction.GetTarget(source), StringComparer.OrdinalIgnoreCase);
                    Assert.Equal("la", File.ReadAllText(Path.Combine(source, "song.txt")));
                    // 新位置显示中文名：desktop.ini + 文件夹只读属性
                    Assert.Contains("LocalizedResourceName", File.ReadAllText(Path.Combine(target, "desktop.ini")));
                    Assert.True((File.GetAttributes(target) & FileAttributes.ReadOnly) != 0);
                    // 备份不再冒充“音乐”
                    Assert.True(record.HasBackup);
                    Assert.True((File.GetAttributes(record.Backup) & (FileAttributes.ReadOnly | FileAttributes.System)) == 0);
                    Assert.Equal(MoveHealth.Ok, MoveEngine.Inspect(record));

                    // 旧版本搬出来的样子：旧路径没有链接 → 提示修复 → 修好
                    Junction.Remove(source);
                    Assert.Equal(MoveHealth.LinkMissing, MoveEngine.Inspect(record));
                    await MoveEngine.RepairAsync(record, null, CancellationToken.None);
                    Assert.Equal(MoveHealth.Ok, MoveEngine.Inspect(record));
                }
                finally
                {
                    await MoveEngine.MoveBackAsync(record, null, CancellationToken.None);
                }
                Assert.Equal(source, KnownFolders.Music.CurrentPath, StringComparer.OrdinalIgnoreCase);
                Assert.Null(Junction.GetTarget(source));
                Assert.Equal("la", File.ReadAllText(Path.Combine(source, "song.txt")));
                Assert.True((File.GetAttributes(source) & FileAttributes.ReadOnly) != 0);
                Assert.False(Directory.Exists(target));
                Assert.False(Directory.Exists(record.Backup));
            }
        }

        [Fact]
        public void Store_And_Settings_RoundTrip()
        {
            using (var temp = new TempDirectory())
            {
                var store = new MoveStore(Path.Combine(temp.Path, "moves.json"));
                Assert.Empty(store.Load());
                var record = new MoveRecord
                {
                    Source = @"C:\Users\a\AppData\Local\X",
                    Target = @"D:\YCBoxMoving\C\Users\a\AppData\Local\X",
                    Kind = MoveKind.Cache,
                    Bytes = 123,
                    MovedAt = new DateTime(2026, 12, 15, 9, 30, 0),
                    KnownFolderId = KnownFolders.Documents.Id.ToString(),
                };
                store.Save(new[] { record });
                store.Save(new[] { record }); // 覆盖已有文件
                var loaded = store.Load().Single();
                Assert.Equal(record.Target, loaded.Target);
                Assert.Equal(MoveKind.Cache, loaded.Kind);
                Assert.Equal(record.MovedAt, loaded.MovedAt);
                Assert.Equal("文档", loaded.Name);

                var settings = new AppSettings(Path.Combine(temp.Path, "settings.ini")) { MoveRoot = @"E:\搬家", DeleteBackupAfterMove = true };
                settings.Save();
                var again = AppSettings.Load(settings.Path);
                Assert.Equal(@"E:\搬家", again.MoveRoot);
                Assert.True(again.DeleteBackupAfterMove);
            }
        }

        [Fact]
        public void Rules_WhatCanBeMoved()
        {
            using (var temp = new TempDirectory())
            {
                var old = MoveRules.Profile;
                MoveRules.Profile = temp.Path;
                try
                {
                    string Dir(string relative)
                    {
                        var path = Path.Combine(temp.Path, relative);
                        Directory.CreateDirectory(path);
                        return path;
                    }

                    Assert.NotNull(MoveRules.Check(Dir("AppData")).Reason);
                    Assert.NotNull(MoveRules.Check(Dir(@"AppData\Local")).Reason);
                    Assert.NotNull(MoveRules.Check(Dir(@"AppData\Roaming\Microsoft\Windows")).Reason);
                    Assert.NotNull(MoveRules.Check(Dir(@"AppData\Local\Packages\App_123")).Reason);
                    Assert.NotNull(MoveRules.Check(Dir(@"AppData\Local\Temp")).Reason);
                    Assert.NotNull(MoveRules.Check(Dir(@"AppData\Local\Programs\Code")).Reason);
                    Assert.NotNull(MoveRules.Check(Dir(@"OneDrive - 公司")).Reason);
                    Assert.NotNull(MoveRules.Check(Dir(@"AppData\Roaming\360se6")).Reason);
                    Assert.NotNull(MoveRules.Check(Dir(@"AppData\Local\Foo" + MoveEngine.BackupSuffix)).Reason);
                    Assert.NotNull(MoveRules.Check(temp.Path).Reason);                       // 整个用户文件夹
                    Assert.NotNull(MoveRules.Check(Path.GetTempPath()).Reason);              // 用户文件夹以外
                    Assert.NotNull(MoveRules.Check(Path.Combine(temp.Path, "missing")).Reason);

                    var data = MoveRules.Check(Dir(@"AppData\Local\JianyingPro"));
                    Assert.True(data.Allowed, data.Reason);
                    Assert.Equal(MoveKind.Data, data.Kind);
                    Assert.Contains("剪映", data.AppAdvice);

                    var cache = MoveRules.Check(Dir(@"AppData\Local\Google\Chrome\User Data\Default\Cache"));
                    Assert.True(cache.Allowed, cache.Reason);
                    Assert.Equal(MoveKind.Cache, cache.Kind);

                    var gradle = MoveRules.Check(Dir(".gradle"));
                    Assert.Equal(MoveKind.Cache, gradle.Kind);
                    Assert.NotNull(gradle.AppAdvice);

                    var wechat = MoveRules.Check(Dir(@"Documents\WeChat Files"));
                    Assert.True(wechat.Allowed, wechat.Reason);
                    Assert.Contains("微信", wechat.AppAdvice);
                }
                finally
                {
                    MoveRules.Profile = old;
                }
            }
        }

        [Fact]
        public void Rules_TargetPathAndRootValidation()
        {
            Assert.Equal(@"D:\YCBoxMoving\C\Users\a\AppData\Local\X", MoveRules.TargetFor(@"C:\Users\a\AppData\Local\X\", @"D:\YCBoxMoving\"));
            Assert.NotNull(MoveRules.ValidateRoot(""));
            Assert.NotNull(MoveRules.ValidateRoot(@"relative\path"));
            Assert.NotNull(MoveRules.ValidateRoot(@"\\server\share\x"));
            Assert.NotNull(MoveRules.ValidateRoot(@"Q:\nowhere"));
            var system = Path.GetPathRoot(Environment.SystemDirectory);
            Assert.NotNull(MoveRules.ValidateRoot(system + "YCBoxMoving"));                               // 系统盘
            Assert.NotNull(MoveRules.ValidateRoot(system + "YCBoxMoving", system + @"Users\a\AppData")); // 同一个盘
        }
    }
}
