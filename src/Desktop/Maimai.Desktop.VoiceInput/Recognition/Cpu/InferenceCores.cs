using System.Runtime.InteropServices;

namespace Maimai.Desktop.VoiceInput.Recognition;

/// <summary>
/// 同じ物理コアの2スレッドを同時に使うと、Haasの行列演算で待ち時間が増えた。
/// 推論プロセスだけに Windows CPU Sets を指定する。優先度やシステムの設定は変更しない。
/// </summary>
internal static class InferenceCores
{
    // SYSTEM_CPU_SET_INFORMATION の先頭部分。レコード長はWindowsのバージョンに依存する。
    [StructLayout(LayoutKind.Sequential)]
    internal struct CpuSet
    {
        public uint Size, Type, Id;
        public ushort Group;
        public byte Logical, Core, Cache, Numa, EfficiencyClass, Flags;
    }

    // 高性能側の物理コアを半分以上ほかの処理に残せる環境だけ、音声入力の確定を4スレッドで行う。
    // CPU Sets やアフィニティの指定がある環境、構成を確認できない環境では従来の2を維持する。
    internal static int DictationThreads() => DictationThreads(Available());
    internal static int DictationThreads(ReadOnlySpan<byte> data) => PhysicalCores(data, out _).Length >= 8 ? 4 : 2;

    public static void PreferPhysicalCores(int threads)
    {
        var ids = Select(Available(), threads);
        if (ids.Length != 0) SetProcessDefaultCpuSets(GetCurrentProcess(), ids, (uint)ids.Length);
    }

    private static ReadOnlySpan<byte> Available()
    {
        // ジョブや管理者による既存の指定、複数プロセッサグループではOSの選択に任せる。
        nint process = GetCurrentProcess();
        if (!GetProcessDefaultCpuSets(process, 0, 0, out uint count) || count != 0 ||
            !GetProcessAffinityMask(process, out var allowed, out var system) || allowed != system) return [];
        GetSystemCpuSetInformation(null, 0, out uint length, process, 0);
        if (length is 0 or > 65536) return [];
        var data = new byte[length];
        if (!GetSystemCpuSetInformation(data, length, out uint used, process, 0) || used > length) return [];
        return data.AsSpan(0, (int)used);
    }

    internal static uint[] Select(ReadOnlySpan<byte> data, int threads)
    {
        var ids = PhysicalCores(data, out bool uniform);
        if (threads <= 0 || ids.Length < threads) return [];
        // 同種のコアが多いPCでは、特定の4コアに固定するとほかの処理と競合して確定が遅れる。
        // 空いているコアをWindowsに選ばせる。P/E混在時は引き続きPコアを優先する。
        if (threads == 4 && uniform && ids.Length >= 8) return [];
        return ids[..threads];
    }

    private static uint[] PhysicalCores(ReadOnlySpan<byte> data, out bool uniform)
    {
        uniform = false;
        List<CpuSet> cores = [];
        while (!data.IsEmpty)
        {
            if (!MemoryMarshal.TryRead<CpuSet>(data, out var cpu) ||
                cpu.Size < Marshal.SizeOf<CpuSet>() || cpu.Size > data.Length) return [];
            data = data[(int)cpu.Size..];
            if (cpu.Type != 0) continue;
            if (cpu.Group != 0) return [];
            cores.Add(cpu);
        }
        if (cores.Count == 0) return [];
        var fastest = cores.Max(c => c.EfficiencyClass);
        uniform = cores.All(c => c.EfficiencyClass == fastest);
        return cores.Where(c => c.EfficiencyClass == fastest && (c.Flags & 0b1010) == 0)
            .OrderBy(c => c.Flags & 1).ThenBy(c => c.Logical)
            .DistinctBy(c => c.Core).Select(c => c.Id).ToArray();
    }

    [DllImport("kernel32")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32")] private static extern bool GetProcessAffinityMask(nint process, out nuint mask, out nuint system);
    [DllImport("kernel32")] private static extern bool GetProcessDefaultCpuSets(nint process, nint buffer, uint size, out uint count);
    [DllImport("kernel32")] private static extern bool GetSystemCpuSetInformation([Out] byte[]? data, uint size,
        out uint used, nint process, uint flags);
    [DllImport("kernel32")] private static extern bool SetProcessDefaultCpuSets(nint process, uint[] ids, uint count);
}
