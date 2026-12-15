using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentCleaner.Models;
using YCBox.Core.Space;

namespace YCBox.Core.Moving
{
    /// <summary>给用户看的失败原因。抛出前已经把能还原的都还原了。</summary>
    public sealed class MoveException : Exception
    {
        public MoveException(string message) : base(message)
        {
        }
    }

    public sealed class MoveProgress
    {
        public MoveProgress(string step, double? fraction = null)
        {
            Step = step;
            Fraction = fraction;
        }

        public string Step { get; }
        /// <summary>0~1；不知道进度时为 null。</summary>
        public double? Fraction { get; }
    }

    /// <summary>搬家记录现在的状态。</summary>
    public enum MoveHealth
    {
        Ok,
        /// <summary>软件更新时把链接换成了普通文件夹，新文件写回了原来的盘。</summary>
        LinkReplaced,
        /// <summary>原位置的链接不见了，搬过去的文件还在。</summary>
        LinkMissing,
        /// <summary>链接指到了别的地方。</summary>
        LinkWrong,
        /// <summary>搬过去的文件找不到了（硬盘拔了或盘符变了）。</summary>
        TargetMissing,
        /// <summary>个人文件夹的位置被改到了别处 / 原位置已是普通文件夹。</summary>
        Changed,
        /// <summary>两边都没有了（软件可能卸载了）。</summary>
        Gone,
    }

    /// <summary>
    /// 搬家、搬回来、修复。每一步失败都会还原，原来的文件要么在原位置，要么在备份里，不会丢。
    /// 软件数据：先把原文件夹改名成备份（这一步也能检查有没有程序在用），复制、核对，再在原位置建链接。
    /// 个人文件夹：复制、核对后用系统接口改位置，再把旧文件夹改名成备份。
    /// </summary>
    public static class MoveEngine
    {
        public const string BackupSuffix = " (YCBox 搬家备份)";
        private const string ReturningSuffix = " (YCBox 搬回中)";
        private const long SpaceMargin = 256L * 1024 * 1024;
        private static readonly string[] CompatLinks = { "My Music", "My Pictures", "My Videos" };

        public static string FormatBytes(long bytes) => ScanResult.FormatBytes(bytes);

        // ---------------- 搬过去 ----------------

        public static Task<MoveRecord> MoveAsync(string source, string target, string root, MoveKind kind, KnownFolder known, bool deleteBackup,
            IProgress<MoveProgress> progress, CancellationToken token)
        {
            return Task.Run(() => known != null
                ? MoveKnownFolder(source, target, root, known, deleteBackup, progress, token)
                : MoveWithLink(source, target, root, kind, deleteBackup, progress, token), CancellationToken.None);
        }

        private static MoveRecord MoveWithLink(string source, string target, string root, MoveKind kind, bool deleteBackup,
            IProgress<MoveProgress> progress, CancellationToken token)
        {
            source = Path.GetFullPath(source).TrimEnd('\\');
            target = Path.GetFullPath(target).TrimEnd('\\');
            progress?.Report(new MoveProgress("正在统计要搬的文件…"));
            var measure = Measure(source, token);
            if (measure.Links.Count > 0)
                throw new MoveException("里面有目录链接（" + measure.Links[0] + "），为了安全不搬。");
            EnsureSpace(target, measure.Bytes);
            var createdTarget = PrepareTarget(target);

            // 改名成备份：有程序在用里面的文件时会失败，正好用来检查
            progress?.Report(new MoveProgress("正在检查有没有程序在用…"));
            var backup = Unique(source + BackupSuffix);
            try
            {
                Directory.Move(source, backup);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                RemoveTarget(target, createdTarget);
                throw Locked(source, "搬");
            }

            try
            {
                Copy(backup, target, measure.Bytes, false, progress, token);
                progress?.Report(new MoveProgress("正在核对复制过去的文件…"));
                Verify(measure, Measure(target, token));
                CopyFolderLook(backup, target);
                if (Directory.Exists(source) || File.Exists(source))
                    throw new MoveException("搬家时有软件又在原位置建了这个文件夹，已取消。请先关闭这个软件再搬。");
                progress?.Report(new MoveProgress("正在建立链接…"));
                Junction.Create(source, target);
                TestLink(source, target);
            }
            catch (Exception ex)
            {
                var kept = Rollback(source, backup);
                RemoveTarget(target, createdTarget);
                throw Wrap(ex, kept);
            }

            WriteReadme(root);
            var record = new MoveRecord
            {
                Source = source,
                Target = target,
                Root = root,
                Backup = backup,
                Kind = kind,
                Bytes = measure.Bytes,
                Files = measure.Files,
                MovedAt = DateTime.Now,
            };
            if (deleteBackup)
                TryDeleteBackup(record, progress);
            return record;
        }

