using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using ITGmaniaLauncher.Services;

namespace ITGmaniaLauncher;

public partial class App : Application
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    protected override void OnStartup(StartupEventArgs e)
    {
        // Headless CI / local verification mode:
        //   ITGmaniaLauncher.exe --verify-patch <path-to-upstream-simply-love-dir>
        if (e.Args.Length >= 2 && string.Equals(e.Args[0], "--verify-patch", StringComparison.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            var targetDir = e.Args[1];
            if (!Directory.Exists(targetDir))
            {
                Console.Error.WriteLine($"[VerifyPatch] Directory not found: {targetDir}");
                Shutdown(2);
                return;
            }

            var report = ThemePatcher.ApplyAll(targetDir);
            foreach (var file in report.AppliedFiles)
                Console.WriteLine($"[OK] Patched {file}");

            if (!report.Success)
            {
                foreach (var err in report.Errors)
                    Console.Error.WriteLine($"[FAIL] {err}");
                Shutdown(1);
                return;
            }

            // Re-run once more to verify idempotency
            var secondPass = ThemePatcher.ApplyAll(targetDir);
            if (!secondPass.Success)
            {
                foreach (var err in secondPass.Errors)
                    Console.Error.WriteLine($"[FAIL - Idempotency] {err}");
                Shutdown(1);
                return;
            }

            Console.WriteLine($"[VerifyPatch] All {report.AppliedFiles.Count} hooks verified cleanly (including idempotency check).");
            Shutdown(0);
            return;
        }

        base.OnStartup(e);
        var window = new MainWindow();
        window.Show();
    }
}
