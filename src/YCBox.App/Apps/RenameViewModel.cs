using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Files;

namespace YCBox.App.Apps
{
    /// <summary>批量重命名列表里的一行：旧名字 → 新名字。</summary>
    public sealed class RenameRow : ObservableObject
    {
        private string _newName;
        private string _problem;
        private bool _changes;

        public RenameRow(string path, DateTime modified, Action<RenameRow> remove)
        {
            Path = path;
            Modified = modified;
            RemoveCommand = new RelayCommand(_ => remove(this));
        }

        public string Path { get; }
        public DateTime Modified { get; }
        public string OldName => System.IO.Path.GetFileName(Path);
        public ICommand RemoveCommand { get; }

        public string NewName { get => _newName; set => SetProperty(ref _newName, value); }

        public string Problem
        {
            get => _problem;
            set
            {
                if (SetProperty(ref _problem, value))
                    OnPropertyChanged(nameof(HasProblem));
            }
        }

        public bool HasProblem => !string.IsNullOrEmpty(Problem);

        /// <summary>名字会变（没问题且和原来不一样）。</summary>
        public bool Changes { get => _changes; set => SetProperty(ref _changes, value); }
    }

    /// <summary>文件批量重命名：选好规则先看新名字，有冲突的标出来不改；改完可以撤销。</summary>
    public sealed class RenameViewModel : ObservableObject
    {
        private int _modeIndex;
        private int _orderIndex;
        private string _find = "";
        private string _replaceWith = "";
        private string _prefix = "";
        private string _suffix = "";
        private string _baseName = "";
        private string _startText = "1";
        private int _digitsIndex = 1;
        private string _status;
        private bool _statusOk;
        private bool _isBusy;
        private List<KeyValuePair<string, string>> _lastDone;

        public RenameViewModel()
        {
            Rows.CollectionChanged += (s, e) =>
            {
                OnPropertyChanged(nameof(HasRows));
                OnPropertyChanged(nameof(NoRows));
            };
            AddFilesCommand = new RelayCommand(_ => PickFiles(), _ => !IsBusy);
            AddFolderCommand = new RelayCommand(_ => PickFolder(), _ => !IsBusy);
            ClearCommand = new RelayCommand(_ => { Rows.Clear(); Replan(); }, _ => !IsBusy && HasRows);
            ApplyCommand = new AsyncCommand(ApplyAsync, () => !IsBusy && ChangeCount > 0);
            UndoCommand = new AsyncCommand(UndoAsync, () => !IsBusy && CanUndo);
        }

        public ObservableCollection<RenameRow> Rows { get; } = new ObservableCollection<RenameRow>();
        public bool HasRows => Rows.Count > 0;
        public bool NoRows => !HasRows;

        public ICommand AddFilesCommand { get; }
        public ICommand AddFolderCommand { get; }
        public ICommand ClearCommand { get; }
        public AsyncCommand ApplyCommand { get; }
        public AsyncCommand UndoCommand { get; }

        // ---- 加文件 ----