        private static MoveRecord MoveKnownFolder(string source, string target, string root, KnownFolder known, bool deleteBackup,
            IProgress<MoveProgress> progress, CancellationToken token)
        {
            source = Path.GetFullPath(source).TrimEnd('\\');
            target = Path.GetFullPath(target).TrimEnd('\\');
            progress?.Report(new MoveProgress("正在统计要搬的文件…"));
            var measure = Measure(source, token);
            // 文档里有几个 XP 时代留下的兼容链接（My Music 等），不用搬
            var links = measure.Links.Where(l => !CompatLinks.Contains(Path.GetFileName(l), StringComparer.OrdinalIgnoreCase)).ToList();
            if (links.Count > 0)
                throw new MoveException("里面有目录链接（" + links[0] + "），为了安全不搬。");
            EnsureSpace(target, measure.Bytes);
            var createdTarget = PrepareTarget(target);

            try
            {
                Copy(source, target, measure.Bytes, false, progress, token);
                progress?.Report(new MoveProgress("正在核对复制过去的文件…"));
                try
                {
                    Verify(measure, Measure(target, token));
                }
                catch (MoveException)
                {
                    throw new MoveException("复制期间“" + known.Name + "”里的文件有变化（可能有软件正在下载或保存）。请关闭这些软件后再试。");
                }
                CopyFolderLook(source, target);
                progress?.Report(new MoveProgress("正在修改“" + known.Name + "”的位置…"));
                KnownFolders.SetPath(known.Id, target);
            }
            catch (Exception ex)
            {
                RemoveTarget(target, createdTarget);
                throw Wrap(ex, null);
            }

            KnownFolders.EnsureShellLook(known, target);

            // 旧文件夹改名成备份；改不了（资源管理器正开着）就原样留着，作为备份
            progress?.Report(new MoveProgress("正在整理原来的文件夹…"));
            var backup = Unique(source + BackupSuffix);
            try
            {
                Directory.Move(source, backup);
                KnownFolders.PlainLook(backup);
                // 旧路径留一个链接：快速访问、库和记着旧路径的软件照样能打开，不会提示“位置不可用”
                LinkOldPath(source, target);
            }
            catch (Exception)
            {
                if (!Directory.Exists(source) && Directory.Exists(backup))
                    LinkOldPath(source, target);
                else
                    backup = source;
            }

            WriteReadme(root);
            var record = new MoveRecord
            {
                Source = source,
                Target = target,
                Root = root,
                Backup = backup,
                KnownFolderId = known.Id.ToString(),
                Kind = MoveKind.Personal,
                Bytes = measure.Bytes,
                Files = measure.Files,
                MovedAt = DateTime.Now,
            };
            if (deleteBackup)
                TryDeleteBackup(record, progress);
            return record;
        }

        private static void LinkOldPath(string source, string target)
        {
            try
            {
                if (!Directory.Exists(source) && !File.Exists(source))
                    Junction.Create(source, target);
                KnownFolders.Refresh(source);
            }
            catch (Exception)
            {
                // 建不了链接不影响个人文件夹本身（新位置已经生效）
            }
        }

        // ---------------- 检查 ----------------

        public static MoveHealth Inspect(MoveRecord record)
        {
            try
            {
                if (record.IsKnownFolder)
                {
                    var current = KnownFolders.GetPath(record.KnownId);
                    if (!Same(current, record.Target))
                        return MoveHealth.Changed;
                    if (!Directory.Exists(record.Target))
                        return MoveHealth.TargetMissing;
                    // 旧路径要么还是原来的文件夹（当时没能改名），要么是指向新位置的链接
                    if (Same(record.Backup, record.Source))
                        return MoveHealth.Ok;
                    var old = Junction.GetTarget(record.Source);
                    if (old == null)
                        return Directory.Exists(record.Source) ? MoveHealth.Ok : MoveHealth.LinkMissing;
                    return Same(old, record.Target) ? MoveHealth.Ok : MoveHealth.LinkWrong;
                }

                var link = Junction.GetTarget(record.Source);
                if (link != null)
                {
                    if (!Same(link, record.Target))
                        return MoveHealth.LinkWrong;
                    return Directory.Exists(record.Target) ? MoveHealth.Ok : MoveHealth.TargetMissing;
                }
                var targetExists = Directory.Exists(record.Target);
                if (Directory.Exists(record.Source))
                    return targetExists ? MoveHealth.LinkReplaced : MoveHealth.Changed;
                return targetExists ? MoveHealth.LinkMissing : MoveHealth.Gone;
            }
            catch (Exception)
            {
                return MoveHealth.TargetMissing;
            }
        }

