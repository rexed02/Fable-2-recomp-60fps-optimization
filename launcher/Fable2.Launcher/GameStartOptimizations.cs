using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Fable2Launcher;

/// What the launcher does around "Play Fable II" so the game starts with no
/// disk hitches and on the right cores:
/// 1) reads every game data file once, so Windows keeps it in its file cache
///    and the game's later loads come from RAM instead of a slow disk;
/// 2) on a CPU with performance and efficiency cores, pins the game to the
///    performance cores.
public static class GameStartOptimizations
{
    // The files the game streams: everything under data\ plus default.xex.
    public static List<string> PreloadFiles(string gameRoot)
    {
        var files = new List<string>();
        string data = Path.Combine(gameRoot, "data");
        if (Directory.Exists(data))
        {
            files.AddRange(Directory.EnumerateFiles(data, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = 0
            }));
        }
        string xex = Path.Combine(gameRoot, "default.xex");
        if (File.Exists(xex)) files.Add(xex);
        return files;
    }

    // Reads the files sequentially. Files that cannot be read are skipped:
    // the preload only speeds things up, the game does not depend on it.
    public static void Preload(IReadOnlyList<string> files, Action<long, long> progress,
        CancellationToken cancel)
    {
        long total = 0;
        foreach (string file in files)
        {
            try { total += new FileInfo(file).Length; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        byte[] buffer = new byte[8 << 20];
        long done = 0;
        var lastReport = Stopwatch.StartNew();
        foreach (string file in files)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    done += read;
                    if (lastReport.ElapsedMilliseconds >= 100)
                    {
                        progress(done, total);
                        lastReport.Restart();
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        progress(done, total);
    }

    // The affinity mask of the performance cores, or 0 when every core is of
    // the same class (nothing to do) or the information is not available.
    public static ulong PerformanceCoreMask()
    {
        uint length = 0;
        IntPtr process = GetCurrentProcess();
        GetSystemCpuSetInformation(null, 0, out length, process, 0);
        if (length == 0) return 0;
        byte[] buffer = new byte[length];
        if (!GetSystemCpuSetInformation(buffer, length, out length, process, 0)) return 0;

        // SYSTEM_CPU_SET_INFORMATION: Size (4), Type (4), then CpuSet:
        // Id (4), Group (2), LogicalProcessorIndex (1), CoreIndex (1),
        // LastLevelCacheIndex (1), NumaNodeIndex (1), EfficiencyClass (1).
        var sets = new List<(int Index, byte Class)>();
        for (int offset = 0; offset + 19 < length;)
        {
            int size = BitConverter.ToInt32(buffer, offset);
            if (size <= 0) break;
            int type = BitConverter.ToInt32(buffer, offset + 4);
            ushort group = BitConverter.ToUInt16(buffer, offset + 12);
            if (type == 0 && group == 0) sets.Add((buffer[offset + 14], buffer[offset + 18]));
            offset += size;
        }
        if (sets.Count == 0) return 0;
        byte maxClass = sets.Max(set => set.Class);
        if (maxClass == sets.Min(set => set.Class)) return 0;
        ulong mask = 0;
        foreach ((int index, byte efficiencyClass) in sets)
        {
            if (efficiencyClass == maxClass && index < 64) mask |= 1UL << index;
        }
        return mask;
    }

    public static void ApplyPerformanceCores(Process game)
    {
        try
        {
            ulong mask = PerformanceCoreMask();
            if (mask != 0) game.ProcessorAffinity = (IntPtr)(long)mask;
        }
        catch (Exception)
        {
            // Not fatal: the game also has its own prefer_performance_cores option.
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemCpuSetInformation(byte[]? information, uint bufferLength,
        out uint returnedLength, IntPtr process, uint flags);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
}
