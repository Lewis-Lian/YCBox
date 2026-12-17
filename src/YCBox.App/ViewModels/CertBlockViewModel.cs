using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using YCBox.App.Infrastructure;
using YCBox.Core.CertBlock;
using YCBox.Core.Uninstall;

namespace YCBox.App.ViewModels
{
    /// <summary>厂商名单的一行。</summary>
    public sealed class BlockVendorViewModel : ObservableObject
    {
        private int _installedCount;

        public BlockVendorViewModel(CertBlockViewModel owner, BlockVendor vendor)
        {
            Vendor = vendor;
            ToggleCommand = new AsyncCommand(() => owner.ToggleAsync(this), () => !owner.IsBusy);
        }

        public BlockVendor Vendor { get; }
        public string Name => Vendor.Name;

        /// <summary>本机有几个这家厂商的软件。</summary>
        public int InstalledCount
        {
            get => _installedCount;
            set
            {
                if (SetProperty(ref _installedCount, value))
                    OnPropertyChanged(nameof(Detail));
            }
        }

        public string Detail => Vendor.Certificates.Count + " 个证书" + (_installedCount > 0 ? " · 本机有 " + _installedCount + " 个软件" : "");

        public bool IsBlocked => Vendor.State == BlockState.All;
        public bool IsPartial => Vendor.State == BlockState.Partial;

        public string ActionText => IsBlocked ? "取消拦截" : "拦截";

        public string ToolTipText => Name + "：" + string.Join("、", Vendor.Certificates.Select(c => c.Subject).Distinct().Take(4))
                                     + "\n已拦截 " + Vendor.BlockedCount + " / " + Vendor.Certificates.Count + " 个证书"
                                     + (Vendor.SharesCertificatesWith.Count > 0
                                         ? "\n有证书和“" + string.Join("、", Vendor.SharesCertificatesWith.Select(v => v.Name)) + "”共用，拦截一家会影响另一家"
                                         : "");

        public ICommand ToggleCommand { get; }

        internal void Refresh()
        {
            foreach (var name in new[] { nameof(IsBlocked), nameof(IsPartial), nameof(ActionText), nameof(ToolTipText) })
                OnPropertyChanged(name);
        }
    }

    /// <summary>本机发现的名单厂商软件。</summary>
    public sealed class FoundAppViewModel : ObservableObject
    {
        private ImageSource _icon;

