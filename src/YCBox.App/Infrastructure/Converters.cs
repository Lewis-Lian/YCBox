using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using YCBox.App.ViewModels;
using FluentCleaner.Models;

namespace YCBox.App.Infrastructure
{
    /// <summary>把比例（double）转成 Grid 的星号宽度，用于容量条和分类条。</summary>
    public sealed class StarLengthConverter : IValueConverter
    {
        public static readonly StarLengthConverter Instance = new StarLengthConverter();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var v = value is double d && d > 0 && !double.IsNaN(d) ? d : 0;
            return new GridLength(v, GridUnitType.Star);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    /// <summary>分组标题里的合计大小。绑定 Items 和 ItemCount，删除条目后会重新计算。</summary>
    public sealed class GroupBytesConverter : IMultiValueConverter
    {
        public static readonly GroupBytesConverter Instance = new GroupBytesConverter();

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var items = values.Length > 0 ? values[0] as IEnumerable : null;
            var total = items?.OfType<CleanupItemViewModel>().Sum(i => i.Bytes) ?? 0;
            return ScanResult.FormatBytes(total);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => null;
    }

    /// <summary>true → Collapsed，false → Visible。</summary>
    public sealed class InverseBoolToVisibilityConverter : IValueConverter
    {
        public static readonly InverseBoolToVisibilityConverter Instance = new InverseBoolToVisibilityConverter();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is bool b && b ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    /// <summary>空字符串或 null → Collapsed，否则 Visible。</summary>
    public sealed class NullToCollapsedConverter : IValueConverter
    {
        public static readonly NullToCollapsedConverter Instance = new NullToCollapsedConverter();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value == null || (value is string text && text.Length == 0) ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
