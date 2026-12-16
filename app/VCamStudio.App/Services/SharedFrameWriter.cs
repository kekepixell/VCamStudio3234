using System.ComponentModel;
using System.Runtime.InteropServices;

namespace VCamStudio;

/// <summary>
/// Escribe los fotogramas BGRA en la memoria compartida "Global\VCamStudioFrame",
/// que lee VCamSource.dll dentro del servicio Frame Server de Windows.
/// Formato idéntico a src/source/SharedFrame.h.
/// </summary>
public sealed class SharedFrameWriter : IDisposable
{
    public const string MapName = @"Global\VCamStudioFrame";
    public const int HeaderSize = 4096;
    public const int MaxBuffer = 2560 * 1440 * 4;
    public const int BufferCount = 3;
    const uint Magic = 0x4D414356;                       // "VCAM"
    const int OffMagic = 0, OffVersion = 4, OffW = 8, OffH = 12, OffStride = 16,
              OffLatest = 20, OffCounter = 24, OffTick = 32, OffActive = 40;

    IntPtr hMap, view;
    int latest;
    long counter;

    [StructLayout(LayoutKind.Sequential)]
    struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; public int bInheritHandle; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CreateFileMappingW(IntPtr hFile, ref SECURITY_ATTRIBUTES sa, uint protect, uint maxHigh, uint maxLow, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr MapViewOfFile(IntPtr hMap, uint access, uint offHigh, uint offLow, UIntPtr bytes);
    [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr view);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out IntPtr sd, out uint size);

    SharedFrameWriter() { }

    public static SharedFrameWriter Create()
    {
        // Todos los usuarios y servicios pueden abrirla: el DLL la lee desde el servicio Frame Server (LocalService).
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("D:(A;;GA;;;WD)", 1, out IntPtr sd, out _))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo preparar el descriptor de seguridad.");
        var w = new SharedFrameWriter();
        try
        {
            var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), lpSecurityDescriptor = sd, bInheritHandle = 0 };
            long total = HeaderSize + (long)BufferCount * MaxBuffer;
            w.hMap = CreateFileMappingW(new IntPtr(-1), ref sa, 0x04 /*PAGE_READWRITE*/, (uint)(total >> 32), (uint)(total & 0xFFFFFFFF), MapName);
            if (w.hMap == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo crear la memoria compartida (¿se ejecuta como administrador?).");
            w.view = MapViewOfFile(w.hMap, 0xF001F /*FILE_MAP_ALL_ACCESS*/, 0, 0, UIntPtr.Zero);
            if (w.view == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo mapear la memoria compartida.");
            Marshal.WriteInt32(w.view, OffMagic, unchecked((int)Magic));
            Marshal.WriteInt32(w.view, OffVersion, 1);
            Marshal.WriteInt32(w.view, OffActive, 0);
            return w;
        }
        catch { w.Dispose(); throw; }
        finally { LocalFree(sd); }
    }

    public void Write(byte[] bgra, int width, int height)
    {
        if (view == IntPtr.Zero) return;
        int bytes = width * height * 4;
        if (bytes <= 0 || bytes > MaxBuffer || bgra.Length < bytes) return;

        int idx = (latest + 1) % BufferCount;                       // nunca el que se está leyendo
        Marshal.Copy(bgra, 0, IntPtr.Add(view, HeaderSize + idx * MaxBuffer), bytes);

        Marshal.WriteInt32(view, OffW, width);
        Marshal.WriteInt32(view, OffH, height);
        Marshal.WriteInt32(view, OffStride, width * 4);
        Thread.MemoryBarrier();
        Marshal.WriteInt32(view, OffLatest, idx);
        latest = idx;
        Marshal.WriteInt64(view, OffCounter, ++counter);
        Marshal.WriteInt64(view, OffTick, Environment.TickCount64);
        Marshal.WriteInt32(view, OffActive, 1);
    }

    public void Dispose()
    {
        if (view != IntPtr.Zero)
        {
            Marshal.WriteInt32(view, OffActive, 0);
            UnmapViewOfFile(view); view = IntPtr.Zero;
        }
        if (hMap != IntPtr.Zero) { CloseHandle(hMap); hMap = IntPtr.Zero; }
    }
}
