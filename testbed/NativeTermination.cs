using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace testbed;

/// <summary>
/// Process exit helper that bypasses native library atexit/destructor cleanup.
/// </summary>
/// <remarks>
/// <para>
/// <c>Environment.Exit()</c> calls the C runtime <c>exit()</c>, which runs every
/// atexit handler and C++ static destructor registered by loaded native libraries —
/// including DuckDB.NET, Firebird Embedded, IBM Db2, and Informix. On certain
/// kernel/library version combinations these destructors contain a bug that causes
/// SIGSEGV (exit code 139) during the cleanup sweep, even when all application-level
/// work has succeeded.
/// </para>
/// <para>
/// <c>_exit()</c> (POSIX) terminates the process immediately: it closes file
/// descriptors and releases memory, but does NOT invoke atexit callbacks or C++
/// destructors. All test results have already been written and stdout/stderr have
/// been flushed before this call, so no output is lost.
/// </para>
/// <para>
/// <b>Coverage gap:</b> This helper cannot be validated with an automated test —
/// any test that calls it would terminate the test runner process. The fix is
/// verified in CI: a successful testbed run on Linux should exit 0 without
/// producing a SIGSEGV after the success banner.
/// </para>
/// </remarks>
internal static class NativeTermination
{
    [DllImport("libc", EntryPoint = "_exit")]
    [UnsupportedOSPlatform("windows")]
    private static extern void ExitImmediate(int status);

    /// <summary>
    /// Flushes stdout/stderr, then terminates the process without running native
    /// atexit handlers or C++ destructors. On Windows falls through to
    /// <see cref="Environment.Exit"/>.
    /// </summary>
    public static void Exit(int status)
    {
        Console.Out.Flush();
        Console.Error.Flush();
        if (!OperatingSystem.IsWindows())
        {
            ExitImmediate(status);
            // unreachable on POSIX, but the compiler does not know that
        }

        Environment.Exit(status);
    }
}
