using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using YCBox.App.Infrastructure;
using YCBox.Core;
using YCBox.Core.Moving;
using YCBox.Core.Space;

namespace YCBox.App.ViewModels
{
    /// <summary>“搬家”页上的一个个人文件夹。</summary>
    public sealed class PersonalFolderItem : ObservableObject
    {
        private string _sizeText = "正在计算…";

        public PersonalFolderItem(KnownFolder folder, string path)
        {
            Folder = folder;
            Path = path;
        }

        public KnownFolder Folder { get; }
        public string Name => Folder.Name;
        public string Path { get; }
        public long Bytes { get; set; } = -1;

        public string SizeText
        {
            get => _sizeText;
            set => SetProperty(ref _sizeText, value);
        }

        /// <summary>不能搬时说明原因或现状（例如已经搬过了）。</summary>
        public string StatusText { get; set; }
        public bool HasStatus => !string.IsNullOrEmpty(StatusText);
        public bool CanMove { get; set; }
        public string ActionText { get; set; }
    }

    /// <summary>“搬家”页上的一条搬家记录。</summary>
    public sealed class MoveRecordItem
    {
        private readonly bool _hasBackup;


        public MoveRecordItem(MoveRecord record, MoveHealth health, bool? hasBackup = null)
        {
            Record = record;
            Health = health;
            _hasBackup = hasBackup ?? record.HasBackup;
        }

        public MoveRecord Record { get; }
        public MoveHealth Health { get; }
        public string Name => Record.Name;
        public string KindLabel => MoveRules.KindLabel(Record.Kind);
        public string FromText => Record.Source;
        public string ToText => Record.Target;
        public string SizeText => MoveEngine.FormatBytes(Record.Bytes);
        public string DateText => Record.MovedAt.ToString("yyyy-MM-dd HH:mm") + " 搬过去";
        public bool IsProblem => Health != MoveHealth.Ok;
        public bool IsOk => Health == MoveHealth.Ok;

        public string StatusText
        {
            get
            {
                var drive = MovingViewModel.DriveOf(Record.Target);
                switch (Health)
                {
                    case MoveHealth.Ok: return "正常";
                    case MoveHealth.LinkReplaced: return "软件更新时重建了原来的文件夹，新文件写回了 " + MovingViewModel.DriveOf(Record.Source) + " 盘。点“修复”把新文件并过去。";
                    case MoveHealth.LinkMissing when Record.IsKnownFolder:
                        return "旧位置 " + Record.Source + " 打不开了（快速访问等地方会提示“位置不可用”）。点“修复”在旧位置建一个通往新位置的链接。";
                    case MoveHealth.LinkMissing: return "原位置的链接不见了，文件还在 " + drive + " 盘。点“修复”重新建立链接。";
                    case MoveHealth.LinkWrong: return "原位置的链接指到了别的地方。点“修复”改回来。";
                    case MoveHealth.TargetMissing:
                        return drive + " 盘上的文件找不到了。如果是移动硬盘没插好或盘符变了，先处理好再重开 YCBox"
                               + (_hasBackup ? "；确实没了的话可以用原位置的备份恢复。" : "。");
                    case MoveHealth.Changed:
                        return Record.IsKnownFolder ? "这个文件夹的位置已经被改到别处，YCBox 不再管理，可以移除这条记录。"
                            : "原位置现在是普通文件夹，" + drive + " 盘上的也不在了，可以移除这条记录。";
                    default: return "两边都没有了（软件可能已经卸载），可以移除这条记录。";
                }
            }
        }

        public string BackupText => _hasBackup && IsOk
            ? "原位置还留着备份，约 " + SizeText + "。确认软件正常后删除，C 盘才会腾出空间。"
            : null;
        public bool HasBackupText => BackupText != null;

        public bool CanMoveBack => Health == MoveHealth.Ok;
        public bool CanDeleteBackup => Health == MoveHealth.Ok && _hasBackup;
        public bool CanRepair => Health == MoveHealth.LinkReplaced || Health == MoveHealth.LinkMissing || Health == MoveHealth.LinkWrong;
        public bool CanRestore => Health == MoveHealth.TargetMissing && _hasBackup;
        public bool CanForget => Health == MoveHealth.Changed || Health == MoveHealth.Gone || Health == MoveHealth.TargetMissing;
        public bool CanOpen => Health == MoveHealth.Ok;

