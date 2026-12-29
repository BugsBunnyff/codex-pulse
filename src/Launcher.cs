using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

internal static class Launcher {
    [STAThread]
    static void Main() {
        try {
            string pulse=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"CodexPulse.exe");
            if (!File.Exists(pulse)) throw new FileNotFoundException("Extract the entire Codex Pulse portable package first.");
            Process.Start("explorer.exe", @"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!App");
            Process.Start(pulse);
        } catch (Exception e) {
            MessageBox.Show(e.Message,"Codex Pulse");
        }
    }
}
