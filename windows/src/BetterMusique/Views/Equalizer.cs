using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Track = BetterMusique.Core.Model.Track;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Ui;

namespace BetterMusique.Views;

/// <summary>Curseur vertical en verre (-12…+12 dB). Double-clic = 0 dB. Flèches ↑↓ au clavier.</summary>
public sealed class GlassVerticalSlider : StackPanel
{
    readonly Surface surface;
    readonly TextBlock valueText;
    public Action<double>? Changed;

    public GlassVerticalSlider(string label, double height)
    {
        Spacing = 6;
        surface = new Surface(this) { Width = 34, Height = height };
        valueText = K.Text("0", 10, FontWeight.SemiBold, "BM.Text2");
        valueText.HorizontalAlignment = HorizontalAlignment.Center;
        valueText.Height = 12;
        Children.Add(valueText);
        Children.Add(surface);
        Children.Add(K.Text(label, 10, FontWeight.Medium, "BM.Text2").With(t => t.HorizontalAlignment = HorizontalAlignment.Center));
        Focusable = true;
        ToolTip.SetTip(this, label.All(char.IsLetter) ? $"{label} · double-clic pour 0 dB" : $"{label} Hz · double-clic pour 0 dB");
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Up) { Set(Value + 0.5, true); e.Handled = true; }
            if (e.Key == Key.Down) { Set(Value - 0.5, true); e.Handled = true; }
        };
    }

    public double Value { get; private set; }
    public bool Enabled { get => surface.On; set { surface.On = value; Opacity = value ? 1 : 0.55; surface.InvalidateVisual(); } }

    public void Set(double v, bool notify)
    {
        v = Math.Round(Math.Clamp(v, -12, 12) * 2, MidpointRounding.AwayFromZero) / 2;
        if (v == Value && !notify) return;
        Value = v;
        valueText.Text = v == 0 ? "0" : (v > 0 ? "+" : "−") + (v % 1 == 0 ? Math.Abs(v).ToString("0") : Math.Abs(v).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")));
        surface.InvalidateVisual();
        if (notify) Changed?.Invoke(v);
    }

    sealed class Surface(GlassVerticalSlider owner) : Control
    {
        public bool On = true;
        bool dragging, hovering;
        const double Knob = 22;

        double Travel => Bounds.Height - Knob;

        public override void Render(DrawingContext ctx)
        {
            var w = Bounds.Width;
            var cx = w / 2;
            var frac = (owner.Value + 12) / 24;
            var y = Travel * (1 - frac);
            var zeroY = Travel * 0.5 + Knob / 2;
            var stroke = this.FindResource("BM.Stroke") as IBrush ?? Brushes.Gray;
            var glass = this.FindResource("BM.Glass") as IBrush ?? Brushes.Gray;
            // Rail
            ctx.DrawRectangle(glass, new Pen(stroke, 1), new RoundedRect(new Rect(cx - 4, 0, 8, Bounds.Height), 4));
            // Remplissage depuis 0 dB
            var top = Math.Min(zeroY, y + Knob / 2);
            var bottom = Math.Max(zeroY, y + Knob / 2);
            ctx.DrawRectangle(new SolidColorBrush(K.AccentColor, On ? 0.85 : 0.3), null, new RoundedRect(new Rect(cx - 2, top, 4, Math.Max(0, bottom - top)), 2));
            // Repère 0 dB
            var text2 = this.FindResource("BM.Text3") as IBrush ?? Brushes.Gray;
            ctx.DrawRectangle(text2, null, new Rect(cx - 7, zeroY, 14, 1));
            // Bouton
            var scale = dragging ? 1.15 : hovering ? 1.06 : 1;
            var r = Knob / 2 * scale;
            var center = new Point(cx, y + Knob / 2);
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), null, center + new Point(0, 1), r + 1, r + 1);
            ctx.DrawEllipse(glass, null, center, r, r);
            if (On) ctx.DrawEllipse(new SolidColorBrush(K.AccentColor, dragging ? 0.45 : 0.25), null, center, r, r);
            ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Colors.White, owner.IsFocused ? 0.7 : 0.3), owner.IsFocused ? 1.5 : 0.75), center, r - 0.5, r - 0.5);
        }

        void Update(PointerEventArgs e)
        {
            var p = e.GetPosition(this);
            var f = 1 - Math.Clamp((p.Y - Knob / 2) / Math.Max(1, Travel), 0, 1);
            owner.Set(-12 + f * 24, true);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (e.ClickCount == 2) { owner.Set(0, true); e.Handled = true; return; }
            dragging = true;
            e.Pointer.Capture(this);
            owner.Focus();
            Update(e);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (dragging) Update(e);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            dragging = false;
            e.Pointer.Capture(null);
            InvalidateVisual();
        }

        protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); hovering = true; InvalidateVisual(); }
        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); hovering = false; InvalidateVisual(); }
    }
}

/// <summary>Égaliseur complet (Réglages ▸ Audio) ou compact (lecteur plein écran).</summary>
public sealed class EqualizerPanel : StackPanel
{
    static AppModel M => App.Model;
    readonly bool compact;
    readonly ToggleSwitch toggle = new() { OnContent = null, OffContent = null };
    readonly GlassVerticalSlider preamp;
    readonly GlassVerticalSlider[] bands = new GlassVerticalSlider[10];
    readonly Button presetButton;
    readonly TextBlock presetLabel;
    readonly ContentControl customList = new();
    bool syncing;