        /// <summary>需要用户处理（能修复或能恢复）。</summary>
        public bool NeedsAttention => CanRepair || Health == MoveHealth.TargetMissing;
    }

    public enum MoveDialogStage
    {
        None,
        Confirm,
        Working,
        Result,
    }

    /// <summary>
    /// “搬家”页：个人文件夹、搬家记录，以及搬家 / 搬回 / 修复时的对话框。
    /// 每次启动检查一遍记录，被软件更新冲掉的链接会提示修复。
    /// </summary>
    public sealed class MovingViewModel : ObservableObject
    {
        private readonly AppSettings _settings;
        private readonly MoveStore _store;
        private List<MoveRecord> _records = new List<MoveRecord>();
        private bool _sizesLoaded;
        private bool _preview;

        private MoveDialogStage _stage;
        private string _dialogTitle, _dialogFrom, _dialogTo, _dialogSize, _dialogKind, _dialogExplain, _dialogAdvice, _dialogError;
        private string _confirmText, _workText, _resultTitle, _resultText;
        private bool _showBackupOption, _deleteBackupChoice, _confirmIsWarning, _resultIsError, _workUnknown = true, _canStop;
        private double _workValue;
        private Func<IProgress<MoveProgress>, CancellationToken, Task<string>> _pending;
        private string _workTitle;
        private CancellationTokenSource _cts;

        public MovingViewModel(AppSettings settings, MoveStore store = null)
        {
            _settings = settings;
            _store = store ?? new MoveStore();

            ConfirmCommand = new AsyncCommand(RunPendingAsync, () => _stage == MoveDialogStage.Confirm && DialogError == null);
            CancelCommand = new AsyncCommand(() => { Cancel(); return Task.CompletedTask; }, () => _stage != MoveDialogStage.Working || _canStop);
            CloseCommand = new AsyncCommand(() => { Stage = MoveDialogStage.None; return Task.CompletedTask; });
            ChangeRootCommand = new AsyncCommand(() => { OpenSettingsRequested?.Invoke(this, EventArgs.Empty); return Task.CompletedTask; });
            MovePersonalCommand = new RelayCommand(p => PlanPersonal(p as PersonalFolderItem), p => (p as PersonalFolderItem)?.CanMove == true && !IsDialogOpen);
            MoveBackCommand = new RelayCommand(p => PlanMoveBack((MoveRecordItem)p), p => p is MoveRecordItem i && i.CanMoveBack);
            RepairCommand = new RelayCommand(p => PlanRepair((MoveRecordItem)p), p => p is MoveRecordItem i && i.CanRepair);
            RestoreCommand = new RelayCommand(p => PlanRestore((MoveRecordItem)p), p => p is MoveRecordItem i && i.CanRestore);
            ForgetCommand = new RelayCommand(p => PlanForget((MoveRecordItem)p), p => p is MoveRecordItem);
            DeleteBackupCommand = new RelayCommand(p => PlanDeleteBackup((MoveRecordItem)p), p => p is MoveRecordItem i && i.CanDeleteBackup);
            OpenCommand = new RelayCommand(p => Open(((MoveRecordItem)p).Record.Target), p => p is MoveRecordItem i && i.CanOpen);
        }

        public ObservableCollection<PersonalFolderItem> Personal { get; } = new ObservableCollection<PersonalFolderItem>();
        public ObservableCollection<MoveRecordItem> Records { get; } = new ObservableCollection<MoveRecordItem>();

        public AsyncCommand ConfirmCommand { get; }
        public AsyncCommand CancelCommand { get; }
        public AsyncCommand CloseCommand { get; }
        public AsyncCommand ChangeRootCommand { get; }
        public RelayCommand MovePersonalCommand { get; }
        public RelayCommand MoveBackCommand { get; }
        public RelayCommand RepairCommand { get; }
        public RelayCommand RestoreCommand { get; }
        public RelayCommand ForgetCommand { get; }
        public RelayCommand DeleteBackupCommand { get; }
        public RelayCommand OpenCommand { get; }

