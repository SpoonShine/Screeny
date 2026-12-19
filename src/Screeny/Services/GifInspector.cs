using System.IO;
using System.Text;

namespace Screeny.Services;

/// <summary>Метаданные GIF, которые можно прочитать без FFmpeg: размеры, задержки кадров, зацикливание.</summary>
public sealed class GifFileInfo
{
    public int Width { get; init; }
    public int Height { get; init; }
    public List<int> DelaysCs { get; init; } = [];
    public bool HasLoop { get; init; }
    public int LoopCount { get; init; } = 0;
}

public static class GifInspector
{
    public static GifFileInfo? Read(string path)
    {
        try
        {
            var data = File.ReadAllBytes(path);
            return Parse(data);
        }
        catch
        {
            return null;
        }
    }

    private static GifFileInfo? Parse(byte[] d)
    {
        if (d.Length < 13) return null;
        if (d[0] != 'G' || d[1] != 'I' || d[2] != 'F') return null;

        int width = d[6] | (d[7] << 8);
        int height = d[8] | (d[9] << 8);
        int packed = d[10];
        int pos = 13;
        if ((packed & 0x80) != 0)
        {
            int gctSize = 3 * (1 << ((packed & 0x07) + 1));
            pos += gctSize;
        }

        var delays = new List<int>();
        int? pendingDelay = null;
        bool hasLoop = false;
        int loopCount = 0;

        int Guard(int p) => Math.Min(p, d.Length);

        while (pos < d.Length)
        {
            byte block = d[pos++];
            if (block == 0x3B) break; // trailer
            if (block == 0x21)
            {
                if (pos >= d.Length) break;
                byte label = d[pos++];
                if (label == 0xF9)
                {
                    if (pos >= d.Length) break;
                    int size = d[pos++];
                    if (size >= 4 && pos + size <= d.Length)
                    {
                        int delay = d[pos + 1] | (d[pos + 2] << 8);
                        pendingDelay = delay;
                        pos += size;
                    }
                    else
                    {
                        pos += size;
                    }
                    // пропускаем оставшиеся суб-блоки до терминатора
                    while (pos < d.Length && d[pos] != 0)
                    {
                        int sz = d[pos++];
                        pos = Guard(pos + sz);
                    }
                    if (pos < d.Length) pos++;
                }
                else if (label == 0xFF)
                {
                    if (pos >= d.Length) break;
                    int size = d[pos++];
                    if (size >= 11 && pos + size <= d.Length)
                    {
                        string app = Encoding.ASCII.GetString(d, pos, 11);
                        if (app.StartsWith("NETSCAPE2.0", StringComparison.Ordinal) || app.StartsWith("ANIMEXTS1.0", StringComparison.Ordinal))
                        {
                            int p = pos + size;
                            while (p < d.Length && d[p] != 0)
                            {
                                int sz = d[p++];
                                if (sz >= 3 && p + sz <= d.Length && d[p] == 1)
                                {
                                    loopCount = d[p + 1] | (d[p + 2] << 8);
                                    hasLoop = true;
                                }
                                p += sz;
                            }
                            pos = p;
                            if (pos < d.Length) pos++;
                        }
                        else
                        {
                            pos += size;
                            while (pos < d.Length && d[pos] != 0)
                            {
                                int sz = d[pos++];
                                pos = Guard(pos + sz);
                            }
                            if (pos < d.Length) pos++;
                        }
                    }
                    else
                    {
                        pos += size;
                        while (pos < d.Length && d[pos] != 0)
                        {
                            int sz = d[pos++];
                            pos = Guard(pos + sz);
                        }
                        if (pos < d.Length) pos++;
                    }
                }
                else
                {
                    while (pos < d.Length && d[pos] != 0)
                    {
                        int sz = d[pos++];
                        pos = Guard(pos + sz);
                    }
                    if (pos < d.Length) pos++;
                }
            }
            else if (block == 0x2C)
            {
                if (pos + 9 > d.Length) break;
                int imgPacked = d[pos + 8];
                pos += 9;
                if ((imgPacked & 0x80) != 0)
                    pos += 3 * (1 << ((imgPacked & 0x07) + 1));
                if (pos >= d.Length) break;
                pos++; // LZW minimum code size
                while (pos < d.Length && d[pos] != 0)
                {
                    int sz = d[pos++];
                    pos = Guard(pos + sz);
                }
                if (pos < d.Length) pos++;
                delays.Add(pendingDelay ?? 0);
                pendingDelay = null;
            }
            else
            {
                break;
            }
        }

        return new GifFileInfo
        {
            Width = width,
            Height = height,
            DelaysCs = delays,
            HasLoop = hasLoop,
            LoopCount = loopCount,
        };
    }
}
