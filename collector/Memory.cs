// HOI4 IC Tracker. Made by Rulo.
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HOI4Tracker;

/// Read-only view of another process's memory (ReadProcessMemory). Nothing is written to or injected into the game.
sealed class ProcessMemory : IDisposable
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern unsafe bool ReadProcessMemory(IntPtr h, ulong addr, void* buf, nuint size, out nuint read);

    const uint PROCESS_VM_READ = 0x10, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    readonly IntPtr handle;
    public readonly Process Process;
    public readonly ulong Base;
    public readonly string ExePath;

    public ProcessMemory(Process p)
    {
        Process = p;
        handle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
        if (handle == IntPtr.Zero) throw new InvalidOperationException("cannot open hoi4.exe for reading (error " + Marshal.GetLastWin32Error() + ")");
        Base = (ulong)p.MainModule.BaseAddress;
        ExePath = p.MainModule.FileName;
    }

    public bool HasExited { get { try { return Process.HasExited; } catch { return true; } } }

    public unsafe bool Read(ulong addr, Span<byte> buf)
    {
        if (addr < 0x10000 || addr > 0x7FFF_FFFF_FFFF) return false;
        fixed (byte* p = buf)
            return ReadProcessMemory(handle, addr, p, (nuint)buf.Length, out var got) && got == (nuint)buf.Length;
    }

    public byte[] Bytes(ulong addr, int n) { var b = new byte[n]; return Read(addr, b) ? b : null; }

    public unsafe bool TryRead<T>(ulong addr, out T v) where T : unmanaged
    {
        T tmp = default;
        bool ok = Read(addr, new Span<byte>(&tmp, sizeof(T)));
        v = tmp; return ok;
    }
    public ulong Ptr(ulong addr) => TryRead<ulong>(addr, out var v) ? v : 0;
    public int I32(ulong addr) => TryRead<int>(addr, out var v) ? v : 0;

    public void Dispose() { CloseHandle(handle); }
}
