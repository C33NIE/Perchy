using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace Perchy
{
    /// <summary>A colour palette for the board.</summary>
    public class Theme
    {
        public string Name { get; set; }
        public bool IsDark { get; set; }
        public string BgTop, BgBottom, Column, Card, CardHover, Border, Text, SubText, Accent, Accent2, Input;
        public string Danger = "#E5717B", Warning = "#E0A85A", Success = "#5BBE8E";
        /// <summary>The "Now" card is a piece of paper on the board: its colour and ink.</summary>
        public string Paper = "#F3EFE6", PaperText = "#24232B", PaperSub = "#7A766D";
        /// <summary>Hairlines between tasks in the Next list.</summary>
        public string Rule;
        /// <summary>"" for the normal look, or "retro" / "notebook" for the old-school themes (extra styles in MainWindow).</summary>
        public string Look = "";
        public string DisplayFont = "Georgia, Cambria, Times New Roman, serif";
        public string TitleFont;   // null = the normal UI font

        public IBrush PreviewBackground => ThemeManager.Gradient(BgTop, BgBottom, true);
        public IBrush PreviewAccent => ThemeManager.Gradient(Accent, Accent2, false);
        public IBrush PreviewCard => ThemeManager.Solid(Card);
    }

    public class ThemeChoice
    {
        public Theme Theme { get; set; }
        public bool IsSelected { get; set; }
    }

    public static class ThemeManager
    {
        // Calm palettes: low contrast between surfaces, muted accents, nothing pure black or white text.
        public static readonly IReadOnlyList<Theme> Themes = new List<Theme>
        {
            new Theme { Name = "Midnight", IsDark = true,  BgTop = "#17181E", BgBottom = "#141519", Column = "#1C1D24", Card = "#24252E", CardHover = "#2A2B35", Border = "#2C2D37", Text = "#E4E4EA", SubText = "#8A8B97", Accent = "#8B8DF2", Accent2 = "#7AA2F0", Input = "#1E1F26" },
            new Theme { Name = "Daylight", IsDark = false, BgTop = "#F7F6F3", BgBottom = "#F2F1ED", Column = "#ECEBE6", Card = "#FFFFFF", CardHover = "#EFEEE9", Border = "#E2E0DA", Text = "#2A2A30", SubText = "#77767E", Accent = "#5E63D8", Accent2 = "#6C8EE0", Input = "#FFFFFF", Danger = "#D2555F", Warning = "#C08326", Success = "#3E9F70", Paper = "#FFFDF8" },
            new Theme { Name = "Ocean",    IsDark = true,  BgTop = "#141B22", BgBottom = "#11171D", Column = "#19222A", Card = "#202B34", CardHover = "#26323C", Border = "#2A3640", Text = "#DEE7EE", SubText = "#8397A6", Accent = "#5BB5C9", Accent2 = "#6E9FD8", Input = "#18212A", Paper = "#ECEFEA", PaperText = "#1D2A33", PaperSub = "#6D7B80" },
            new Theme { Name = "Sunset",   IsDark = true,  BgTop = "#1F1719", BgBottom = "#1A1315", Column = "#251C1F", Card = "#2E2427", CardHover = "#352A2E", Border = "#3A2E32", Text = "#F0E4E6", SubText = "#A8949A", Accent = "#E08A7A", Accent2 = "#D97A9A", Input = "#241B1E", Paper = "#F6ECE4", PaperText = "#2D2125", PaperSub = "#86737A" },
            new Theme { Name = "Forest",   IsDark = true,  BgTop = "#161B18", BgBottom = "#121714", Column = "#1B211D", Card = "#222A25", CardHover = "#28312B", Border = "#2C352F", Text = "#E2EAE4", SubText = "#8B9C90", Accent = "#7FBF97", Accent2 = "#6FB0A6", Input = "#19201C", Paper = "#EFEFE3", PaperText = "#1F2A23", PaperSub = "#6F7A70", Success = "#5BBE8E" },
            new Theme { Name = "Lavender", IsDark = false, BgTop = "#F7F5FA", BgBottom = "#F2EFF7", Column = "#ECE8F3", Card = "#FFFFFF", CardHover = "#EFEBF5", Border = "#E2DDEB", Text = "#2C2836", SubText = "#7A7387", Accent = "#8A6FD1", Accent2 = "#B070B8", Input = "#FFFFFF", Danger = "#D2555F", Warning = "#C08326", Success = "#3E9F70", Paper = "#FFFDFA" },
            new Theme { Name = "Mocha",    IsDark = true,  BgTop = "#1C1916", BgBottom = "#181512", Column = "#221E1A", Card = "#2A2521", CardHover = "#312B26", Border = "#352F29", Text = "#EEE6DD", SubText = "#A3968A", Accent = "#D2A06E", Accent2 = "#CF8466", Input = "#201C18", Paper = "#F2E8D8", PaperText = "#2B231C", PaperSub = "#857867" },
            new Theme { Name = "Mint",     IsDark = false, BgTop = "#F4F7F5", BgBottom = "#EFF4F1", Column = "#E7EEEA", Card = "#FFFFFF", CardHover = "#E9F0EC", Border = "#DCE5E0", Text = "#23302A", SubText = "#6E7F76", Accent = "#3E9F7E", Accent2 = "#3E95A8", Input = "#FFFFFF", Danger = "#D2555F", Warning = "#C08326", Success = "#3E9F70", Paper = "#FFFEFA" },

            // old school: a 90s desktop, and a paper notebook
            new Theme { Name = "Retro",    IsDark = false, Look = "retro", BgTop = "#C0C0C0", BgBottom = "#C0C0C0", Column = "#C0C0C0", Card = "#FFFFFF", CardHover = "#E6E6E6", Border = "#808080", Text = "#000000", SubText = "#404040", Accent = "#000080", Accent2 = "#1084D0", Input = "#FFFFFF", Danger = "#C00000", Warning = "#806000", Success = "#008000",
                        Paper = "#FFFFE1", PaperText = "#000000", PaperSub = "#404040", Rule = "#DFDFDF", DisplayFont = "Tahoma, Microsoft Sans Serif, Verdana, sans-serif", TitleFont = "Tahoma, Microsoft Sans Serif, Verdana, sans-serif" },
            new Theme { Name = "Notebook", IsDark = false, Look = "notebook", BgTop = "#FBF7EC", BgBottom = "#F7F1E2", Column = "#F4EDDB", Card = "#FFFDF6", CardHover = "#F3ECDA", Border = "#E3D9C1", Text = "#23304D", SubText = "#7D7563", Accent = "#2F55A4", Accent2 = "#3F6BC0", Input = "#FFFDF6", Danger = "#C2453D", Warning = "#B5731B", Success = "#3D8A5A",
                        Paper = "#FFFFFF", PaperText = "#1E2A47", PaperSub = "#7D7563", Rule = "#C6D6EC", TitleFont = "Courier New, Courier, monospace" },
        };

        public static Theme Current { get; private set; }

        public static Theme Find(string name) => Themes.FirstOrDefault(t => t.Name == name) ?? Themes[0];

        internal static Color C(string hex) => Color.Parse(hex);

        internal static IBrush Solid(string hex, byte? alpha = null)
        {
            var c = C(hex);
            if (alpha.HasValue) c = new Color(alpha.Value, c.R, c.G, c.B);
            return new SolidColorBrush(c).ToImmutable();
        }

        internal static IBrush Gradient(string a, string b, bool vertical) => new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = vertical ? new RelativePoint(0, 1, RelativeUnit.Relative) : new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(C(a), 0), new GradientStop(C(b), 1) },
        }.ToImmutable();

        public static void Apply(string name)
        {
            var t = Find(name);
            Current = t;
            var app = Application.Current;
            if (app == null) return;
            app.RequestedThemeVariant = t.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
            var r = app.Resources;

            var text = Solid(t.Text);
            var sub = Solid(t.SubText);
            var input = Solid(t.Input);
            var line = Solid(t.Border);
            var accent = Solid(t.Accent);
            var card = Solid(t.Card);

            r["BgBrush"] = Gradient(t.BgTop, t.BgBottom, true);
            r["CardBrush"] = card;
            r["CardHoverBrush"] = Solid(t.CardHover);
            r["ColumnBrush"] = Solid(t.Column);
            r["CardLineBrush"] = t.IsDark ? Solid("#FFFFFF", 0x08) : Solid(t.Border, 0xB0);
            r["LineBrush"] = line;
            r["TextBrush"] = text;
            r["SubTextBrush"] = sub;
            r["InputBrush"] = input;
            r["AccentBrush"] = accent;
            r["AccentSoftBrush"] = Solid(t.Accent, (byte)(t.IsDark ? 0x33 : 0x22));
            r["AccentGradientBrush"] = Gradient(t.Accent, t.Accent2, false);
            r["PreviewColumnBrush"] = Solid(t.Column);
            r["OnAccentBrush"] = Solid("#FFFFFF");
            r["DangerBrush"] = Solid(t.Danger);
            r["DangerSoftBrush"] = Solid(t.Danger, 0x2A);
            r["WarningBrush"] = Solid(t.Warning);
            r["WarningSoftBrush"] = Solid(t.Warning, 0x2A);
            r["SuccessBrush"] = Solid(t.Success);
            r["SuccessSoftBrush"] = Solid(t.Success, 0x2A);
            r["ScrimBrush"] = Solid(t.IsDark ? "#000000" : "#1D2130", (byte)(t.IsDark ? 0x99 : 0x55));
            r["ShadowColor"] = t.IsDark ? Color.Parse("#66000000") : Color.Parse("#408088A0");

            // the Now card (paper) and the Next list
            r["PaperBrush"] = Solid(t.Paper);
            r["PaperTextBrush"] = Solid(t.PaperText);
            r["PaperSubBrush"] = Solid(t.PaperSub);
            r["PaperLineBrush"] = Solid(t.PaperText, 0x22);
            // a strip of translucent kraft tape
            r["TapeBrush"] = Solid("#D3C39C", (byte)(t.IsDark ? 0xC8 : 0x8C));
            r["RuleBrush"] = t.Rule != null ? Solid(t.Rule) : t.IsDark ? Solid("#FFFFFF", 0x0E) : Solid(t.Border);
            r["PaperShadow"] = BoxShadows.Parse(t.Look == "retro" ? "2 2 0 0 #000000"
                : t.IsDark ? "0 1 1 0 #30000000, 0 10 24 -6 #A0000000" : "0 1 1 0 #14000000, 0 10 22 -8 #40505870");
            r["DisplayFont"] = new FontFamily(t.DisplayFont);
            r["TitleFont"] = t.TitleFont != null ? new FontFamily(t.TitleFont) : (object)Application.Current.Resources["UiFont"];

            // Fluent text boxes, menus and tooltips pick these up
            r["SystemAccentColor"] = C(t.Accent);
            r["TextControlBackground"] = input;
            r["TextControlBackgroundPointerOver"] = input;
            r["TextControlBackgroundFocused"] = input;
            r["TextControlBorderBrush"] = line;
            r["TextControlBorderBrushPointerOver"] = sub;
            r["TextControlBorderBrushFocused"] = accent;
            r["TextControlForeground"] = text;
            r["TextControlForegroundPointerOver"] = text;
            r["TextControlForegroundFocused"] = text;
            r["TextControlPlaceholderForeground"] = sub;
            r["TextControlPlaceholderForegroundPointerOver"] = sub;
            r["TextControlPlaceholderForegroundFocused"] = sub;
            r["TextControlSelectionHighlightColor"] = accent;
            r["MenuFlyoutPresenterBackground"] = card;
            r["MenuFlyoutPresenterBorderBrush"] = line;
            r["FlyoutPresenterBackground"] = card;
            r["FlyoutBorderThemeBrush"] = line;
            r["ToolTipBackground"] = card;
            r["ToolTipForeground"] = text;
            r["ToolTipBorderBrush"] = line;
        }
    }
}
