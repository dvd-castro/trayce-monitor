namespace TrayceMonitor;

/// <summary>
/// Reserva para o RingIcon.cs compartilhado compilar fora do Windows. So o ToHIcon (HICON do Win32) usa estes membros,
/// e ele nunca e chamado no Linux. Qualquer chamada falha alto em vez de fazer algo errado.
/// </summary>
internal static unsafe class Native
{
    internal struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; }
    internal struct ICONINFO { public int fIcon; public nint hbmColor, hbmMask; }

    private static Exception Nope() => new PlatformNotSupportedException("Win32 nao existe no Linux.");
    public static nint CreateDIBSection(nint dc, BITMAPINFOHEADER* h, uint usage, void** bits, nint section, uint off) => throw Nope();
    public static nint CreateBitmap(int w, int h, uint planes, uint bpp, void* bits) => throw Nope();
    public static nint CreateIconIndirect(ICONINFO* info) => throw Nope();
    public static int DeleteObject(nint o) => throw Nope();
}
