using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Input;
using FluentCleaner.Models;
using YCBox.App.Infrastructure;

namespace YCBox.App.Apps
{
    public enum PdfFileState
    {
        Waiting,
        Working,
        Done,
        Failed,
    }

    /// <summary>功能页文件列表里的一行。</summary>
    public sealed class PdfFileItem : ObservableObject
    {
        private PdfFileState _state;
        private string _statusText;
        private string _pagesText;
        private List<string> _outputs = new List<string>();

        public PdfFileItem(string path, Action<PdfFileItem> remove, Action<PdfFileItem, int> move)
        {
            Path = path;
            Name = System.IO.Path.GetFileName(path);
            var ext = (System.IO.Path.GetExtension(path) ?? "").TrimStart('.').ToUpperInvariant();
            Badge = ext.Length > 4 ? ext.Substring(0, 4) : ext;
            try
            {
                SizeText = ScanResult.FormatBytes(new FileInfo(path).Length);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                SizeText = "";
            }
            RemoveCommand = new RelayCommand(_ => remove(this), _ => State != PdfFileState.Working);
            MoveUpCommand = new RelayCommand(_ => move(this, -1), _ => State != PdfFileState.Working);
            MoveDownCommand = new RelayCommand(_ => move(this, 1), _ => State != PdfFileState.Working);
            OpenResultCommand = new RelayCommand(_ => OpenResult(), _ => HasOutputs);
            RevealCommand = new RelayCommand(_ => Reveal(Outputs.Count > 0 ? Outputs[0] : null), _ => HasOutputs);
        }

        public string Path { get; }
        public string Name { get; }

        /// <summary>文件类型的小字（PDF、DOCX、JPG）。</summary>
        public string Badge { get; }

        public string SizeText { get; }

        /// <summary>页数（PDF 读出来以后才有）。</summary>
        public string PagesText
        {
            get => _pagesText;
            set
            {
                if (SetProperty(ref _pagesText, value))
                    OnPropertyChanged(nameof(MetaText));
            }
        }

        /// <summary>页数是读出来的数字（拆分时用）。</summary>
        public int PageCount { get; set; }

        public string MetaText => string.Join(" · ", new[] { SizeText, PagesText }.Where(t => !string.IsNullOrEmpty(t)));

        public PdfFileState State
        {
            get => _state;
            set
            {
                if (!SetProperty(ref _state, value))
                    return;
                OnPropertyChanged(nameof(IsWorking));
                OnPropertyChanged(nameof(IsDone));
                OnPropertyChanged(nameof(IsFailed));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool IsWorking => State == PdfFileState.Working;
        public bool IsDone => State == PdfFileState.Done;
        public bool IsFailed => State == PdfFileState.Failed;

        /// <summary>右边的状态：“等待中”“第 3/12 页”“已完成”或失败原因。</summary>
        public string StatusText
        {
            get => _statusText;
            set => SetProperty(ref _statusText, value);
        }

        /// <summary>这个文件生成的东西（文件或文件夹）。</summary>
        public List<string> Outputs
        {
            get => _outputs;
            set
            {
                _outputs = value ?? new List<string>();
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasOutputs));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool HasOutputs => Outputs.Count > 0;

        public ICommand RemoveCommand { get; }
        public ICommand MoveUpCommand { get; }
        public ICommand MoveDownCommand { get; }
        public ICommand OpenResultCommand { get; }
        public ICommand RevealCommand { get; }

        /// <summary>一个结果就直接打开；多个（拆分、转图片）打开所在文件夹。</summary>
        private void OpenResult()
        {
            if (Outputs.Count == 1)
                Shell.Open(Outputs[0]);
            else if (Outputs.Count > 1)
                Reveal(Outputs[0]);
        }

        internal static void Reveal(string path) => Shell.Reveal(path);
    }

    /// <summary>打开文件、在资源管理器里显示。</summary>
    internal static class Shell
    {
        public static void Open(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is FileNotFoundException)
            {
                Reveal(path);
            }
        }

        /// <summary>打开所在文件夹并选中它。</summary>
        public static void Reveal(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;
            try
            {
                if (File.Exists(path) || Directory.Exists(path))
                    Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
                else if (Directory.Exists(System.IO.Path.GetDirectoryName(path)))
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + System.IO.Path.GetDirectoryName(path) + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
            }
        }
    }
}
