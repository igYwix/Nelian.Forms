using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nelian.Forms;

/// <summary>
/// The system clipboard's text, like WinForms' Clipboard. Windows: Win32. macOS: pbcopy/pbpaste.
/// Linux: wl-copy/wl-paste (Wayland) or xclip/xsel (X11) when installed.
/// </summary>
public static class Clipboard
{
    /// <summary>The clipboard's text ("" when it holds none or no clipboard tool is available).</summary>
    public static string GetText()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return Win.Read() ?? "";
            if (OperatingSystem.IsMacOS()) return Run("pbpaste", "", null) ?? "";
            return Run("wl-paste", "--no-newline", null) ?? Run("xclip", "-selection clipboard -o", null) ?? Run("xsel", "--clipboard --output", null) ?? "";
        }
        catch (Exception) { return ""; }
    }

    public static bool ContainsText() => GetText().Length > 0;

    public static void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (OperatingSystem.IsWindows()) { if (!Win.Write(text)) throw new InvalidOperationException("The clipboard is in use by another application."); return; }
        if (OperatingSystem.IsMacOS()) { Run("pbcopy", "", text); return; }
        if (Run("wl-copy", "", text) == null && Run("xclip", "-selection clipboard", text) == null && Run("xsel", "--clipboard --input", text) == null)
            throw new PlatformNotSupportedException("No clipboard tool found (install wl-clipboard or xclip).");
    }

    public static void Clear() => SetText("");

    /// <returns>stdout, or null when the tool is missing or failed.</returns>
    private static string? Run(string file, string args, string? input)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args) { RedirectStandardOutput = input == null, RedirectStandardInput = input != null, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            if (p == null) return null;
            if (input != null) { p.StandardInput.Write(input); p.StandardInput.Close(); }
            string output = input == null ? p.StandardOutput.ReadToEnd() : "";
            if (!p.WaitForExit(3000)) { try { p.Kill(); } catch (Exception) { } return null; }
            return p.ExitCode == 0 ? output : null;
        }
        catch (Exception) { return null; }
    }

    [SupportedOSPlatform("windows")]
    private static class Win
    {
        private const uint CF_UNICODETEXT = 13, GMEM_MOVEABLE = 0x2;

        private static bool Open()
        {
            for (int i = 0; i < 10; i++)
            {
                if (OpenClipboard(IntPtr.Zero)) return true;
                Thread.Sleep(20);   // another app holds it
            }
            return false;
        }

        public static string? Read()
        {
            if (!Open()) return null;
            try
            {
                IntPtr h = GetClipboardData(CF_UNICODETEXT);
                if (h == IntPtr.Zero) return null;
                IntPtr p = GlobalLock(h);
                if (p == IntPtr.Zero) return null;
                try { return Marshal.PtrToStringUni(p); }
                finally { GlobalUnlock(h); }
            }
            finally { CloseClipboard(); }
        }

        public static bool Write(string text)
        {
            if (!Open()) return false;
            try
            {
                EmptyClipboard();
                if (text.Length == 0) return true;
                int bytes = (text.Length + 1) * 2;
                IntPtr h = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes);
                if (h == IntPtr.Zero) return false;
                IntPtr p = GlobalLock(h);
                try
                {
                    Marshal.Copy(text.ToCharArray(), 0, p, text.Length);
                    Marshal.WriteInt16(p, text.Length * 2, 0);
                }
                finally { GlobalUnlock(h); }
                if (SetClipboardData(CF_UNICODETEXT, h) == IntPtr.Zero) { GlobalFree(h); return false; }
                return true;   // the clipboard owns h now
            }
            finally { CloseClipboard(); }
        }

        [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern bool EmptyClipboard();
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr h);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr h);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
    }
}
