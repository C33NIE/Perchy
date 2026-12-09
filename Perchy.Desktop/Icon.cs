using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Perchy
{
    /// <summary>
    /// A line icon drawn from 16×16 path data, coloured by the inherited Foreground.
    /// Used instead of an icon font so it looks the same on macOS and Windows.
    /// </summary>
    public class Icon : Control
    {
        public static readonly StyledProperty<Geometry> DataProperty =
            AvaloniaProperty.Register<Icon, Geometry>(nameof(Data));

        public static readonly StyledProperty<IBrush> ForegroundProperty =
            TextElement.ForegroundProperty.AddOwner<Icon>();

        public static readonly StyledProperty<double> ThicknessProperty =
            AvaloniaProperty.Register<Icon, double>(nameof(Thickness), 1.6);

        public static readonly StyledProperty<bool> FilledProperty =
            AvaloniaProperty.Register<Icon, bool>(nameof(Filled));

        public static readonly StyledProperty<double> SizeProperty =
            AvaloniaProperty.Register<Icon, double>(nameof(Size), 14);

        public Geometry Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
        public IBrush Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
        public double Thickness { get => GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
        public bool Filled { get => GetValue(FilledProperty); set => SetValue(FilledProperty, value); }
        public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

        static Icon()
        {
            AffectsRender<Icon>(DataProperty, ForegroundProperty, ThicknessProperty, FilledProperty);
            AffectsMeasure<Icon>(SizeProperty);
        }

        protected override Size MeasureOverride(Size availableSize) => new Size(Size, Size);

        public override void Render(DrawingContext context)
        {
            var data = Data;
            var brush = Foreground;
            if (data == null || brush == null) return;
            double scale = Size / 16.0;
            using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            {
                if (Filled)
                    context.DrawGeometry(brush, null, data);
                else
                    context.DrawGeometry(null, new Pen(brush, Thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), data);
            }
        }
    }
}
