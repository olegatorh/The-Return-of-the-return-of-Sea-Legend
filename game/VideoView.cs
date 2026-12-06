using System;
using System.IO;
using Godot;

namespace SeaDogs;

/// <summary>
/// The engine class CAviPlayer (message MSG_SET_VIDEO_PLAY 49000 with the file name "Storm.wmv"): plays the game's film full window over everything, black bars
/// keep its aspect. Godot plays only Ogg Theora, so <c>tools/convert_videos.ps1</c> converts RESOURCE\Videos\*.wmv to port\videos\*.ogv once. When the film ends the
/// script event ievntEndVideo is raised (the script itself raises it on a key press and then deletes the class, which frees this view).
/// </summary>
public partial class VideoView : CanvasLayer
{
    readonly string file;
    readonly Action onEnd;
    VideoStreamPlayer? player;
    bool ended;

    /// <summary>The converted film for a script name ("Storm.wmv" -> port\videos\Storm.ogv), or null when it was not converted.</summary>
    public static string? Find(string portDir, string scriptName)
    {
        if (System.Environment.GetEnvironmentVariable("SEADOGS_NOVIDEO") != null) return null;
        string p = Path.Combine(portDir, "videos", Path.GetFileNameWithoutExtension(scriptName.Replace((char)92, '/').Split('/')[^1]) + ".ogv");
        return File.Exists(p) ? p : null;
    }

    public VideoView(string file, Action onEnd) { this.file = file; this.onEnd = onEnd; Layer = 120; }

    public override void _Ready()
    {
        var black = new ColorRect { Color = Colors.Black };
        black.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(black);
        var stream = new VideoStreamTheora { File = file };
        player = new VideoStreamPlayer { Stream = stream, Expand = true };
        player.Finished += End;
        AddChild(player);
        player.Play();
        GD.Print("[video] playing " + Path.GetFileName(file));
    }

    void End()
    {
        if (ended) return;
        ended = true;
        GD.Print("[video] finished " + Path.GetFileName(file));
        onEnd();
    }

    public override void _Process(double delta)
    {
        if (player == null) return;
        var tex = player.GetVideoTexture();
        if (tex == null) return;
        var view = GetViewport().GetVisibleRect().Size;
        var size = tex.GetSize();
        if (size.X <= 0 || size.Y <= 0) return;
        float k = Math.Min(view.X / size.X, view.Y / size.Y);
        player.Size = size * k;
        player.Position = (view - player.Size) * 0.5f;
    }

    public override void _ExitTree() { player?.Stop(); }
}