        // ---------------- 搬回来 ----------------

        public static Task MoveBackAsync(MoveRecord record, IProgress<MoveProgress> progress, CancellationToken token) =>
            Task.Run(() => MoveBack(record, progress, token), CancellationToken.None);

        private static void MoveBack(MoveRecord record, IProgress<MoveProgress> progress, CancellationToken token)
        {
            if (Inspect(record) != MoveHealth.Ok)
                throw new MoveException("现在的状态不能直接搬回来，请先修复。");
            var source = record.Source;
            var target = record.Target;

            progress?.Report(new MoveProgress("正在统计要搬回的文件…"));
            var measure = Measure(target, token);
            EnsureSpace(source, measure.Bytes - (record.HasBackup ? DirectorySize(record.Backup) : 0));
            progress?.Report(new MoveProgress("正在检查有没有程序在用…"));
            CheckNotLocked(target, "搬回来");

            var temp = Unique(source + ReturningSuffix);
            try
            {
                Copy(target, temp, measure.Bytes, false, progress, token);
                progress?.Report(new MoveProgress("正在核对…"));
                Verify(measure, Measure(temp, token));
                CopyFolderLook(target, temp);
            }
            catch (Exception ex)
            {
                DeleteQuietly(temp);
                throw Wrap(ex, null);
            }

            progress?.Report(new MoveProgress("正在恢复原来的位置…"));
            if (record.IsKnownFolder)
            {
                if (Junction.IsJunction(source))
                    Junction.Remove(source);
                // 原位置可能还留着旧文件夹（当时没能改名）：它是过时的备份
                if (Directory.Exists(source))
                {
                    if (Same(record.Backup, source) || IsEmptyDirectory(source))
                        Delete(source);
                    else
                    {
                        DeleteQuietly(temp);
                        throw new MoveException("原来的位置已经有一个“" + Path.GetFileName(source) + "”文件夹，里面有文件。请先处理它再搬回来。");
                    }
                }
                Directory.Move(temp, source);
                KnownFolders.SetPath(record.KnownId, source);
                var known = KnownFolders.ById(record.KnownId);
                if (known != null)
                    KnownFolders.EnsureShellLook(known, source);
            }
            else
            {
                Junction.Remove(source);
                try
                {
                    Directory.Move(temp, source);
                }
                catch (Exception)
                {
                    Junction.Create(source, target);
                    DeleteQuietly(temp);
                    throw Locked(source, "搬回来");
                }
            }

            progress?.Report(new MoveProgress("正在删除其他盘上的文件…"));
            DeleteQuietly(target);
            RemoveEmptyParents(target, record.Root);
            if (record.HasBackup && !Same(record.Backup, source))
                DeleteQuietly(record.Backup);
        }

        // ---------------- 修复 ----------------

        public static Task RepairAsync(MoveRecord record, IProgress<MoveProgress> progress, CancellationToken token) =>
            Task.Run(() => Repair(record, progress, token), CancellationToken.None);

