using System.Buffers.Binary;
using System.Text;
using StormScript.Formats;
using Xunit;

namespace StormScript.Tests;

public class TxDecoderTests
{
    static byte[] MakeDxt(string fourcc, int w, int h, int bytesPerBlock)
    {
        int blocks = ((w + 3) / 4) * ((h + 3) / 4);
        var b = new byte[24 + blocks * bytesPerBlock];
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), (uint)w);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), (uint)h);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), 1);
        Encoding.ASCII.GetBytes(fourcc).CopyTo(b, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(20), (uint)(blocks * bytesPerBlock));
        return b;
    }

    /// <summary>A 2048x2048 DXT5 texture (cavern_Ins1a.tga in the Cayman cavern) crashed the game with a stack overflow: the alpha table was stackalloc'ed once per block inside the decode loop.</summary>
    [Theory]
    [InlineData(2048, 2048)]
    [InlineData(4096, 2048)]
    public void LargeDxt5DecodesWithoutStackOverflow(int w, int h)
    {
        var tx = MakeDxt("DXT5", w, h, 16);
        // alpha endpoints 255 / 0 with all-zero indices -> alpha 255; colour endpoints 0xF800 (red)
        for (int p = 24; p + 16 <= tx.Length; p += 16) { tx[p] = 255; tx[p + 1] = 0; tx[p + 8] = 0x00; tx[p + 9] = 0xF8; }
        var img = TxDecoder.Decode(tx);
        Assert.Equal(w, img.Width);
        Assert.Equal(h, img.Height);
        Assert.Equal(255, img.Rgba[0]);          // red
        Assert.Equal(255, img.Rgba[3]);          // alpha from the table
    }
}
