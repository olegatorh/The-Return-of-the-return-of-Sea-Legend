using Godot;

namespace SeaDogs;

/// <summary>
/// On-screen frame counter (port addition): top-right corner, fps and the worst frame time of the last half second (stutters show there, not in the mean).
/// settings.ini [video] ShowFps = 1 (default) | 0; Ctrl+F11 toggles it while playing. Hidden in test runs with screenshots (--shot*).
/// Note: with v-sync on (Godot's default) the fps stops at the monitor's refresh rate.
/// </summary>
public partial class FpsCounter : CanvasLayer
{
    readonly Label label = new();
    double acc, worst;
    int frames;

    public FpsCounter(bool visible)
    {
        Name = "FpsCounter";
        Layer = 120;
        Visible = visible;
        label.AddThemeFontSizeOverride("font_size", 18);
        label.AddThemeColorOverride("font_color", new Color(1f, 1f, 0.6f));
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 5);
        label.HorizontalAlignment = HorizontalAlignment.Right;
        label.AnchorLeft = 1f; label.AnchorRight = 1f;
        label.OffsetLeft = -260f; label.OffsetRight = -10f; label.OffsetTop = 6f;
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        AddChild(label);
        ProcessMode = ProcessModeEnum.Always;          // also in pause / menus
    }

    public override void _Process(double delta)
    {
        acc += delta; frames++;
        if (delta > worst) worst = delta;
        if (acc < 0.5) return;
        label.Text = $"{frames / acc:0} FPS  ({worst * 1000:0} ms max)";
        acc = 0; frames = 0; worst = 0;
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, CtrlPressed: true } k && k.PhysicalKeycode == Key.F11)
        {
            Visible = !Visible;
            GetViewport().SetInputAsHandled();
        }
    }
}
