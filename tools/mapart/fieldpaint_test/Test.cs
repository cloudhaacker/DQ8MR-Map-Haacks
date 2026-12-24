// Runs the mod's own FieldPaint.cs outside the game on raw pictures, to compare with fill.py. See run.sh. Written by Claude.
using System;
using System.IO;
namespace DualScreenBridge
{
    internal static class Test
    {
        // photo.rgba W H  map.rgb W H  marks.bin  out_dir [bed.rgba]   (block picture frame; map = tiles a3..c6 at 512 px each)
        private static void Main(string[] a)
        {
            var p = new FieldPaint { Photo = File.ReadAllBytes(a[0]), W = int.Parse(a[1]), H = int.Parse(a[2]), Left = -100, Top = -1900, Ppu = 2.4, Log = Console.WriteLine };
            if (a[3] != "-") { p.Map = File.ReadAllBytes(a[3]); p.MapW = int.Parse(a[4]); p.MapH = int.Parse(a[5]); p.MapPpu = 0.64; p.MapLeft = 1856 - 1536; p.MapTop = 1344; }
            p.Marks = FieldPaint.ReadMarks(File.OpenRead(a[6]), out p.MarksW, out p.MarksH);
            p.SeaSize = 480; p.SeaPic = new byte[480 * 480 * 3];
            for (int i = 0; i < p.SeaPic.Length; i++) p.SeaPic[i] = (byte)(i % 3 == 2 ? 180 : 60);
            if (a.Length > 8) p.Bed = File.ReadAllBytes(a[8]);        // optional: seabed, RGBA at half size
            p.Run(a[7], "test");
            File.WriteAllBytes(Path.Combine(a[7], "filled.rgba"), p.Photo);
        }
    }
}