        public FoundAppViewModel(CertBlockViewModel owner, InstalledApp app, VendorMatch match, BlockVendorViewModel vendor, ImageSource icon)
        {
            App = app;
            Match = match;
            Vendor = vendor;
            _icon = icon;
            UninstallCommand = new RelayCommand(_ => owner.Uninstall(this), _ => !owner.IsBusy);
            vendor.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(BlockVendorViewModel.IsBlocked))
                    OnPropertyChanged(nameof(IsBlocked));
            };
        }

        public InstalledApp App { get; }
        public VendorMatch Match { get; }
        public BlockVendorViewModel Vendor { get; }

        public ImageSource Icon
        {
            get => _icon;
            set => SetProperty(ref _icon, value);
        }

        public string Name => App.Name;
        public string Detail => Vendor.Name + " · " + Match.Signer;
        public bool IsBlocked => Vendor.IsBlocked;

        public string ToolTipText => App.Name
                                     + "\n签名：" + Match.Signer
                                     + "\n看的文件：" + Match.SignedFile
                                     + (Match.SameCertificate
                                         ? "\n用的就是名单里的证书，拦截后它的安装、升级程序拿不到管理员权限。"
                                         : "\n和名单里的证书是同一家公司，但这是新证书，拦截名单里的旧证书对它不起作用。");

        public ICommand UninstallCommand { get; }
    }

    public enum CertBlockPhase
    {
        Loading,
        Ready,
    }

    /// <summary>
    /// 软件拦截页：把名单里厂商的证书加入系统“不信任的证书”，阻止它们的程序安装和提权运行；
    /// 同时列出本机已装的名单厂商软件，可以直接跳到软件卸载页卸载。
    /// </summary>
    public sealed class CertBlockViewModel : ObservableObject
    {
        private readonly Action<InstalledApp> _uninstall;
        private CertBlockPhase _phase = CertBlockPhase.Loading;
        private bool _hasLoaded;
        private bool _loadStarted;
        private bool _working;
        private string _noticeText;
        private string _statusText;
        private int _iconGeneration;

        public CertBlockViewModel(Action<InstalledApp> uninstall)
        {
            _uninstall = uninstall;
            RefreshCommand = new AsyncCommand(LoadAsync, () => !IsBusy);
            BlockAllCommand = new AsyncCommand(() => SetAllAsync(true), () => !IsBusy && Vendors.Any(v => !v.IsBlocked));
            UnblockAllCommand = new AsyncCommand(() => SetAllAsync(false), () => !IsBusy && Vendors.Any(v => v.IsBlocked || v.IsPartial));
            UpdateListCommand = new AsyncCommand(UpdateListAsync, () => !IsBusy);
            VendorIndex.Shared.BlockStateChanged += (_, __) => RefreshRows();
        }

        public ObservableCollection<BlockVendorViewModel> Vendors { get; } = new ObservableCollection<BlockVendorViewModel>();
        public ObservableCollection<FoundAppViewModel> Found { get; } = new ObservableCollection<FoundAppViewModel>();

        public ICommand RefreshCommand { get; }
        public ICommand BlockAllCommand { get; }
        public ICommand UnblockAllCommand { get; }
        public ICommand UpdateListCommand { get; }

        private CatalogSource _source = CertCatalog.CurrentSource();
        private string _updateText;

        /// <summary>标题行：名单的日期（来自 Malware-Patch 的哪次提交）。</summary>
        public string ListSourceText => _updateText ?? "名单 " + _source.Date.LocalDateTime.ToString("yyyy-MM-dd") + (_source.IsDownloaded ? "（已更新）" : "");

        public string ListSourceToolTip => "厂商证书名单来自 Malware-Patch（github.com/" + CertCatalogUpdater.Repository + "），提交 " +
                                           (_source.Commit.Length > 7 ? _source.Commit.Substring(0, 7) : _source.Commit) +
                                           (_source.IsDownloaded ? "，存放在 " + _source.Dir : "，随 YCBox 发布");

        public CertBlockPhase Phase
        {
            get => _phase;
            private set
            {
                if (!SetProperty(ref _phase, value))
                    return;
                OnPropertyChanged(nameof(ShowLoading));
                OnPropertyChanged(nameof(ShowReady));
                OnPropertyChanged(nameof(IsBusy));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public bool IsBusy => _phase == CertBlockPhase.Loading || _working;
        public bool ShowLoading => _phase == CertBlockPhase.Loading;
        public bool ShowReady => _phase == CertBlockPhase.Ready;

        public bool HasFound => Found.Count > 0;
        public bool ShowFoundEmpty => _phase == CertBlockPhase.Ready && Found.Count == 0;

        public string FoundTitle => Found.Count > 0 ? "本机发现 " + Found.Count + " 个名单厂商的软件" : "本机发现的软件";

        public string BlockedText
        {
            get
            {
                var all = Vendors.Count(v => v.IsBlocked);
                var part = Vendors.Count(v => v.IsPartial);
                return "已拦截 " + all + " / " + Vendors.Count + " 个厂商" + (part > 0 ? "，" + part + " 个部分拦截" : "");
            }
        }

        public string NoticeText
        {
            get => _noticeText;
            set
            {
                if (SetProperty(ref _noticeText, value))
                    OnPropertyChanged(nameof(HasNotice));
            }
        }

        public bool HasNotice => !string.IsNullOrEmpty(_noticeText);

        public string StatusText
        {
            get => _statusText;
            set
            {
                if (SetProperty(ref _statusText, value))
                    OnPropertyChanged(nameof(HasStatus));
            }
        }

        public bool HasStatus => !string.IsNullOrEmpty(_statusText);

        public void OnShown()
        {
            if (_hasLoaded || _loadStarted)
                return;
            _loadStarted = true;
            _ = LoadAsync();
        }

        private async Task LoadAsync()
        {
            Phase = CertBlockPhase.Loading;
            NoticeText = null;
            try
            {
                var index = VendorIndex.Shared;
                var vendors = await index.VendorsAsync();
                if (vendors.Count == 0)
                    NoticeText = "没找到厂商证书名单（程序目录下的 CertBlock 文件夹），请重新下载 YCBox。";
                await index.RefreshStateAsync();
                var apps = await Task.Run(() => AppScanner.Scan());
                var matches = await index.MatchAsync(apps);
                Fill(vendors, matches);
            }
            catch (Exception ex)
            {
                NoticeText = "没有读完：" + ex.Message + "。请点“重新检查”再试。";
                Fill(new List<BlockVendor>(), new Dictionary<InstalledApp, VendorMatch>());
            }
        }

        private void Fill(List<BlockVendor> vendors, Dictionary<InstalledApp, VendorMatch> matches)
        {
            Vendors.Clear();
            Found.Clear();
            var rows = new Dictionary<BlockVendor, BlockVendorViewModel>();
            foreach (var vendor in vendors)
            {
                var row = new BlockVendorViewModel(this, vendor) { InstalledCount = matches.Values.Count(m => m.Vendor == vendor) };
                rows[vendor] = row;
            }
            // 本机有软件的厂商排前面
            foreach (var row in rows.Values.OrderByDescending(r => r.InstalledCount > 0).ThenBy(r => r.Name, StringComparer.CurrentCulture))
                Vendors.Add(row);

            var generic = ShellIcons.ForProgram(null);
            foreach (var pair in matches.OrderBy(p => p.Value.Vendor.Name, StringComparer.CurrentCulture).ThenBy(p => p.Key.Name, StringComparer.CurrentCultureIgnoreCase))
                Found.Add(new FoundAppViewModel(this, pair.Key, pair.Value, rows[pair.Value.Vendor], generic));
            var generation = ++_iconGeneration;
            IconLoader.LoadInBackground(Found.ToList(), f => f.App.IconFile, (f, icon) => f.Icon = icon, () => generation == _iconGeneration);

            _hasLoaded = true;
            Phase = CertBlockPhase.Ready;
            OnListsChanged();
        }

        private void OnListsChanged()
        {
            OnPropertyChanged(nameof(HasFound));
            OnPropertyChanged(nameof(ShowFoundEmpty));
            OnPropertyChanged(nameof(FoundTitle));
            OnPropertyChanged(nameof(BlockedText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void RefreshRows()
        {
            foreach (var row in Vendors)
                row.Refresh();
            OnPropertyChanged(nameof(BlockedText));
            CommandManager.InvalidateRequerySuggested();
        }

        internal async Task ToggleAsync(BlockVendorViewModel row)
        {
            var block = !row.IsBlocked;
            if (block)
            {
                var mine = Found.Where(f => f.Vendor == row).Select(f => f.Name).ToList();
                var ask = "拦截“" + row.Name + "”？\n\n" +
                          "YCBox 会把它的 " + row.Vendor.Certificates.Count + " 个数字证书加入系统的“不信任的证书”。" +
                          "之后用这些证书签名的安装程序、升级程序和需要管理员权限的程序都会被 Windows 拦下。\n" +
                          (mine.Count > 0
                              ? "\n本机这些软件可能没法再升级或修复：" + string.Join("、", mine.Take(5)) + (mine.Count > 5 ? " 等" : "") + "。\n"
                              : "") +
                          (row.Vendor.SharesCertificatesWith.Count > 0
                              ? "\n注意：其中有证书也属于“" + string.Join("、", row.Vendor.SharesCertificatesWith.Select(v => v.Name)) +
                                "”，用这些证书签名的程序也会一起被拦。\n"
                              : "") +
                          "\n随时可以在这里取消拦截。";
                if (!await Dialog.ConfirmAsync("拦截“" + row.Name + "”", ask.Substring(ask.IndexOf("\n\n", StringComparison.Ordinal) + 2), "拦截",
                        kind: mine.Count > 0 ? DialogKind.Warning : DialogKind.Question))
                    return;
            }
            await RunAsync(new[] { row }, block);
        }

        private async Task SetAllAsync(bool block)
        {
            var targets = Vendors.Where(v => block ? !v.IsBlocked : v.IsBlocked || v.IsPartial).ToList();
            if (targets.Count == 0)
                return;
            if (block)
            {
                var ask = "拦截名单里全部 " + targets.Count + " 个厂商？\n\n" +
                          "名单里有腾讯、金山（WPS）、百度、搜狗等常用软件的厂商。拦截后，它们的安装和升级程序都会被 Windows 拦下，" +
                          "QQ、微信、WPS 等软件可能没法升级。\n" +
                          "有的软件（比如租号玩）会因为证书被拦而判定环境异常，用这类软件前请先取消拦截。\n\n" +
                          "建议只拦截你不想要的厂商。确定全部拦截吗？";
                if (!await Dialog.ConfirmAsync("全部拦截", ask, "全部拦截", kind: DialogKind.Warning, danger: true))
                    return;
            }
            await RunAsync(targets, block);
        }

        private async Task RunAsync(IList<BlockVendorViewModel> rows, bool block)
        {
            NoticeText = null;
            _working = true;
            OnPropertyChanged(nameof(IsBusy));
            CommandManager.InvalidateRequerySuggested();
            var failed = new List<string>();
            try
            {
                foreach (var row in rows)
                {
                    try
                    {
                        await VendorIndex.Shared.BlockAsync(row.Vendor, block);
                    }
                    catch (Exception ex)
                    {
                        failed.Add(row.Name + "（" + ex.Message.Trim() + "）");
                    }
                }
                await VendorIndex.Shared.RefreshStateAsync();
            }
            finally
            {
                _working = false;
                OnPropertyChanged(nameof(IsBusy));
                RefreshRows();
            }
            var done = rows.Count - failed.Count;
            if (failed.Count > 0)
                NoticeText = (block ? "没能拦截：" : "没能取消拦截：") + string.Join("；", failed.Take(3)) + "。YCBox 需要以管理员身份运行。";
            if (done > 0)
                StatusText = rows.Count == 1
                    ? (block ? "已拦截“" + rows[0].Name + "”。" : "已取消拦截“" + rows[0].Name + "”。")
                    : (block ? "已拦截 " + done + " 个厂商。" : "已取消拦截 " + done + " 个厂商。");
        }

        internal void Uninstall(FoundAppViewModel found) => _uninstall(found.App);

        /// <summary>从 Malware-Patch 获取最新名单，有变化就重新读取。</summary>
        internal async Task UpdateListAsync()
        {
            NoticeText = null;
            StatusText = null;
            _working = true;
            _updateText = "正在获取最新名单…";
            OnPropertyChanged(nameof(ListSourceText));
            OnPropertyChanged(nameof(IsBusy));
            CommandManager.InvalidateRequerySuggested();
            CatalogUpdateResult result = null;
            try
            {
                var current = await VendorIndex.Shared.VendorsAsync();
                var progress = new Progress<int>(p => { _updateText = "正在获取最新名单 " + p + "%"; OnPropertyChanged(nameof(ListSourceText)); });
                result = await Task.Run(() => CertCatalogUpdater.UpdateAsync(current, progress));
            }
            catch (Exception ex)
            {
                if (ex is AggregateException agg && agg.InnerException != null)
                    ex = agg.InnerException;
                NoticeText = "没能更新名单：" + (ex is System.IO.InvalidDataException ? ex.Message
                    : ex is TaskCanceledException ? "连接 GitHub 超时，请检查网络后重试。"
                    : ex is System.Net.Http.HttpRequestException ? "连不上 GitHub，请检查网络后重试。"
                    : ex.Message);
            }
            finally
            {
                _working = false;
                _updateText = null;
                _source = CertCatalog.CurrentSource();
                OnPropertyChanged(nameof(ListSourceText));
                OnPropertyChanged(nameof(ListSourceToolTip));
                OnPropertyChanged(nameof(IsBusy));
                CommandManager.InvalidateRequerySuggested();
            }
            if (result == null)
                return;
            if (result.UpToDate)
            {
                StatusText = "名单已是最新（" + result.Source.Date.LocalDateTime.ToString("yyyy-MM-dd") + "）。";
                return;
            }

            VendorIndex.Shared.Reload();
            await LoadAsync();
            StatusText = DescribeUpdate(result);
        }

        internal static string DescribeUpdate(CatalogUpdateResult result)
        {
            var text = "名单已更新到 " + result.Source.Date.LocalDateTime.ToString("yyyy-MM-dd") + "：" + result.VendorCount + " 个厂商、" +
                       result.CertificateCount + " 张证书";
            if (result.AddedCertificates == 0)
                text += "，证书没有变化。";
            else
                text += "，新增 " + result.AddedCertificates + " 张证书" +
                        (result.AddedVendors.Count > 0 ? "（新厂商：" + string.Join("、", result.AddedVendors.Take(5)) + "）" : "") + "。";
            if (result.AddedCertificates > 0)
                text += "已拦截的厂商不会自动拦截新证书，需要的话再点一次“拦截”。";
            if (result.KeptBlocked > 0)
                text += "上游删掉了 " + result.KeptBlocked + " 张你已拦截的证书，仍保留在名单里，方便以后取消拦截。";
            return text;
        }

        // ---- 快速开始 ----

        /// <summary>
        /// 快速开始默认勾选的厂商：以捆绑安装、弹广告为主，正常用户很少主动装（名单 id 见 Malware-Patch 的 certificate-map.json）。
        /// 腾讯、金山、百度、360、迅雷、爱奇艺等常用软件的厂商不在这里。
        /// </summary>
        internal static readonly HashSet<string> QuickStartVendorIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "2345", "6789", "Aogewei", "Baishengtong", "DongfangToutiao", "HeiNote", "Higeshi", "KuaiZip",
            "Qidian", "Riyue", "Shaji", "WindSoul", "Xundu", "Yunbiao", "ZhongCheng",
        };

        /// <summary>默认勾选：上面名单里的、本机没装它的软件、还没拦截，而且没有和名单外的厂商共用证书（不然会连带拦掉别人）。</summary>
        internal static bool IsQuickStartDefault(BlockVendorViewModel row) =>
            QuickStartVendorIds.Contains(row.Vendor.Id) && row.InstalledCount == 0 && !row.IsBlocked
            && row.Vendor.SharesCertificatesWith.All(v => QuickStartVendorIds.Contains(v.Id));

        /// <summary>快速开始：重新读一遍名单、拦截状态和本机软件，等读完再返回。</summary>
        internal Task LoadForQuickStartAsync()
        {
            _loadStarted = true;
            return LoadAsync();
        }

        /// <summary>快速开始：确认后拦截这些厂商，返回拦截成功的个数；用户取消返回 -1。</summary>
        internal async Task<int> BlockForQuickStartAsync(IList<BlockVendorViewModel> rows)
        {
            if (rows.Count == 0)
                return -1;
            var installed = rows.Where(r => r.InstalledCount > 0)
                .SelectMany(r => Found.Where(f => f.Vendor == r).Select(f => f.Name)).ToList();
            var shared = rows.SelectMany(r => r.Vendor.SharesCertificatesWith).Where(v => rows.All(r => r.Vendor != v))
                .Select(v => v.Name).Distinct().ToList();
            var ask = "YCBox 会把它们的数字证书加入系统的“不信任的证书”，之后它们的安装程序和升级程序都会被 Windows 拦下。\n" +
                      (installed.Count > 0
                          ? "\n本机这些软件可能没法再升级或修复：" + string.Join("、", installed.Take(5)) + (installed.Count > 5 ? " 等" : "") + "。\n"
                          : "") +
                      (shared.Count > 0 ? "\n注意：有的证书也属于“" + string.Join("、", shared) + "”，它们的程序也会一起被拦。\n" : "") +
                      "\n随时可以在“软件拦截”页取消拦截。";
            if (!await Dialog.ConfirmAsync("拦截 " + rows.Count + " 个厂商", ask.Trim(), "拦截",
                    kind: installed.Count > 0 ? DialogKind.Warning : DialogKind.Question, detail: string.Join("、", rows.Select(r => r.Name))))
                return -1;
            await RunAsync(rows, true);
            return rows.Count(r => r.IsBlocked);
        }

        /// <summary>软件卸载页卸载了软件后，让本页下次重新检查。</summary>
        internal void Invalidate()
        {
            if (_phase == CertBlockPhase.Ready)
                _hasLoaded = _loadStarted = false;
        }

        // ---- 截图模式 ----

        internal void ShowPreview(List<BlockVendor> vendors, Dictionary<InstalledApp, VendorMatch> matches, string notice, bool loading)
        {
            _hasLoaded = _loadStarted = true;
            if (loading)
            {
                Phase = CertBlockPhase.Loading;
                return;
            }
            Fill(vendors, matches);
            foreach (var f in Found)
                f.Icon = ShellIcons.ForProgram(f.App.IconFile);
            NoticeText = notice;
        }
    }
}
