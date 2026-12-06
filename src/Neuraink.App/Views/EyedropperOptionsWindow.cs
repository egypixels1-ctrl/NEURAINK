using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.Views;

/// <summary>
/// The Eyedropper's options (a double click on the tool), like Illustrator's: how much of a picture it reads, what it takes
/// from a drawing (a tree: a box above checks or clears all those under it, and shows a dash when only some are checked),
/// and what it gives to the drawings picked.
/// </summary>
public sealed class EyedropperOptionsWindow : Window
{
    /// <summary>A box of the tree: a leaf reads and writes one option; a branch stands for those under it.</summary>
    private sealed class Node
    {
        public required CheckBox Box;
        public Func<bool>? Get;
        public Action<bool>? Set;
        public List<Node> Kids = [];
        public Node? Parent;
        public StackPanel? KidsPanel;
    }

    private readonly EyedropperOptions _o;
    private readonly ComboBox _sample = new() { Width = 170 };
    private bool _syncing;

    public EyedropperOptions? Answer { get; private set; }

    public EyedropperOptionsWindow(EyedropperOptions current)
    {
        _o = current.Copy();
        Title = Loc.T("Drop.Title");
        Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FlowDirection = LanguageService.CurrentFlow;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        var root = new StackPanel { Margin = new Thickness(18) };

        // how much of a picture it reads
        var sampleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        sampleRow.Children.Add(new TextBlock { Text = Loc.T("Drop.Sample"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        foreach (var k in new[] { "Drop.Point", "Drop.Avg3", "Drop.Avg5" }) _sample.Items.Add(Loc.T(k));
        _sample.SelectedIndex = _o.Sample >= 5 ? 2 : _o.Sample >= 3 ? 1 : 0;
        sampleRow.Children.Add(_sample);
        root.Children.Add(sampleRow);

        var cols = new Grid();
        cols.ColumnDefinitions.Add(new ColumnDefinition());
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        cols.ColumnDefinitions.Add(new ColumnDefinition());

        // what it takes
        var picks = new List<Node>
        {
            Branch("Drop.Appearance",
                Leaf("Drop.Transparency", () => _o.Opacity, v => _o.Opacity = v),
                Branch("Drop.Fill", Leaf("Drop.Color", () => _o.FillColor, v => _o.FillColor = v)),
                Branch("Drop.Stroke",
                    Leaf("Drop.Color", () => _o.StrokeColor, v => _o.StrokeColor = v),
                    Leaf("Drop.Weight", () => _o.StrokeWeight, v => _o.StrokeWeight = v)),
                Leaf("Drop.Brush", () => _o.Brush, v => _o.Brush = v)),
            Leaf("Drop.Character", () => _o.Character, v => _o.Character = v),
            Leaf("Drop.Paragraph", () => _o.Paragraph, v => _o.Paragraph = v),
        };
        // what it gives
        var gives = new List<Node>
        {
            Leaf("Drop.Appearance", () => _o.GiveAppearance, v => _o.GiveAppearance = v),
            Leaf("Drop.Character", () => _o.GiveCharacter, v => _o.GiveCharacter = v),
            Leaf("Drop.Paragraph", () => _o.GiveParagraph, v => _o.GiveParagraph = v),
        };
        var left = Column("Drop.Picks", picks);
        var right = Column("Drop.Applies", gives);
        Grid.SetColumn(right, 2);
        cols.Children.Add(left);
        cols.Children.Add(right);
        root.Children.Add(cols);
        foreach (var n in picks.Concat(gives)) Sync(n);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var ok = new Button { Content = Loc.T("Common.Ok"), MinWidth = 96, Padding = new Thickness(0, 6, 0, 6), IsDefault = true };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) =>
        {
            _o.Sample = _sample.SelectedIndex switch { 2 => 5, 1 => 3, _ => 1 };
            Answer = _o;
            DialogResult = true;
        };
        var cancel = new Button { Content = Loc.T("Common.Cancel"), MinWidth = 96, Padding = new Thickness(0, 6, 0, 6), IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
    }

    public static EyedropperOptions? Ask(Window? owner, EyedropperOptions current)
    {
        var w = new EyedropperOptionsWindow(current);
        if (owner != null) w.Owner = owner;
        return w.ShowDialog() == true ? w.Answer : null;
    }

    private FrameworkElement Column(string titleKey, List<Node> nodes)
    {
        var st = new StackPanel();
        st.Children.Add(new TextBlock { Text = Loc.T(titleKey), Margin = new Thickness(0, 0, 0, 6), Opacity = 0.85 });
        var list = new StackPanel { Margin = new Thickness(8) };
        foreach (var n in nodes) list.Children.Add(Row(n, 0));
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = list, MinHeight = 300 };
        frame.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        st.Children.Add(frame);
        return st;
    }

    /// <summary>A box of the tree, with ⌄ / › before a branch (it folds and opens what is under it).</summary>
    private FrameworkElement Row(Node n, int depth)
    {
        var all = new StackPanel();
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(depth * 18, 0, 0, 0) };
        if (n.Kids.Count > 0)
        {
            var fold = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Width = 18, VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand };
            fold.MouseLeftButtonUp += (_, _) =>
            {
                if (n.KidsPanel == null) return;
                bool open = n.KidsPanel.Visibility == Visibility.Visible;
                n.KidsPanel.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
                fold.Text = open ? (FlowDirection == FlowDirection.RightToLeft ? "" : "") : "";
            };
            line.Children.Add(fold);
        }
        else line.Children.Add(new FrameworkElement { Width = 18 });
        line.Children.Add(n.Box);
        all.Children.Add(line);
        if (n.Kids.Count > 0)
        {
            n.KidsPanel = new StackPanel();
            foreach (var k in n.Kids) n.KidsPanel.Children.Add(Row(k, depth + 1));
            all.Children.Add(n.KidsPanel);
        }
        return all;
    }

    private Node Leaf(string key, Func<bool> get, Action<bool> set)
    {
        var n = new Node { Box = NewBox(key), Get = get, Set = set };
        n.Box.Click += (_, _) => Clicked(n);
        return n;
    }

    private Node Branch(string key, params Node[] kids)
    {
        var n = new Node { Box = NewBox(key), Kids = kids.ToList() };
        foreach (var k in kids) k.Parent = n;
        n.Box.Click += (_, _) => Clicked(n);
        return n;
    }

    private static CheckBox NewBox(string key) => new() { Content = Loc.T(key), Margin = new Thickness(0, 1, 0, 1), MinHeight = 0, Padding = new Thickness(6, 0, 0, 0) };

    /// <summary>A box clicked: it and all under it take its new state; the boxes above show the sum.</summary>
    private void Clicked(Node n)
    {
        if (_syncing) return;
        bool on = n.Box.IsChecked == true;
        SetAll(n, on);
        var top = n;
        while (top.Parent != null) top = top.Parent;
        Sync(top);
    }

    private static void SetAll(Node n, bool on)
    {
        n.Set?.Invoke(on);
        foreach (var k in n.Kids) SetAll(k, on);
    }

    /// <summary>The boxes shown as the options are: a branch checked when all under it are, a dash when only some.</summary>
    private bool? Sync(Node n)
    {
        bool? state;
        if (n.Kids.Count == 0) state = n.Get?.Invoke() == true;
        else
        {
            var states = n.Kids.Select(Sync).ToList();
            state = states.All(s => s == true) ? true : states.All(s => s == false) ? false : null;
        }
        _syncing = true;
        n.Box.IsThreeState = state == null;
        n.Box.IsChecked = state;
        n.Box.IsThreeState = false;
        _syncing = false;
        return state;
    }
}