    public EqualizerPanel(bool compact = false)
    {
        this.compact = compact;
        Spacing = compact ? 12 : 16;
        var h = compact ? 130 : 180;

        toggle.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            var on = toggle.IsChecked == true;
            M.Settings.Update(d => d.EqEnabled = on);
        };
        presetLabel = K.Text("Personnalisé", 13);
        presetLabel.MinWidth = compact ? 110 : 140;
        presetButton = K.Button(K.Row(8, K.Icon(G.Equalizer, 12, null), presetLabel, K.Icon(G.ChevronDown, 9, null)), () => { }, "glass", "Choisir un préréglage");
        var menu = new MenuFlyout();
        menu.Opening += (_, _) => FillPresets(menu);
        presetButton.Flyout = menu;

        var head = new DockPanel();
        var right = K.Row(10, presetButton,
            compact ? null : K.Button(K.Label(G.Save, "Enregistrer…"), SavePreset, "glass", "Enregistrer ces réglages comme préréglage personnel"));
        head.Children.Add(right.Dock(Dock.Right));
        head.Children.Add(K.Row(10, toggle, K.Text("Égaliseur", compact ? 14 : 15, FontWeight.SemiBold)));
        Children.Add(head);

        preamp = new GlassVerticalSlider("Préampli", h) { Changed = v => M.Settings.SetPreamp(v) };
        var sliders = new StackPanel { Orientation = Orientation.Horizontal, Spacing = compact ? 4 : 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
        sliders.Children.Add(preamp);
        sliders.Children.Add(new Border { Width = 1, Height = compact ? 120 : 170, Margin = new Thickness(compact ? 2 : 6, 0), VerticalAlignment = VerticalAlignment.Center }.Res(Border.BackgroundProperty, "BM.Stroke"));
        for (var i = 0; i < 10; i++)
        {
            var band = i;
            bands[i] = new GlassVerticalSlider(EQPreset.FrequencyLabels[i], h) { Changed = v => M.Settings.SetBand(band, v) };
            sliders.Children.Add(bands[i]);
        }
        Children.Add(K.Glass(sliders, 20, new Thickness(10, compact ? 8 : 12)));

        if (!compact)
        {
            Children.Add(K.Note(K.Icon(G.Info, 12, "BM.Text2"),
                K.Wrap("Changement immédiat, sans coupure. Un limiteur évite la saturation quand vous montez des bandes. Double-clic sur un curseur : 0 dB.", 11)));
            Children.Add(customList);
        }
        this.Watch(M.Settings, [nameof(M.Settings.Data)], Sync);
    }

    void Sync()
    {
        var d = M.Settings.Data;
        syncing = true;
        toggle.IsChecked = d.EqEnabled;
        syncing = false;
        preamp.Set(d.EqPreamp, false);
        preamp.Enabled = d.EqEnabled;
        for (var i = 0; i < 10; i++) { bands[i].Set(d.EqBands[i], false); bands[i].Enabled = d.EqEnabled; }
        presetLabel.Text = d.AllPresets.FirstOrDefault(p => p.Id == d.EqPresetID)?.Name ?? "Personnalisé";
        if (!compact) customList.Content = CustomRows(d);
    }

    void FillPresets(MenuFlyout menu)
    {
        var d = M.Settings.Data;
        menu.Items.Clear();
        menu.Items.Add(new MenuItem { Header = "Préréglages", IsEnabled = false });
        foreach (var p in EQPreset.BuiltIn) menu.Items.Add(K.Item(p.Name, () => M.Settings.ApplyPreset(p), check: d.EqPresetID == p.Id));
        if (d.CustomPresets.Count > 0)
        {
            menu.Items.Add(K.Sep());
            menu.Items.Add(new MenuItem { Header = "Mes préréglages", IsEnabled = false });
            foreach (var p in d.CustomPresets) menu.Items.Add(K.Item(p.Name, () => M.Settings.ApplyPreset(p), check: d.EqPresetID == p.Id));
        }
    }

    async void SavePreset()
    {
        var d = M.Settings.Data;
        var current = d.CustomPresets.FirstOrDefault(p => p.Id == d.EqPresetID)?.Name ?? "";
        var name = await Dialogs.Prompt(this, "Nouveau préréglage",
            "Les 10 bandes et le préampli actuels seront mémorisés. Un nom déjà utilisé met à jour ce préréglage.", current, "Enregistrer");
        if (name != null) M.Settings.SaveCustomPreset(name);
    }

    Control? CustomRows(SettingsData d)
    {
        if (d.CustomPresets.Count == 0) return null;
        var col = new StackPanel { Spacing = 4 };
        col.Children.Add(K.Text("Mes préréglages", 13, FontWeight.SemiBold).Margin(0, 4, 0, 4));
        foreach (var p in d.CustomPresets)
        {
            var preset = p;
            var active = d.EqPresetID == p.Id;
            var mark = K.Icon(active ? G.CircleFill : G.CircleRing, 13, active ? null : "BM.Text2");
            if (active) mark.Foreground = K.Accent;
            var buttons = K.Row(6,
                K.Button("Appliquer", () => M.Settings.ApplyPreset(preset), "glass small"),
                K.IconButton(G.Rename, async () =>
                {
                    var name = await Dialogs.Prompt(this, "Renommer le préréglage", null, preset.Name, "Renommer");
                    if (name != null) M.Settings.RenameCustomPreset(preset.Id, name);
                }, "Renommer", 28, 11),
                K.IconButton(G.Delete, async () =>
                {
                    if (await Dialogs.Confirm(this, $"Supprimer « {preset.Name} » ?", null, "Supprimer", true)) M.Settings.DeleteCustomPreset(preset.Id);
                }, "Supprimer", 28, 11));
            var row = new DockPanel { Children = { buttons.Dock(Dock.Right), mark.Dock(Dock.Left).Margin(0, 0, 10, 0), K.Text(p.Name, 13) } };
            col.Children.Add(K.Glass(row, 12, new Thickness(10, 5)));
        }
        return col;
    }
}