        private void PickFiles()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "选择要改名的文件", Filter = "所有文件|*.*" };
            if (dialog.ShowDialog() == true)
                Drop(dialog.FileNames);
        }

        private void PickFolder()
        {
            var folder = AppFiles.PickFolder("改这个文件夹里所有文件的名字（不含子文件夹）", null);
            if (folder != null)
                Drop(new[] { folder });
        }

        public void Drop(IEnumerable<string> paths)
        {
            if (IsBusy)
                return;
            var added = 0;
            foreach (var path in AppFiles.Expand(paths))
            {
                if (Rows.Any(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase)))
                    continue;
                DateTime modified;
                try
                {
                    var info = new FileInfo(path);
                    if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                        continue;
                    modified = info.LastWriteTime;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    continue;
                }
                Rows.Add(new RenameRow(path, modified, r => { Rows.Remove(r); Replan(); }));
                added++;
            }
            _lastDone = null;
            OnPropertyChanged(nameof(CanUndo));
            Sort();
            Replan();
            Report(true, null);
        }

        // ---- 规则 ----

        public IReadOnlyList<string> Modes { get; } = new[] { "替换文字", "加前缀 / 后缀", "统一编号", "按修改日期" };
        public IReadOnlyList<string> Orders { get; } = new[] { "按文件名", "按修改时间（旧的在前）", "按添加的顺序" };
        public IReadOnlyList<string> DigitOptions { get; } = new[] { "1, 2, 3", "01, 02, 03", "001, 002, 003", "0001, 0002" };

        public int ModeIndex
        {
            get => _modeIndex;
            set
            {
                if (SetProperty(ref _modeIndex, value))
                {
                    OnPropertyChanged(nameof(IsReplace));
                    OnPropertyChanged(nameof(IsAffix));
                    OnPropertyChanged(nameof(IsNumber));
                    OnPropertyChanged(nameof(IsDate));
                    OnPropertyChanged(nameof(UsesBaseName));
                    OnPropertyChanged(nameof(UsesOrder));
                    Replan();
                }
            }
        }

        public bool IsReplace => ModeIndex == 0;
        public bool IsAffix => ModeIndex == 1;
        public bool IsNumber => ModeIndex == 2;
        public bool IsDate => ModeIndex == 3;
        public bool UsesBaseName => IsNumber || IsDate;
        public bool UsesOrder => IsNumber;

        public int OrderIndex
        {
            get => _orderIndex;
            set
            {
                if (SetProperty(ref _orderIndex, value))
                {
                    Sort();
                    Replan();
                }
            }
        }

        public string Find { get => _find; set { if (SetProperty(ref _find, value)) Replan(); } }
        public string ReplaceWith { get => _replaceWith; set { if (SetProperty(ref _replaceWith, value)) Replan(); } }
        public string Prefix { get => _prefix; set { if (SetProperty(ref _prefix, value)) Replan(); } }
        public string Suffix { get => _suffix; set { if (SetProperty(ref _suffix, value)) Replan(); } }
        public string BaseName { get => _baseName; set { if (SetProperty(ref _baseName, value)) Replan(); } }
        public string StartText { get => _startText; set { if (SetProperty(ref _startText, value)) Replan(); } }
        public int DigitsIndex { get => _digitsIndex; set { if (SetProperty(ref _digitsIndex, value)) Replan(); } }

        private readonly List<RenameRow> _added = new List<RenameRow>();

        private void Sort()
        {
            foreach (var r in Rows)
                if (!_added.Contains(r))
                    _added.Add(r);
            _added.RemoveAll(r => !Rows.Contains(r));
            IEnumerable<RenameRow> sorted;
            switch (OrderIndex)
            {
                case 1:
                    sorted = Rows.OrderBy(r => r.Modified).ThenBy(r => r.OldName, Comparer<string>.Create(AppFiles.NaturalCompare));
                    break;
                case 2:
                    sorted = _added.ToList();
                    break;
                default:
                    sorted = Rows.OrderBy(r => System.IO.Path.GetDirectoryName(r.Path), StringComparer.OrdinalIgnoreCase)
                        .ThenBy(r => r.OldName, Comparer<string>.Create(AppFiles.NaturalCompare));
                    break;
            }
            var list = sorted.ToList();
            for (var i = 0; i < list.Count; i++)
            {
                var at = Rows.IndexOf(list[i]);
                if (at != i)
                    Rows.Move(at, i);
            }
        }

        private RenameRule Rule()
        {
            int.TryParse((StartText ?? "").Trim(), out var start);
            return new RenameRule
            {
                Mode = (RenameMode)ModeIndex,
                Find = Find,
                ReplaceWith = ReplaceWith,
                Prefix = Prefix,
                Suffix = Suffix,
                BaseName = BaseName,
                Start = Math.Max(0, start),
                Digits = DigitsIndex + 1,
            };
        }

        private void Replan()
        {
            var entries = Rows.Select(r => new RenameEntry(r.Path, r.Modified)).ToList();
            BatchRename.Plan(entries, Rule());
            for (var i = 0; i < entries.Count; i++)
            {
                Rows[i].NewName = entries[i].NewName;
                Rows[i].Problem = entries[i].Problem;
                Rows[i].Changes = entries[i].Changes;
            }
            OnPropertyChanged(nameof(ChangeCount));
            OnPropertyChanged(nameof(SummaryText));
            CommandManager.InvalidateRequerySuggested();
        }

        public int ChangeCount => Rows.Count(r => r.Changes);

        public string SummaryText
        {
            get
            {
                if (!HasRows)
                    return null;
                var problems = Rows.Count(r => r.HasProblem);
                return "共 " + Rows.Count + " 个文件，" + ChangeCount + " 个会改名" + (problems > 0 ? "，" + problems + " 个有问题不会改（原因写在后面）" : "");
            }
        }

        // ---- 改名、撤销 ----

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    OnPropertyChanged(nameof(IsIdle));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool IsIdle => !IsBusy;
        public bool CanUndo => _lastDone != null && _lastDone.Count > 0;

        public string Status
        {
            get => _status;
            private set
            {
                if (SetProperty(ref _status, value))
                    OnPropertyChanged(nameof(HasStatus));
            }
        }

        public bool HasStatus => !string.IsNullOrEmpty(Status);
        public bool StatusOk { get => _statusOk; private set => SetProperty(ref _statusOk, value); }

        private async Task ApplyAsync()
        {
            var entries = Rows.Select(r => new RenameEntry(r.Path, r.Modified)).ToList();
            BatchRename.Plan(entries, Rule());     // 文件夹可能有变化，改之前再算一次
            IsBusy = true;
            try
            {
                var done = await Task.Run(() => BatchRename.Apply(entries));
                _lastDone = done;
                ReplaceRows(done);
                Report(true, "改好了 " + done.Count + " 个文件。改错了可以点“撤销”。");
            }
            catch (IOException ex)
            {
                Report(false, ex.Message);
            }
            finally
            {
                IsBusy = false;
                OnPropertyChanged(nameof(CanUndo));
                Replan();
            }
        }

        private async Task UndoAsync()
        {
            var done = _lastDone;
            IsBusy = true;
            try
            {
                await Task.Run(() => BatchRename.Undo(done));
                ReplaceRows(done.Select(m => new KeyValuePair<string, string>(m.Value, m.Key)).ToList());
                _lastDone = null;
                Report(true, "已撤销，" + done.Count + " 个文件改回了原来的名字。");
            }
            catch (IOException ex)
            {
                Report(false, "撤销失败：" + ex.Message);
            }
            finally
            {
                IsBusy = false;
                OnPropertyChanged(nameof(CanUndo));
                Replan();
            }
        }

        /// <summary>列表里的文件换成改名后的路径（顺序不变）。</summary>
        private void ReplaceRows(List<KeyValuePair<string, string>> moves)
        {
            var map = moves.ToDictionary(m => m.Key, m => m.Value, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < Rows.Count; i++)
            {
                var r = Rows[i];
                if (!map.TryGetValue(r.Path, out var now))
                    continue;
                var row = new RenameRow(now, r.Modified, x => { Rows.Remove(x); Replan(); });
                var at = _added.IndexOf(r);
                if (at >= 0)
                    _added[at] = row;
                Rows[i] = row;
            }
        }

        private void Report(bool ok, string text)
        {
            StatusOk = ok;
            Status = text;
        }

        // ---- 截图示例 ----

        internal void ShowPreview(int mode, string baseName, IEnumerable<(string name, string problem)> files, string status = null, bool canUndo = false)
        {
            Rows.Clear();
            _added.Clear();
            var t = new DateTime(2026, 12, 1, 9, 30, 0);
            foreach (var (name, _) in files)
            {
                Rows.Add(new RenameRow(Path.Combine(@"C:\Users\示例\Pictures\旅行", name), t, r => Rows.Remove(r)));
                t = t.AddMinutes(7);
            }
            _modeIndex = -1;
            BaseName = baseName;
            ModeIndex = mode;
            Replan();
            var problems = files.Select(f => f.problem).ToList();
            for (var i = 0; i < Rows.Count; i++)
            {
                if (problems[i] != null)
                {
                    Rows[i].Problem = problems[i];
                    Rows[i].Changes = false;
                }
            }
            OnPropertyChanged(nameof(SummaryText));
            _lastDone = canUndo ? new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("a", "b") } : null;
            OnPropertyChanged(nameof(CanUndo));
            Report(true, status);
        }
    }
}
