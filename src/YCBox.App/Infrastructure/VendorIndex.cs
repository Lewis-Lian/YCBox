using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using YCBox.Core.CertBlock;
using YCBox.Core.Uninstall;

namespace YCBox.App.Infrastructure
{
    /// <summary>
    /// 软件拦截页和软件卸载页共用：厂商证书名单（只读一次）+ 已安装软件属于哪个厂商（按软件缓存，读签名比较慢）。
    /// </summary>
    internal sealed class VendorIndex
    {
        public static VendorIndex Shared { get; } = new VendorIndex();

        private readonly object _lock = new object();
        private Task<List<BlockVendor>> _vendors;
        private readonly ConcurrentDictionary<string, VendorMatch> _matches = new ConcurrentDictionary<string, VendorMatch>(StringComparer.OrdinalIgnoreCase);

        /// <summary>厂商的拦截状态变了（任一页面改的）。</summary>
        public event EventHandler BlockStateChanged;

        public Task<List<BlockVendor>> VendorsAsync()
        {
            lock (_lock)
            {
                if (_vendors == null || _vendors.IsFaulted)
                    _vendors = Task.Run(() => CertCatalog.Load());
                return _vendors;
            }
        }

        /// <summary>重新读取系统里的拦截状态（名单本身不变）。</summary>
        public async Task RefreshStateAsync()
        {
            var vendors = await VendorsAsync();
            await Task.Run(() => CertBlocker.RefreshState(vendors));
        }

        /// <summary>找出名单厂商的软件。结果按软件的注册表位置 + 卸载程序缓存，重新读取列表时不用再读签名。</summary>
        public async Task<Dictionary<InstalledApp, VendorMatch>> MatchAsync(IList<InstalledApp> apps)
        {
            var vendors = await VendorsAsync();
            return await Task.Run(() =>
            {
                var result = new Dictionary<InstalledApp, VendorMatch>();
                foreach (var app in apps)
                {
                    var key = app.Key + "|" + app.UninstallerFile + "|" + app.InstallLocation;
                    var match = _matches.GetOrAdd(key, _ => VendorMatcher.Match(app, vendors));
                    if (match != null)
                        result[app] = match;
                }
                return result;
            });
        }

        public async Task BlockAsync(BlockVendor vendor, bool block)
        {
            await Task.Run(() =>
            {
                if (block)
                    CertBlocker.Block(vendor);
                else
                    CertBlocker.Unblock(vendor);
            });
            BlockStateChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>名单更新了：下次重新读取名单，重新认软件。</summary>
        public void Reload()
        {
            lock (_lock)
                _vendors = null;
            _matches.Clear();
        }

        public async Task<BlockVendor> FindAsync(string id) => (await VendorsAsync()).FirstOrDefault(v => v.Id == id);

        /// <summary>截图模式：直接用给定的名单。</summary>
        internal void UsePreview(List<BlockVendor> vendors)
        {
            lock (_lock)
                _vendors = Task.FromResult(vendors);
        }
    }
}