        /// <summary>磁盘空间变了（顶部余额要刷新）。</summary>
        public event EventHandler DiskChanged;
        /// <summary>点了“更改位置”。</summary>
        public event EventHandler OpenSettingsRequested;

        // ---------------- 页面 ----------------

        public int ProblemCount => Records.Count(r => r.NeedsAttention);
        public bool HasProblems => ProblemCount > 0;
        public string TabText => ProblemCount > 0 ? "搬家 · " + ProblemCount : "搬家";
        public string ProblemText => ProblemCount + " 项搬家需要处理：多半是软件更新时把链接换掉了。见下方“搬家记录”。";
        public bool HasRecords => Records.Count > 0;

        public string Root => _settings.EffectiveMoveRoot;
        public string RootText => Root ?? "没有可以搬去的硬盘";
        public string RootError => Root == null
            ? "这台电脑上没有找到系统盘以外的 NTFS 硬盘。可以在设置里指定一个文件夹。"
            : MoveRules.ValidateRoot(Root);
        public bool HasRootError => RootError != null;

        /// <summary>启动时调用：读记录并检查每一项的状态（很快）。</summary>
        public void Reload()
        {
            if (_preview)
                return;
            _records = _store.Load();
            Rebuild();
        }

        /// <summary>打开“搬家”页时调用：再检查一遍，并在后台计算个人文件夹大小。</summary>
        public void OnShown()
        {
            if (_preview)
                return;
            Reload();
            if (_sizesLoaded)
                return;
            _sizesLoaded = true;
            foreach (var item in Personal.Where(p => p.CanMove).ToList())
            {
                var target = item;
                Task.Run(() =>
                {
                    try
                    {
                        return SpaceScanner.Scan(target.Path, null, CancellationToken.None,
                            new SpaceScanOptions { SmallFileThreshold = 1024 * 1024, AllowFast = false }).Root.Size;
                    }
                    catch (Exception)
                    {
                        return -1L;
                    }
                }).ContinueWith(t =>
                {
                    target.Bytes = t.Result;
                    target.SizeText = t.Result < 0 ? "" : MoveEngine.FormatBytes(t.Result);
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
        }

        public void SettingsChanged()
        {
            if (_preview)
                return;
            Rebuild();
            // 搬家确认框开着时（从里面点了“更改位置”），按新位置重新算一遍
            if (IsConfirm && _replan != null)
            {
                var replan = _replan;
                Stage = MoveDialogStage.None;
                replan();
            }
        }

        private Action _replan;

        private void Rebuild()
        {
            Records.Clear();
            foreach (var record in _records.OrderByDescending(r => r.MovedAt))
                Records.Add(new MoveRecordItem(record, MoveEngine.Inspect(record)));

            var sizes = Personal.ToDictionary(p => p.Folder.Id, p => p);
            Personal.Clear();
            var system = SystemRoot();
            var rootLetter = DriveOf(Root);
            foreach (var folder in KnownFolders.All)
            {
                var path = folder.CurrentPath;
                if (path == null)
                    continue;
                var item = new PersonalFolderItem(folder, path);
                if (sizes.TryGetValue(folder.Id, out var old) && old.Path == path)
                {
                    item.Bytes = old.Bytes;
                    item.SizeText = old.SizeText;
                }
                var record = _records.FirstOrDefault(r => r.IsKnownFolder && r.KnownId == folder.Id);
                if (record != null && string.Equals(record.Target, path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    item.StatusText = "已搬到 " + record.Target + "，在下方“搬家记录”里管理。";
                    item.SizeText = "";
                }
                else if (!string.Equals(Path.GetPathRoot(path), system, StringComparison.OrdinalIgnoreCase))
                {
                    item.StatusText = "已经在 " + DriveOf(path) + " 盘，不占系统盘。";
                    item.SizeText = "";
                }
                else
                {
                    item.CanMove = RootError == null;
                    item.ActionText = rootLetter == null ? "搬到其他盘" : "搬到 " + rootLetter + " 盘";
                }
                Personal.Add(item);
            }
            RaisePage();
        }

        private void RaisePage()
        {
            OnPropertyChanged(nameof(ProblemCount));
            OnPropertyChanged(nameof(HasProblems));
            OnPropertyChanged(nameof(TabText));
            OnPropertyChanged(nameof(ProblemText));
            OnPropertyChanged(nameof(HasRecords));
            OnPropertyChanged(nameof(Root));
            OnPropertyChanged(nameof(RootText));
            OnPropertyChanged(nameof(RootError));
            OnPropertyChanged(nameof(HasRootError));
        }

        /// <summary>空间分析等其他地方要知道这个路径是不是搬家相关、不能删的。</summary>
        public string BlockReasonFor(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            var full = path.TrimEnd('\\');
            foreach (var record in _records)
            {
                if (Same(full, record.Source))
                    return "这是搬家留下的链接，删掉后软件会找不到文件。要恢复原样请在“搬家”页点“搬回来”。";
                if (Same(full, record.Target) || IsUnder(full, record.Target))
                    return "这是搬家搬过来的文件，软件还在用。要恢复原样请在“搬家”页点“搬回来”。";
                if (IsUnder(record.Target, full))
                    return "这里面有搬家搬过来的文件，软件还在用。";
            }
            return null;
        }

        // ---------------- 发起操作 ----------------

        public MoveCheck Check(string path) => MoveRules.Check(path);

        /// <summary>从空间分析右键或个人文件夹发起搬家。<paramref name="bytes"/> 不知道时传 -1。</summary>
        public void PlanMove(string path, long bytes, long files, Action afterSuccess)
        {
            if (IsDialogOpen)
                return;
            var check = MoveRules.Check(path);
            var replan = (Action)(() => PlanMove(path, bytes, files, afterSuccess));
            var root = Root;
            var source = path.TrimEnd('\\');
            var name = check.Known?.Name ?? Path.GetFileName(source);
            var target = root == null ? null : MoveRules.TargetFor(source, root);
            string error = check.Reason;
            if (error == null)
                error = root == null ? RootError : MoveRules.ValidateRoot(root, source);
            if (error == null && bytes >= 0)
            {
                try
                {
                    var free = new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace;
                    if (free < bytes + 256L * 1024 * 1024)
                        error = DriveOf(root) + " 盘空间不够：需要约 " + MoveEngine.FormatBytes(bytes) + "，只剩 " + MoveEngine.FormatBytes(free) + "。";
                }
                catch (Exception)
                {
                    // 搬的时候还会再查一次
                }
            }

            var explain = check.Explain + (check.Kind == MoveKind.Personal
                ? "搬完后，已经打开的资源管理器窗口要重新打开才会显示新位置。"
                : "搬之前请先关闭正在使用它的软件。");
            ShowConfirm("把“" + name + "”搬到 " + (DriveOf(root) ?? "其他") + " 盘？", source, target,
                bytes < 0 ? null : MoveEngine.FormatBytes(bytes) + (files > 0 ? "，" + files.ToString("N0") + " 个文件" : ""),
                check.Allowed ? check.KindLabel : null, explain, check.AppAdvice, error, "开始搬家", false, true);

            var deleteBackup = _settings.DeleteBackupAfterMove;
            DeleteBackupChoice = deleteBackup;
            _workTitle = "正在搬“" + name + "”";
            _pending = async (progress, token) =>
            {
                var record = await MoveEngine.MoveAsync(source, target, root, check.Kind, check.Known, DeleteBackupChoice, progress, token);
                _records.Add(record);
                SaveRecords();
                afterSuccess?.Invoke();
                ResultTitle = "搬好了";
                return "“" + name + "”已经搬到 " + target + "。\n"
                       + (record.Backup != null
                           ? "原来的文件改名留在原位置作为备份（" + MoveEngine.FormatBytes(record.Bytes) + "）。确认软件用着正常后，到“搬家”页删除备份，C 盘才会腾出空间。"
                           : "C 盘腾出了约 " + MoveEngine.FormatBytes(record.Bytes) + "。");
            };
            _canStop = true;
            _replan = replan;
        }

        private void PlanPersonal(PersonalFolderItem item)
        {
            if (item == null)
                return;
            PlanMove(item.Path, item.Bytes, 0, null);
        }

        private void PlanMoveBack(MoveRecordItem item)
        {
            var record = item.Record;
            ShowConfirm("把“" + record.Name + "”搬回原来的位置？", record.Target, record.Source, item.SizeText, null,
                "会把文件复制回 " + record.Source + "，核对无误后删除 " + DriveOf(record.Target) + " 盘上的这份"
                + (record.HasBackup ? "，并删除原位置的旧备份" : "") + "。需要 " + DriveOf(record.Source) + " 盘有足够的空间。"
                + "搬之前请先关闭正在使用它的软件。", null, null, "搬回来", false, false);
            _workTitle = "正在把“" + record.Name + "”搬回来";
            _canStop = true;
            _pending = async (progress, token) =>
            {
                await MoveEngine.MoveBackAsync(record, progress, token);
                _records.Remove(record);
                SaveRecords();
                ResultTitle = "搬回来了";
                return "“" + record.Name + "”已经回到 " + record.Source + "。";
            };
        }

        private void PlanRepair(MoveRecordItem item)
        {
            var record = item.Record;
            string explain;
            switch (item.Health)
            {
                case MoveHealth.LinkReplaced:
                    explain = "软件更新时在原位置重新建了文件夹，之后的新文件写回了 " + DriveOf(record.Source) + " 盘。修复会把这些新文件并到 "
                              + DriveOf(record.Target) + " 盘（只复制更新的），再换回链接。修复前请先关闭这个软件。";
                    break;
                case MoveHealth.LinkMissing:
                    explain = "原位置的链接不见了，文件还在 " + record.Target + "。修复会重新建立链接，软件就能找到文件了。";
                    break;
                default:
                    explain = "原位置的链接指到了别的地方。修复会把它改回 " + record.Target + "。";
                    break;
            }
            ShowConfirm("修复“" + record.Name + "”？", record.Source, record.Target, null, null, explain, null, null, "修复", false, false);
            _workTitle = "正在修复“" + record.Name + "”";
            _canStop = item.Health == MoveHealth.LinkReplaced;
            _pending = async (progress, token) =>
            {
                await MoveEngine.RepairAsync(record, progress, token);
                ResultTitle = "修复好了";
                return "“" + record.Name + "”的链接已经恢复，软件会继续使用 " + record.Target + " 里的文件。";
            };
        }

        private void PlanRestore(MoveRecordItem item)
        {
            var record = item.Record;
            ShowConfirm("用备份恢复“" + record.Name + "”？", record.Backup, record.Source, null, null,
                "会把原位置的备份改回原来的名字，软件就能继续用。备份是搬家当时的文件，之后的改动保存在 " + DriveOf(record.Target)
                + " 盘上，恢复后找不回来。如果只是移动硬盘没插好或盘符变了，先别恢复，处理好后重开 YCBox 再看。",
                null, null, "用备份恢复", true, false);
            _workTitle = "正在恢复“" + record.Name + "”";
            _canStop = false;
            _pending = async (progress, token) =>
            {
                await MoveEngine.RestoreFromBackupAsync(record);
                _records.Remove(record);
                SaveRecords();
                ResultTitle = "恢复好了";
                return "“" + record.Name + "”已经用备份恢复到 " + record.Source + "。";
            };
        }

        private void PlanForget(MoveRecordItem item)
        {
            var record = item.Record;
            ShowConfirm("移除“" + record.Name + "”的记录？", null, null, null, null,
                "只删除 YCBox 里的这条记录，不动任何文件。" + (record.HasBackup ? "原位置的备份还在：" + record.Backup + "，不需要的话可以自己删除。" : ""),
                null, null, "移除记录", false, false);
            _workTitle = "正在移除记录";
            _canStop = false;
            _pending = (progress, token) =>
            {
                _records.Remove(record);
                SaveRecords();
                ResultTitle = "记录已移除";
                return Task.FromResult("“" + record.Name + "”的搬家记录已移除。");
            };
        }

        private void PlanDeleteBackup(MoveRecordItem item)
        {
            var record = item.Record;
            ShowConfirm("删除“" + record.Name + "”的备份？", record.Backup, null, item.SizeText, null,
                "删除后 " + DriveOf(record.Source) + " 盘腾出约 " + item.SizeText + "，之后就不能再用备份恢复了。请先确认软件用着正常。",
                null, null, "删除备份", true, false);
            _workTitle = "正在删除备份";
            _canStop = false;
            _pending = async (progress, token) =>
            {
                await MoveEngine.DeleteBackupAsync(record);
                SaveRecords();
                ResultTitle = "备份已删除";
                return DriveOf(record.Source) + " 盘腾出了约 " + item.SizeText + "。";
            };
        }

        private void SaveRecords()
        {
            try
            {
                _store.Save(_records);
            }
            catch (Exception ex)
            {
                throw new MoveException("文件已经处理好，但搬家记录没能保存：" + ex.Message);
            }
        }

        private static void Open(string path)
        {
            try
            {
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception)
            {
                // 打不开不影响
            }
        }

        // ---------------- 对话框 ----------------

        public MoveDialogStage Stage
        {
            get => _stage;
            private set
            {
                if (!SetProperty(ref _stage, value))
                    return;
                OnPropertyChanged(nameof(IsDialogOpen));
                OnPropertyChanged(nameof(IsConfirm));
                OnPropertyChanged(nameof(IsWorking));
                OnPropertyChanged(nameof(IsResult));
                OnPropertyChanged(nameof(CancelText));
                OnPropertyChanged(nameof(DialogHeading));
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool IsDialogOpen => _stage != MoveDialogStage.None;
        public bool IsConfirm => _stage == MoveDialogStage.Confirm;
        public bool IsWorking => _stage == MoveDialogStage.Working;
        public bool IsResult => _stage == MoveDialogStage.Result;
        public string DialogHeading => IsWorking ? _workTitle : IsResult ? ResultTitle : DialogTitle;

        public string DialogTitle { get => _dialogTitle; private set => SetProperty(ref _dialogTitle, value); }
        public string DialogFrom { get => _dialogFrom; private set => SetProperty(ref _dialogFrom, value); }
        public string DialogTo { get => _dialogTo; private set => SetProperty(ref _dialogTo, value); }
        public bool HasRoute => DialogFrom != null;
        public bool HasDialogTo => DialogTo != null;
        public string DialogSize { get => _dialogSize; private set => SetProperty(ref _dialogSize, value); }
        public bool HasDialogSize => DialogSize != null;
        public string DialogKind { get => _dialogKind; private set => SetProperty(ref _dialogKind, value); }
        public bool HasDialogKind => DialogKind != null;
        public string DialogExplain { get => _dialogExplain; private set => SetProperty(ref _dialogExplain, value); }
        public string DialogAdvice { get => _dialogAdvice; private set => SetProperty(ref _dialogAdvice, value); }
        public bool HasDialogAdvice => DialogAdvice != null;
        public string DialogError { get => _dialogError; private set => SetProperty(ref _dialogError, value); }
        public bool HasDialogError => DialogError != null;
        public string ConfirmText { get => _confirmText; private set => SetProperty(ref _confirmText, value); }
        public bool ConfirmIsWarning { get => _confirmIsWarning; private set => SetProperty(ref _confirmIsWarning, value); }
        public bool ShowBackupOption { get => _showBackupOption; private set => SetProperty(ref _showBackupOption, value); }
        public bool ShowChangeRoot => ShowBackupOption;

        public bool DeleteBackupChoice
        {
            get => _deleteBackupChoice;
            set => SetProperty(ref _deleteBackupChoice, value);
        }

        public string WorkText { get => _workText; private set => SetProperty(ref _workText, value); }
        public double WorkValue { get => _workValue; private set => SetProperty(ref _workValue, value); }
        public bool WorkUnknown { get => _workUnknown; private set => SetProperty(ref _workUnknown, value); }
        public bool CanStop => _canStop;
        public string CancelText => IsWorking ? "停止" : "取消";
        public string ResultTitle { get => _resultTitle; private set => SetProperty(ref _resultTitle, value); }
        public string ResultText { get => _resultText; private set => SetProperty(ref _resultText, value); }
        public bool ResultIsError { get => _resultIsError; private set => SetProperty(ref _resultIsError, value); }

        private void ShowConfirm(string title, string from, string to, string size, string kind, string explain, string advice, string error,
            string confirmText, bool warning, bool backupOption)
        {
            DialogTitle = title;
            DialogFrom = from;
            DialogTo = to;
            DialogSize = size;
            DialogKind = kind;
            DialogExplain = explain;
            DialogAdvice = advice;
            DialogError = error;
            ConfirmText = confirmText;
            ConfirmIsWarning = warning;
            _replan = null;
            ShowBackupOption = backupOption && error == null;
            OnPropertyChanged(nameof(HasRoute));
            OnPropertyChanged(nameof(HasDialogTo));
            OnPropertyChanged(nameof(HasDialogSize));
            OnPropertyChanged(nameof(HasDialogKind));
            OnPropertyChanged(nameof(HasDialogAdvice));
            OnPropertyChanged(nameof(HasDialogError));
            OnPropertyChanged(nameof(ShowChangeRoot));
            Stage = MoveDialogStage.Confirm;
            OnPropertyChanged(nameof(DialogHeading));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        private async Task RunPendingAsync()
        {
            var work = _pending;
            if (work == null)
                return;
            _pending = null;
            _cts = new CancellationTokenSource();
            WorkText = "正在准备…";
            WorkUnknown = true;
            WorkValue = 0;
            OnPropertyChanged(nameof(CanStop));
            Stage = MoveDialogStage.Working;
            var progress = new Progress<MoveProgress>(p =>
            {
                WorkText = p.Step;
                WorkUnknown = p.Fraction == null;
                WorkValue = (p.Fraction ?? 0) * 100;
            });
            string text;
            var error = false;
            try
            {
                text = await work(progress, _cts.Token);
            }
            catch (MoveException ex)
            {
                ResultTitle = "没有完成";
                text = ex.Message;
                error = true;
            }
            catch (Exception ex)
            {
                ResultTitle = "没有完成";
                text = "出错了：" + ex.Message;
                error = true;
            }
            finally
            {
                _cts.Dispose();
                _cts = null;
            }
            ResultText = text;
            ResultIsError = error;
            Stage = MoveDialogStage.Result;
            Rebuild();
            DiskChanged?.Invoke(this, EventArgs.Empty);
        }

        private void Cancel()
        {
            if (_stage == MoveDialogStage.Working)
            {
                if (_canStop)
                {
                    WorkText = "正在停止并还原…";
                    _cts?.Cancel();
                }
                return;
            }
            _pending = null;
            Stage = MoveDialogStage.None;
        }

        // ---------------- 工具 ----------------

        internal static string DriveOf(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            try
            {
                return Path.GetPathRoot(path)?.TrimEnd('\\', ':');
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string SystemRoot() => Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";

        private static bool Same(string a, string b) =>
            a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        private static bool IsUnder(string path, string folder) =>
            path != null && folder != null && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        // ---------------- 截图模式 ----------------

        internal void ShowPreview(IEnumerable<PersonalFolderItem> personal, IEnumerable<MoveRecordItem> records)
        {
            _preview = true;
            Personal.Clear();
            foreach (var item in personal)
                Personal.Add(item);
            Records.Clear();
            foreach (var item in records)
                Records.Add(item);
            RaisePage();
        }

        internal void PreviewConfirm(string title, string from, string to, string size, MoveKind kind, string advice, string error = null)
        {
            ShowConfirm(title, from, to, size, MoveRules.KindLabel(kind),
                MoveRules.Explain(kind) + (kind == MoveKind.Personal ? "搬完后，已经打开的资源管理器窗口要重新打开才会显示新位置。" : "搬之前请先关闭正在使用它的软件。"),
                advice, error, "开始搬家", false, true);
            _pending = null;
        }

        internal void PreviewWorking(string title, string text, double? fraction)
        {
            _workTitle = title;
            WorkText = text;
            WorkUnknown = fraction == null;
            WorkValue = (fraction ?? 0) * 100;
            _canStop = true;
            OnPropertyChanged(nameof(CanStop));
            Stage = MoveDialogStage.Working;
            OnPropertyChanged(nameof(DialogHeading));
        }

        internal void PreviewResult(string title, string text, bool error)
        {
            ResultTitle = title;
            ResultText = text;
            ResultIsError = error;
            Stage = MoveDialogStage.Result;
            OnPropertyChanged(nameof(DialogHeading));
        }

        internal void ClosePreviewDialog() => Stage = MoveDialogStage.None;
    }
}
