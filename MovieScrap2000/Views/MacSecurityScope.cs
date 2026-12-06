using System.Runtime.InteropServices;

namespace VideoScrap2000.Views;

// Keep the resolved URL alive while System.IO accesses the selected directory tree.
internal sealed class MacSecurityScope : IDisposable
{
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private IntPtr url;
    private MacSecurityScope(IntPtr url) => this.url = url;

    internal static byte[] DecodeBookmark(string bookmark)
    {
        var data = Convert.FromBase64String(bookmark);
        // Avalonia 12 wraps native bookmark bytes in a 16-byte, versioned platform header.
        if (data.Length <= 16 || !data.AsSpan(0, 12).SequenceEqual("ava.v1.macOS"u8))
            throw new InvalidDataException("Invalid macOS storage bookmark.");
        return data[16..];
    }

    internal static MacSecurityScope Open(string bookmark)
    {
        var bytes = DecodeBookmark(bookmark);
        var data = CFDataCreate(IntPtr.Zero, bytes, bytes.Length);
        if (data == IntPtr.Zero) throw new IOException("Could not allocate macOS bookmark data.");
        IntPtr resolved = IntPtr.Zero;
        IntPtr error = IntPtr.Zero;
        try
        {
            // Resolve without UI and explicitly request the persisted security scope.
            resolved = CFURLCreateByResolvingBookmarkData(IntPtr.Zero, data, (1u << 8) | (1u << 10),
                IntPtr.Zero, IntPtr.Zero, out var stale, out error);
            var activated = resolved != IntPtr.Zero && CFURLStartAccessingSecurityScopedResource(resolved) != 0;
            System.Diagnostics.Trace.WriteLine($"[Folder access] Native bookmark: resolved={resolved != IntPtr.Zero}; stale={stale != 0}; activated={activated}.");
            if (!activated)
                throw new IOException(Localization.Locale.T("Der gespeicherte Ordnerzugriff konnte nicht aktiviert werden."));
            var result = new MacSecurityScope(resolved);
            resolved = IntPtr.Zero;
            return result;
        }
        finally
        {
            CFRelease(data);
            if (error != IntPtr.Zero) CFRelease(error);
            if (resolved != IntPtr.Zero) CFRelease(resolved);
        }
    }

    public void Dispose()
    {
        var handle = Interlocked.Exchange(ref url, IntPtr.Zero);
        if (handle == IntPtr.Zero) return;
        CFURLStopAccessingSecurityScopedResource(handle);
        CFRelease(handle);
    }

    [DllImport(CoreFoundation)] private static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);
    [DllImport(CoreFoundation)] private static extern IntPtr CFURLCreateByResolvingBookmarkData(IntPtr allocator,
        IntPtr bookmark, nuint options, IntPtr relativeTo, IntPtr resourceProperties, out byte stale, out IntPtr error);
    [DllImport(CoreFoundation)] private static extern byte CFURLStartAccessingSecurityScopedResource(IntPtr url);
    [DllImport(CoreFoundation)] private static extern void CFURLStopAccessingSecurityScopedResource(IntPtr url);
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr value);
}
