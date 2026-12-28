#if SYSTEM_LIBRARIES
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Tapeory.Api;

/// <summary>Connects the managed wrappers to the system's own SQLite and HarfBuzz in builds with
/// <c>-p:UseSystemLibraries=true</c> (see Tapeory.Api.csproj). SkiaSharp needs nothing here: it
/// looks for <c>libSkiaSharp.so</c>, the name distributions install it under.</summary>
internal static class SystemLibraries
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());

        // SQLite's runtime package is only installed with its plain .so name on some systems.
        Use(typeof(SQLitePCL.SQLite3Provider_sqlite3).Assembly, "sqlite3", "libsqlite3.so.0");
        Use(typeof(HarfBuzzSharp.Buffer).Assembly, "libHarfBuzzSharp", "libharfbuzz.so.0");
    }

    private static void Use(Assembly wrapper, string name, string systemLibrary) =>
        NativeLibrary.SetDllImportResolver(wrapper, (requested, _, _) =>
            requested == name && NativeLibrary.TryLoad(systemLibrary, out var handle) ? handle : IntPtr.Zero);
}
#endif
