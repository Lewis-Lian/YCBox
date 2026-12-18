using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace YCBox.App.Apps
{
    /// <summary>结果前面的小圆标：成功是绿底对勾，有问题是琥珀色底感叹号。</summary>
    public sealed class ResultBadge : Grid
    {
        public static readonly DependencyProperty OkProperty = DependencyProperty.Register(
            nameof(Ok), typeof(bool), typeof(ResultBadge), new PropertyMetadata(false, (d, e) => ((ResultBadge)d).Update()));

        private readonly Ellipse _circle = new Ellipse();
        private readonly Path _mark = new Path
        {
            Stroke = Brushes.White,
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 16,
            Height = 16,
        };

        public ResultBadge()
        {
            Width = 16;
            Height = 16;
            VerticalAlignment = VerticalAlignment.Center;
            Children.Add(_circle);
            Children.Add(_mark);
            Update();
        }

        public bool Ok
        {
            get => (bool)GetValue(OkProperty);
            set => SetValue(OkProperty, value);
        }

        private void Update()
        {
            _circle.SetResourceReference(Shape.FillProperty, Ok ? "SuccessBrush" : "WarnBrush");
            _mark.Data = Geometry.Parse(Ok ? "M 4.8,8.2 L 7,10.4 L 11.2,6" : "M 8,4.5 V 8.8 M 8,11.3 V 11.4");
        }
    }
}
