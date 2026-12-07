using System;
using Godot;

namespace SeaDogs;

/// <summary>
/// The VIDEO node of the interface screens ("sTexture = back" in defaultnode.ini): not a film but the engine's TextureSequence (reference
/// xinterface/texture_sequence.cpp, renderer GetVideoTexture): RESOURCE\INI\TextureSequence.ini [name] gives an atlas of horzQ x vertQ frames
/// (TextureFile, default TextureSequence\&lt;name&gt;.tga), shown one after another every timeDelay ms, each frame blended into the next by the time
/// passed (the texture factor of ToTextureRender), stretched over the node (xi_video: textureRect, color). The book, trade and help screens
/// have it as their opaque animated background under the 3D scene.
/// </summary>
public partial class TextureSequenceView : Control
{
    Texture2D? atlas;
    int xq = 1, yq = 1, count = 1, cur;
    bool flipH, flipV;
    double delayMs = 128, acc;

    public static TextureSequenceView? Create(string name)
    {
        var ini = IniFile.Load(GameAssets.Resource("INI\\TextureSequence.ini"));
        var sec = ini.Get(name);
        if (sec == null) return null;
        int I(string k, int d) => int.TryParse(sec.Get(k)?.Trim(), out var v) ? v : d;
        var v = new TextureSequenceView
        {
            delayMs = I("timeDelay", 128), xq = Math.Max(1, I("horzQ", 1)), yq = Math.Max(1, I("vertQ", 1)),
            flipH = I("flipH", 0) != 0, flipV = I("flipV", 0) != 0, MouseFilter = MouseFilterEnum.Ignore,
        };
        if (v.delayMs <= 0) return null;
        v.count = v.xq * v.yq;
        string file = sec.Get("TextureFile")?.Trim() is { Length: > 0 } f ? f : $"TextureSequence\\{name}.tga";
        v.atlas = GameAssets.Texture(file);
        return v.atlas == null ? null : v;
    }

    Rect2 Frame(int n)
    {
        n %= count;
        int y = n / xq, x = n - y * xq;
        float w = atlas!.GetWidth() / (float)xq, h = atlas.GetHeight() / (float)yq;
        // a negative size mirrors the region (flipH / flipV of the ini)
        return new Rect2(flipH ? (x + 1) * w : x * w, flipV ? (y + 1) * h : y * h, flipH ? -w : w, flipV ? -h : h);
    }

    public override void _Process(double delta)
    {
        acc += delta * 1000.0;
        while (acc > delayMs) { acc -= delayMs; cur = (cur + 1) % count; }
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (atlas == null) return;
        var r = new Rect2(Vector2.Zero, Size);
        DrawTextureRectRegion(atlas, r, Frame(cur));
        DrawTextureRectRegion(atlas, r, Frame(cur + 1), new Color(1, 1, 1, (float)(acc / delayMs)));     // the next frame fades in over the delay
    }
}
