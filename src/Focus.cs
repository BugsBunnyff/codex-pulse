using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace CodexPulse {
    // Read only the document title of the packaged Codex client. No access to chat text or other applications.
    internal sealed class Focus {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern int GetPackageFamilyName(
            IntPtr process,ref uint length,System.Text.StringBuilder family);

        IntPtr lastWindow;
        IntPtr inspected;
        AutomationElement document;
        DateTime retry;
        static bool IsCodex(Process process) {
            if (!String.Equals(process.ProcessName,"ChatGPT",StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(process.ProcessName,"Codex",StringComparison.OrdinalIgnoreCase)) return false;
            var family=new System.Text.StringBuilder(256);
            uint size=256;
            return GetPackageFamilyName(process.Handle,ref size,family)==0
                && family.ToString().StartsWith("OpenAI.Codex_",StringComparison.OrdinalIgnoreCase);
        }
        IntPtr FindWindow() {
            var active=GetForegroundWindow();
            if (active!=inspected || lastWindow==IntPtr.Zero) {
                inspected=active;
                uint pid;
                GetWindowThreadProcessId(active,out pid);
                if (pid!=0) {
                    using (var app=Process.GetProcessById((int)pid)) {
                        if (IsCodex(app)) return active;
                    }
                }
            }
            if (IsWindow(lastWindow) && IsWindowVisible(lastWindow)) return lastWindow;
            if (DateTime.UtcNow<retry) return IntPtr.Zero;
            retry=DateTime.UtcNow.AddSeconds(6);
            foreach (var name in new[]{"ChatGPT","Codex"}) {
                var candidates=Process.GetProcessesByName(name);
                try {
                    foreach (var p in candidates) {
                        if (p.MainWindowHandle!=IntPtr.Zero && IsCodex(p)) return p.MainWindowHandle;
                    }
                } finally { foreach (var p in candidates) p.Dispose(); }
            }
            return IntPtr.Zero;
        }
        public string Title() {
            try {
                IntPtr hwnd=FindWindow();
                if (hwnd!=lastWindow) {
                    document=null;
                    lastWindow=hwnd;
                }
                if (hwnd==IntPtr.Zero) return "";
                if (document==null) {
                    var top=AutomationElement.FromHandle(hwnd);
                    if (top==null) return "";
                    document=top.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document));
                }
                string title=document==null ? "" : document.Current.Name;
                return (title??"").Trim();
            } catch (Exception) {
                // The Electron view may have been replaced during navigation.
                document=null;
                return "";
            }
        }
    }
}
