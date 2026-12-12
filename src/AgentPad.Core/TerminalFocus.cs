namespace AgentPad.Core
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Runtime.InteropServices;

    /// <summary>
    /// Brings an agent's terminal window/tab to the front:
    ///  • macOS: selects the iTerm2 or Terminal.app tab owning <c>tty</c> (passed via osascript argv, never interpolated).
    ///  • Windows: walks the process ancestry of <c>pid</c> (up to WindowsTerminal / PowerShell / mintty / IDE) and focuses its window via Win32.
    /// </summary>
    public static class TerminalFocus
    {
        internal const String Script = @"
on run argv
  set targetTty to item 1 of argv
  if application ""iTerm2"" is running then
    tell application ""iTerm2""
      repeat with w in windows
        repeat with t in tabs of w
          repeat with s in sessions of t
            if (tty of s as text) is targetTty then
              select w
              tell t to select
              tell s to select
              activate
              return ""iTerm2""
            end if
          end repeat
        end repeat
      end repeat
    end tell
  end if
  if application ""Terminal"" is running then
    tell application ""Terminal""
      repeat with w in windows
        repeat with t in tabs of w
          if (tty of t as text) is targetTty then
            set selected of t to true
            set index of w to 1
            activate
            return ""Terminal""
          end if
        end repeat
      end repeat
    end tell
  end if
  return """"
end run";

        public static String Focus(String tty) => Focus(tty, 0);

        public static String Focus(String tty, Int32 pid)
        {
            if (OperatingSystem.IsMacOS())
            {
                return FocusMacTty(tty);
            }

            if (OperatingSystem.IsWindows())
            {
                return FocusWindowsPid(pid);
            }

            return "";
        }

        private static String FocusMacTty(String tty)
        {
            if (!IsValidTty(tty))
            {
                return "";
            }

            try
            {
                var psi = new ProcessStartInfo("/usr/bin/osascript")
                {
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("-");
                psi.ArgumentList.Add(tty);
                using var p = Process.Start(psi);
                p.StandardInput.Write(Script);
                p.StandardInput.Close();
                var output = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(4000))
                {
                    p.Kill();
                    return "";
                }

                return output.Result.Trim();
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static String FocusWindowsPid(Int32 pid)
        {
            if (pid <= 0)
            {
                return "";
            }

            try
            {
                var chain = AncestorPidsWindows(pid, maxDepth: 8);
                if (chain.Count == 0)
                {
                    return "";
                }

                var found = IntPtr.Zero;
                var matchedPid = 0u;

                // Prefer closest ancestor with a visible top-level window (e.g. WindowsTerminal.exe, pwsh.exe, Code.exe, Cursor.exe).
                foreach (var targetPid in chain)
                {
                    Win32.EnumWindows((hWnd, _) =>
                    {
                        if (!Win32.IsWindowVisible(hWnd))
                        {
                            return true;
                        }

                        Win32.GetWindowThreadProcessId(hWnd, out var winPid);
                        if (winPid == (UInt32)targetPid)
                        {
                            found = hWnd;
                            matchedPid = winPid;
                            return false;
                        }

                        return true;
                    }, IntPtr.Zero);

                    if (found != IntPtr.Zero)
                    {
                        break;
                    }
                }

                if (found == IntPtr.Zero)
                {
                    return "";
                }

                if (Win32.IsIconic(found))
                {
                    Win32.ShowWindow(found, Win32.SW_RESTORE);
                }

                Win32.SetForegroundWindow(found);
                return matchedPid.ToString();
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static List<Int32> AncestorPidsWindows(Int32 startPid, Int32 maxDepth)
        {
            var parents = new Dictionary<UInt32, UInt32>();
            var snap = Win32.CreateToolhelp32Snapshot(Win32.TH32CS_SNAPPROCESS, 0);
            if (snap != IntPtr.Zero && snap != new IntPtr(-1))
            {
                try
                {
                    var entry = new Win32.PROCESSENTRY32 { dwSize = (UInt32)Marshal.SizeOf<Win32.PROCESSENTRY32>() };
                    if (Win32.Process32First(snap, ref entry))
                    {
                        do
                        {
                            parents[entry.th32ProcessID] = entry.th32ParentProcessID;
                        }
                        while (Win32.Process32Next(snap, ref entry));
                    }
                }
                finally
                {
                    Win32.CloseHandle(snap);
                }
            }

            var chain = new List<Int32>();
            var cur = (UInt32)startPid;
            for (var i = 0; i < maxDepth && cur > 4 && !chain.Contains((Int32)cur); i++)
            {
                chain.Add((Int32)cur);
                if (!parents.TryGetValue(cur, out var next) || next == 0)
                {
                    break;
                }

                cur = next;
            }

            return chain;
        }

        public static Boolean IsValidTty(String tty) =>
            !String.IsNullOrEmpty(tty)
            && System.Text.RegularExpressions.Regex.IsMatch(tty, @"^/dev/ttys?[0-9a-z]{1,6}$");

        private static readonly HashSet<String> BlockedExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".app", ".exe", ".bat", ".cmd", ".com", ".msi", ".ps1", ".vbs", ".js", ".jse", ".wsf", ".wsh", ".scr", ".command", ".sh",
        };

        /// <summary>
        /// Validates an <c>--open</c> target so pressing a key can safely open an <c>http(s)://</c> URL or a local log/file
        /// without shell interpolation, flag injection, or arbitrary binary execution.
        /// </summary>
        public static Boolean TryNormalizeOpenTarget(String raw, out String normalized, out Boolean isUrl)
        {
            normalized = "";
            isUrl = false;
            if (String.IsNullOrWhiteSpace(raw) || raw.Length > 2048)
            {
                return false;
            }

            var trimmed = raw.Trim();
            for (var i = 0; i < trimmed.Length; i++)
            {
                if (trimmed[i] < 0x20 || trimmed[i] == 0x7F)
                {
                    return false;
                }
            }

            if (trimmed.StartsWith("-", StringComparison.Ordinal))
            {
                return false;
            }

            if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                    && !String.IsNullOrEmpty(uri.Host))
                {
                    normalized = uri.AbsoluteUri;
                    isUrl = true;
                    return true;
                }

                return false;
            }

            if (trimmed.Contains("://", StringComparison.Ordinal) || trimmed.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var path = trimmed;
            if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!String.IsNullOrEmpty(home))
                {
                    path = Path.Combine(home, path.Substring(2));
                }
            }

            if (!Path.IsPathRooted(path))
            {
                return false;
            }

            String full;
            try
            {
                full = Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return false;
            }

            if (full.StartsWith("-", StringComparison.Ordinal))
            {
                return false;
            }

            var ext = Path.GetExtension(full);
            if (!String.IsNullOrEmpty(ext) && BlockedExecutableExtensions.Contains(ext))
            {
                return false;
            }

            if (!File.Exists(full) && !Directory.Exists(full))
            {
                return false;
            }

            normalized = full;
            isUrl = false;
            return true;
        }

        public static Boolean IsSafeOpenTarget(String raw) => TryNormalizeOpenTarget(raw, out _, out _);

        public static Boolean OpenTarget(String raw)
        {
            if (!TryNormalizeOpenTarget(raw, out var target, out var isUrl))
            {
                return false;
            }

            try
            {
                if (OperatingSystem.IsMacOS())
                {
                    var psi = new ProcessStartInfo("/usr/bin/open")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    if (!isUrl && File.Exists(target))
                    {
                        // -t opens local files in the default text editor / viewer instead of executing them.
                        psi.ArgumentList.Add("-t");
                    }

                    psi.ArgumentList.Add(target);
                    using var p = Process.Start(psi);
                    return true;
                }

                if (OperatingSystem.IsWindows())
                {
                    if (isUrl || Directory.Exists(target))
                    {
                        using var p = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    }
                    else
                    {
                        var psi = new ProcessStartInfo("notepad.exe") { UseShellExecute = false };
                        psi.ArgumentList.Add(target);
                        using var p = Process.Start(psi);
                    }

                    return true;
                }

                var xdg = new ProcessStartInfo("xdg-open") { UseShellExecute = false, CreateNoWindow = true };
                xdg.ArgumentList.Add(target);
                using var lx = Process.Start(xdg);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static class Win32
        {
            public const UInt32 TH32CS_SNAPPROCESS = 0x00000002;
            public const Int32 SW_RESTORE = 9;

            public delegate Boolean EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            public struct PROCESSENTRY32
            {
                public UInt32 dwSize;
                public UInt32 cntUsage;
                public UInt32 th32ProcessID;
                public IntPtr th32DefaultHeapID;
                public UInt32 th32ModuleID;
                public UInt32 cntThreads;
                public UInt32 th32ParentProcessID;
                public Int32 pcPriClassBase;
                public UInt32 dwFlags;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
                public String szExeFile;
            }

            [DllImport("user32.dll")]
            public static extern Boolean EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

            [DllImport("user32.dll")]
            public static extern Boolean IsWindowVisible(IntPtr hWnd);

            [DllImport("user32.dll")]
            public static extern Boolean IsIconic(IntPtr hWnd);

            [DllImport("user32.dll")]
            public static extern Boolean ShowWindow(IntPtr hWnd, Int32 nCmdShow);

            [DllImport("user32.dll")]
            public static extern Boolean SetForegroundWindow(IntPtr hWnd);

            [DllImport("user32.dll")]
            public static extern UInt32 GetWindowThreadProcessId(IntPtr hWnd, out UInt32 lpdwProcessId);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern IntPtr CreateToolhelp32Snapshot(UInt32 dwFlags, UInt32 th32ProcessID);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern Boolean Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern Boolean Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern Boolean CloseHandle(IntPtr hObject);
        }
    }
}
