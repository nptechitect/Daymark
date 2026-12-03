namespace DailyLogger;

internal static class AppTheme
{
    public static readonly Color Background = Color.FromArgb(244, 247, 250);
    public static readonly Color Ink = Color.FromArgb(25, 42, 56);
    public static readonly Color Muted = Color.FromArgb(88, 106, 122);
    public static readonly Color Accent = Color.FromArgb(0, 112, 112);

    public static Icon LoadIcon()
    {
        using var stream = typeof(AppTheme).Assembly.GetManifestResourceStream("DailyLogger.App.ico")!;
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    public static void Apply(Form form)
    {
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.Font = new Font("Segoe UI", 10);
        form.BackColor = Background;
        form.ForeColor = Ink;
        form.Icon = LoadIcon();
        form.Disposed += (_, _) => form.Icon?.Dispose();
    }

    public static Label Label(string text, float size = 10, bool bold = false) => new()
    {
        Text = text, AutoSize = true, UseMnemonic = false,
        Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
        ForeColor = bold ? Ink : Muted, Margin = new Padding(0, 0, 0, 12)
    };

    public static void StyleButton(Button button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Color.FromArgb(205, 216, 224);
        button.BackColor = primary ? Accent : Color.White;
        button.ForeColor = primary ? Color.White : Ink;
        button.Cursor = Cursors.Hand;
        button.Height = 38;
    }
}