        private static void Repair(MoveRecord record, IProgress<MoveProgress> progress, CancellationToken token)
        {
            switch (Inspect(record))
            {
                case MoveHealth.LinkMissing:
                    Directory.CreateDirectory(Path.GetDirectoryName(record.Source));
                    Junction.Create(record.Source, record.Target);
                    if (record.IsKnownFolder)
                    {
                        // 早期版本搬的个人文件夹：补上中文名，备份不再冒充原文件夹
                        var folder = KnownFolders.ById(record.KnownId);
                        if (folder != null)
                            KnownFolders.EnsureShellLook(folder, record.Target);
                        if (record.HasBackup)
                            KnownFolders.PlainLook(record.Backup);
                        KnownFolders.Refresh(record.Source);
                    }
                    break;
                case MoveHealth.LinkWrong:
                    Junction.Remove(record.Source);
                    Junction.Create(record.Source, record.Target);
                    break;
                case MoveHealth.LinkReplaced:
                    // 软件更新后又在原位置写了文件：把新文件并过去（只复制更新的），再换回链接
                    progress?.Report(new MoveProgress("正在检查有没有程序在用…"));
                    CheckNotLocked(record.Source, "修复");
                    var measure = Measure(record.Source, token);
                    EnsureSpace(record.Target, measure.Bytes);
                    Copy(record.Source, record.Target, measure.Bytes, true, progress, token);
                    progress?.Report(new MoveProgress("正在换回链接…"));
                    var hold = Unique(record.Source + " (YCBox 修复中)");
                    try
                    {
                        Directory.Move(record.Source, hold);
                    }
                    catch (Exception)
                    {
                        throw Locked(record.Source, "修复");
                    }
                    try
                    {
                        Junction.Create(record.Source, record.Target);
                    }
                    catch (Exception ex)
                    {
                        Directory.Move(hold, record.Source);
                        throw Wrap(ex, null);
                    }
                    DeleteQuietly(hold);
                    break;
                case MoveHealth.Ok:
                    break;
                default:
                    throw new MoveException("这种情况没法自动修复。");
            }
        }

        /// <summary>搬过去的文件找不到了，用原位置的备份恢复。</summary>
        public static Task RestoreFromBackupAsync(MoveRecord record) => Task.Run(() =>
        {
            if (!record.HasBackup)
                throw new MoveException("备份已经删除了，没法恢复。");
            if (Same(record.Backup, record.Source))
            {
                if (record.IsKnownFolder)
                    KnownFolders.SetPath(record.KnownId, record.Source);
                return;
            }
            if (Junction.IsJunction(record.Source))
                Junction.Remove(record.Source);
            if (Directory.Exists(record.Source))
            {
                if (!IsEmptyDirectory(record.Source))
                    throw new MoveException("原来的位置已经有文件夹了，没法用备份覆盖。备份在：" + record.Backup);
                Directory.Delete(record.Source);
            }
            try
            {
                Directory.Move(record.Backup, record.Source);
            }
            catch (Exception)
            {
                throw Locked(record.Backup, "恢复");
            }
            if (record.IsKnownFolder)
            {
                KnownFolders.SetPath(record.KnownId, record.Source);
                var known = KnownFolders.ById(record.KnownId);
                if (known != null)
                    KnownFolders.EnsureShellLook(known, record.Source);
            }
        });

        /// <summary>删除原位置的备份，腾出空间。</summary>
        public static Task DeleteBackupAsync(MoveRecord record) => Task.Run(() =>
        {
            if (!record.HasBackup)
                return;
            if (!record.IsKnownFolder || !Same(record.Backup, record.Source))
            {
                // 备份必须不是链接、也不是现在正在用的位置
                if (Junction.IsJunction(record.Backup) || Same(record.Backup, record.Target))
                    throw new MoveException("这不是备份文件夹，没有删除。");
            }
            Delete(record.Backup);
            record.Backup = null;
        });

        // ---------------- 工具 ----------------

        internal sealed class Measurement
        {
            public long Files;
            public long Bytes;
            public List<string> Links = new List<string>();
        }

        internal static Measurement Measure(string folder, CancellationToken token)
        {
            var result = SpaceScanner.Scan(folder, null, token, new SpaceScanOptions { SmallFileThreshold = 1024 * 1024, AllowFast = false });
            if (result.DeniedFolders > 0)
                throw new MoveException("有 " + result.DeniedFolders + " 个文件夹没有权限读取，没法完整搬走。");
            var measure = new Measurement { Files = result.Root.FileCount, Bytes = result.Root.Size };
            foreach (var node in result.Root.Descendants())
            {
                if (node.IsLink)
                    measure.Links.Add(node.FullPath);
            }
            return measure;
        }

