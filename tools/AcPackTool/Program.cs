using System;
using System.Diagnostics;
using System.IO;
using AetherCrown.IO;

namespace AcPackTool;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("Usage: AcPackTool <sourceDir> <outputPackPath>");
            return 1;
        }

        string srcDir = Path.GetFullPath(args[0]);
        string outPack = Path.GetFullPath(args[1]);

        var sw = Stopwatch.StartNew();
        AcPackReader.PackDirectory(srcDir, outPack);
        using AcPackReader reader = AcPackReader.Open(outPack);
        sw.Stop();

        long sizeMb = new FileInfo(outPack).Length;
        Console.WriteLine($"[ACPACK_OK] files={reader.FileCount} bytes={sizeMb:N0} out='{outPack}' ms={sw.ElapsedMilliseconds}");
        return reader.FileCount > 0 ? 0 : 2;
    }
}
