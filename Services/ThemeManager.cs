using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace DesktopDisplayBoard.Services
{
    public class Theme
    {
        public string Name { get; set; }
        public bool IsDark { get; set; }
        public string BgTop, BgBottom, Card, CardHover, Border, Text, SubText, Accent, Accent2, Input;
        public string Danger = "#F05D6C", Warning = "#F5A524", Success = "#2BC48A";

        // used by the theme picker swatches
        public Brush PreviewBackground => Gradient(BgTop, BgBottom, vertical: true);
        public Brush PreviewAccent => Gradient(Accent, Accent2, vertical: false);
        public Brush PreviewCard => Solid(Card);

        internal static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        internal static Brush Solid(string hex, byte? alpha = null)
        {
            var c = C(hex);
            if (alpha.HasValue) c.A = alpha.Value;
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        internal static Brush Gradient(string a, string b, bool vertical)
        {
            var g = new LinearGradientBrush(C(a), C(b), vertical ? new Point(0, 0) : new Point(0, 0),
                                            vertical ? new Point(0, 1) : new Point(1, 1));
            g.Freeze();
            return g;
        }
    }

    public static class ThemeManager
    {
        public static readonly IReadOnlyList<Theme> Themes = new List<Theme>
        {
            new Theme { Name = "Midnight", IsDark = true,  BgTop = "#191A24", BgBottom = "#13141C", Card = "#232533", CardHover = "#2B2E40", Border = "#30334A", Text = "#ECEDF6", SubText = "#8E92AA", Accent = "#7C6CFF", Accent2 = "#4F8BFF", Input = "#1E2030" },
            new Theme { Name = "Daylight", IsDark = false, BgTop = "#F8F9FD", BgBottom = "#EEF1F8", Card = "#FFFFFF", CardHover = "#F4F6FC", Border = "#E1E5EF", Text = "#1D2130", SubText = "#6A7086", Accent = "#5B5BF0", Accent2 = "#3B82F6", Input = "#FFFFFF" },
            new Theme { Name = "Ocean",    IsDark = true,  BgTop = "#0E2232", BgBottom = "#0A1A27", Card = "#143349", CardHover = "#1A3D56", Border = "#214964", Text = "#E6F4FF", SubText = "#86A9C2", Accent = "#2EC4D6", Accent2 = "#3B82F6", Input = "#102B3E" },
            new Theme { Name = "Sunset",   IsDark = true,  BgTop = "#2E1828", BgBottom = "#231320", Card = "#3E2234", CardHover = "#4A2A3F", Border = "#573148", Text = "#FFEFF4", SubText = "#C99AAE", Accent = "#FF7A59", Accent2 = "#FF4F8B", Input = "#341C2C", Warning = "#FFC44D" },
            new Theme { Name = "Forest",   IsDark = true,  BgTop = "#12201A", BgBottom = "#0E1913", Card = "#1B2E24", CardHover = "#22382C", Border = "#2B4436", Text = "#E8F5EC", SubText = "#8DB09A", Accent = "#3DDC84", Accent2 = "#1FB59A", Input = "#16271E", Success = "#3DDC84" },
            new Theme { Name = "Lavender", IsDark = false, BgTop = "#F8F4FF", BgBottom = "#EEE7FF", Card = "#FFFFFF", CardHover = "#F8F4FF", Border = "#E2D8FA", Text = "#2B2140", SubText = "#7A6E95", Accent = "#8B5CF6", Accent2 = "#EC4899", Input = "#FFFFFF" },
            new Theme { Name = "Mocha",    IsDark = true,  BgTop = "#221D19", BgBottom = "#1B1714", Card = "#2F2823", CardHover = "#382F29", Border = "#463A31", Text = "#F3EAE2", SubText = "#B09F90", Accent = "#D9A066", Accent2 = "#E07A5F", Input = "#28221E" },
            new Theme { Name = "Mint",     IsDark = false, BgTop = "#F4FBF8", BgBottom = "#E7F5EE", Card = "#FFFFFF", CardHover = "#F3FAF7", Border = "#D3EADF", Text = "#17322A", SubText = "#5E7D72", Accent = "#10B981", Accent2 = "#06B6D4", Input = "#FFFFFF" },
        };

        public static Theme Current { get; private set; }

        public static Theme Find(string name)
            => Themes.FirstOrDefault(t => t.Name == name) ?? Themes[0];

        public static void Apply(string name)
        {
            var t = Find(name);
            Current = t;
            var r = Application.Current.Resources;

            r["BgBrush"] = Theme.Gradient(t.BgTop, t.BgBottom, vertical: true);
            r["CardBrush"] = Theme.Solid(t.Card);
            r["CardHoverBrush"] = Theme.Solid(t.CardHover);
            r["LineBrush"] = Theme.Solid(t.Border);
            r["TextBrush"] = Theme.Solid(t.Text);
            r["SubTextBrush"] = Theme.Solid(t.SubText);
            r["InputBrush"] = Theme.Solid(t.Input);
            r["AccentBrush"] = Theme.Solid(t.Accent);
            r["AccentSoftBrush"] = Theme.Solid(t.Accent, (byte)(t.IsDark ? 0x33 : 0x22));
            r["AccentGradientBrush"] = Theme.Gradient(t.Accent, t.Accent2, vertical: false);
            r["OnAccentBrush"] = Theme.Solid("#FFFFFF");
            r["DangerBrush"] = Theme.Solid(t.Danger);
            r["DangerSoftBrush"] = Theme.Solid(t.Danger, 0x2A);
            r["WarningBrush"] = Theme.Solid(t.Warning);
            r["WarningSoftBrush"] = Theme.Solid(t.Warning, 0x2A);
            r["SuccessBrush"] = Theme.Solid(t.Success);
            r["SuccessSoftBrush"] = Theme.Solid(t.Success, 0x2A);
            r["ScrimBrush"] = Theme.Solid(t.IsDark ? "#000000" : "#1D2130", (byte)(t.IsDark ? 0x99 : 0x55));
            r["ShadowColor"] = t.IsDark ? Colors.Black : Theme.C("#8088A0");
        }
    }
}