        private static long DirectorySize(string folder)
        {
            try
            {
                return SpaceScanner.Scan(folder, null, CancellationToken.None, new SpaceScanOptions { SmallFileThreshold = 1024 * 1024, AllowFast = false }).Root.Size;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static void Verify(Measurement before, Measurement after)
        {
            if (before.Files != after.Files || before.Bytes != after.Bytes)
                throw new MoveException("核对没通过：复制过去的是 " + after.Files.ToString("N0") + " 个文件、" + FormatBytes(after.Bytes)
                                        + "，原来是 " + before.Files.ToString("N0") + " 个文件、" + FormatBytes(before.Bytes) + "。");
        }

        private static void EnsureSpace(string path, long bytes)
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            var free = new DriveInfo(root).AvailableFreeSpace;
            if (free < bytes + SpaceMargin)
                throw new MoveException(root.TrimEnd('\\') + " 盘空间不够：需要 " + FormatBytes(bytes + SpaceMargin) + "，只剩 " + FormatBytes(free) + "。");
        }

        /// <summary>建好目标文件夹并让当前用户有完全控制权限（文件会继承它）。返回是不是新建的。</summary>
        private static bool PrepareTarget(string target)
        {
            if (Directory.Exists(target))
            {
                if (!IsEmptyDirectory(target))
                    throw new MoveException("目标位置已经有同名文件夹，而且里面有文件：" + target + "。请先处理它，或者在设置里换一个目标文件夹。");
                GrantCurrentUser(target);
                return false;
            }
            Directory.CreateDirectory(target);
            GrantCurrentUser(target);
            return true;
        }

        private static void GrantCurrentUser(string folder)
        {
            try
            {
                var user = WindowsIdentity.GetCurrent().User;
                if (user == null)
                    return;
                var security = Directory.GetAccessControl(folder);
                security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                Directory.SetAccessControl(folder, security);
            }
            catch (Exception)
            {
                // 磁盘默认权限通常已经够用
            }
        }

        private static void RemoveTarget(string target, bool created)
        {
            if (!Directory.Exists(target) || Junction.IsJunction(target))
                return;
            if (created)
                DeleteQuietly(target);
            else
            {
                // 原本就有的空文件夹：只清空
                try
                {
                    foreach (var entry in Directory.EnumerateFileSystemEntries(target))
                        DeleteQuietly(entry);
                }
                catch (Exception)
                {
                    // 忽略
                }
            }
        }

        private static void Copy(string from, string to, long total, bool merge, IProgress<MoveProgress> progress, CancellationToken token)
        {
            var text = merge ? "正在把新文件并过去…" : "正在复制";
            progress?.Report(new MoveProgress(text + (merge ? "" : "…"), total > 0 ? 0 : (double?)null));
            var last = DateTime.MinValue;
            RoboCopy.Run(from, to, merge, copied =>
            {
                if (progress == null || total <= 0 || (DateTime.UtcNow - last).TotalMilliseconds < 150)
                    return;
                last = DateTime.UtcNow;
                var fraction = Math.Min(1.0, copied / (double)total);
                progress.Report(new MoveProgress(merge ? text : "正在复制 " + FormatBytes(copied) + " / " + FormatBytes(total), fraction));
            }, token);
        }

        /// <summary>文件夹自己的属性（只读 / 系统属性决定 desktop.ini 里的中文名和图标能不能生效）。</summary>
        private static void CopyFolderLook(string from, string to)
        {
            try
            {
                var attributes = File.GetAttributes(from) & (FileAttributes.ReadOnly | FileAttributes.System | FileAttributes.Hidden);
                if (attributes != 0)
                    File.SetAttributes(to, File.GetAttributes(to) | attributes);
            }
            catch (Exception)
            {
                // 只影响显示
            }
        }

        /// <summary>通过链接写一个文件，确认真的写到了新位置。</summary>
        private static void TestLink(string link, string target)
        {
            var name = ".ycbox-link-test-" + Guid.NewGuid().ToString("N") + ".tmp";
            var through = Path.Combine(link, name);
            File.WriteAllText(through, "test");
            try
            {
                if (!File.Exists(Path.Combine(target, name)))
                    throw new MoveException("链接建好了，但写进去的文件没有出现在新位置，已取消。");
            }
            finally
            {
                File.Delete(through);
            }
        }

        /// <summary>还原：删掉建了一半的链接，把备份改回原名。返回原文件现在在哪（没能还原时是备份路径）。</summary>
        private static string Rollback(string source, string backup)
        {
            try
            {
                if (Junction.IsJunction(source))
                    Junction.Remove(source);
                if (!Directory.Exists(source) && !File.Exists(source))
                {
                    Directory.Move(backup, source);
                    return null;
                }
                if (IsEmptyDirectory(source))
                {
                    Directory.Delete(source);
                    Directory.Move(backup, source);
                    return null;
                }
            }
            catch (Exception)
            {
                // 还原失败，告诉用户文件在哪
            }
            return backup;
        }

        private static Exception Wrap(Exception ex, string keptAt)
        {
            var tail = keptAt == null ? "" : "\n原来的文件都在：" + keptAt;
            if (ex is OperationCanceledException)
                return new MoveException("已取消，" + (keptAt == null ? "文件没有变化。" : "原来的文件没有丢。") + tail);
            if (ex is MoveException)
                return new MoveException(ex.Message + tail);
            return new MoveException("出错了：" + ex.Message + (keptAt == null ? "\n已经还原，文件没有变化。" : tail));
        }

        private static void CheckNotLocked(string folder, string action)
        {
            var probe = Unique(folder + " (YCBox 检查)");
            try
            {
                Directory.Move(folder, probe);
            }
            catch (Exception)
            {
                throw Locked(folder, action);
            }
            Directory.Move(probe, folder);
        }

        private static MoveException Locked(string folder, string action)
        {
            var apps = FileLocks.WhoIsUsing(folder);
            var who = apps.Count == 0
                ? "有程序正在使用这个文件夹里的文件。"
                : "这些程序正在使用这个文件夹：" + string.Join("、", apps.Take(5)) + (apps.Count > 5 ? " 等" : "") + "。";
            return new MoveException(who + "请先关闭它们（包括右下角托盘里的图标）再" + action + "。文件没有变化。");
        }

        private static void TryDeleteBackup(MoveRecord record, IProgress<MoveProgress> progress)
        {
            progress?.Report(new MoveProgress("正在删除原位置的备份…"));
            try
            {
                Delete(record.Backup);
                record.Backup = null;
            }
            catch (Exception)
            {
                // 留着，稍后在搬家页删除
            }
        }

        private static void Delete(string path)
        {
            var result = SpaceDeleter.DeletePermanently(path);
            if (!result.Completed)
                throw new MoveException("有 " + Math.Max(1, result.Failed) + " 个文件没删掉（可能正在使用）。" + result.FirstError);
        }

        private static void DeleteQuietly(string path)
        {
            try
            {
                SpaceDeleter.DeletePermanently(path);
            }
            catch (Exception)
            {
                // 尽力而为
            }
        }

        private static void RemoveEmptyParents(string path, string stopAt)
        {
            var stop = string.IsNullOrEmpty(stopAt) ? null : Path.GetFullPath(stopAt).TrimEnd('\\');
            var dir = Path.GetDirectoryName(path);
            while (!string.IsNullOrEmpty(dir) && Path.GetPathRoot(dir) != dir && !Same(dir, stop))
            {
                if (!IsEmptyDirectory(dir))
                    break;
                try
                {
                    Directory.Delete(dir);
                }
                catch (Exception)
                {
                    break;
                }
                dir = Path.GetDirectoryName(dir);
            }
        }

        private static bool IsEmptyDirectory(string path)
        {
            try
            {
                return Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any();
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string Unique(string path)
        {
            var candidate = path;
            for (var i = 2; Directory.Exists(candidate) || File.Exists(candidate); i++)
                candidate = path.EndsWith(")", StringComparison.Ordinal) ? path.Substring(0, path.Length - 1) + " " + i + ")" : path + " " + i;
            return candidate;
        }

        private static bool Same(string a, string b) =>
            a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        private static void WriteReadme(string root)
        {
            if (string.IsNullOrEmpty(root))
                return;
            try
            {
                var file = Path.Combine(root, "请先看我 - YCBox 搬家说明.txt");
                if (File.Exists(file))
                    return;
                File.WriteAllText(file,
                    "这里是 YCBox“搬家”功能搬过来的文件。\r\n\r\n" +
                    "原来的位置留有链接（或者个人文件夹的位置已改到这里），软件仍在使用这些文件。\r\n" +
                    "请不要直接删除、移动或改名这里的文件夹，否则对应的软件会出问题。\r\n\r\n" +
                    "不需要了的话，请在 YCBox 的“搬家”页点“搬回来”。\r\n", new UTF8Encoding(true));
            }
            catch (Exception)
            {
                // 只是说明文件
            }
        }
    }
}
