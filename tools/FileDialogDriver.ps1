# Helper for UI tests: fills in a standard Windows "Open" file dialog by window messages
# (works even when the dialog's controls aren't exposed through UI Automation).
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class FileDialogDriver {
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr w, string l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    const uint WM_SETTEXT = 0x000C, WM_COMMAND = 0x0111;

    static string ClassOf(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }

    /// Types the full path into the file-name box (control 1148) and presses Open (IDOK).
    public static bool Open(IntPtr dialog, string path) {
        IntPtr edit = IntPtr.Zero;
        EnumChildWindows(dialog, (h, l) => {
            if (ClassOf(h) == "Edit") {
                // The file-name Edit sits inside the ComboBoxEx32 / ComboBox with id 1148.
                for (IntPtr p = h; p != IntPtr.Zero && p != dialog; p = GetParent(p)) {
                    if (GetDlgCtrlID(p) == 1148) { edit = h; return false; }
                }
            }
            return true;
        }, IntPtr.Zero);
        if (edit == IntPtr.Zero) return false;
        SendMessage(edit, WM_SETTEXT, IntPtr.Zero, path);
        PostMessage(dialog, WM_COMMAND, (IntPtr)1, IntPtr.Zero);
        return true;
    }
}
"@
