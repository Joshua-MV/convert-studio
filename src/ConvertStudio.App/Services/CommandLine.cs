using System.Runtime.InteropServices;

namespace ConvertStudio.Services;

/// <summary>Splits a Windows command line exactly as Windows does (quotes, backslashes), using the OS parser.</summary>
public static partial class CommandLine
{
    public static string[] Split(string commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return [];
        var ptr = CommandLineToArgvW(commandLine, out var count);
        if (ptr == 0) return [];
        try
        {
            var result = new string[count];
            for (var i = 0; i < count; i++)
                result[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr, i * IntPtr.Size)) ?? "";
            return result;
        }
        finally
        {
            LocalFree(ptr);
        }
    }

    [LibraryImport("shell32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CommandLineToArgvW(string lpCmdLine, out int pNumArgs);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint hMem);
}
