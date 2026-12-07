using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace M0045.Probe;

internal static class Program
{
    private static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string Sha256(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs));
    }

    private static int Main(string[] args)
    {
        string sdk = Arg(args, "--sdk-root") ?? throw new ArgumentException("--sdk-root required");
        string inputs = Arg(args, "--inputs") ?? throw new ArgumentException("--inputs required");
        string outDir = Arg(args, "--out") ?? throw new ArgumentException("--out required");
        string mode = Arg(args, "--mode") ?? "sdk";
        Directory.CreateDirectory(outDir);

        var report = new Report();
        report.AddRedaction(sdk, "<SDK_ROOT>");
        report.AddRedaction(inputs, "<FIXTURES>");
        report.AddRedaction(outDir, "<OUT>");
        report.AddRedaction(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, '/'), "<PROBE_BIN>");
        report.Info($"mode={mode} runtime={Environment.Version} os={RuntimeInformation.OSDescription} arch={RuntimeInformation.ProcessArchitecture}");

        try
        {
#if WORKBENCH
            if (mode == "naive")
            {
                Coexistence.NaiveSameContext(sdk, report);
            }
            else
            {
                Coexistence.RoslynBefore(report);
                RunSdkFixtures(sdk, inputs, outDir, report);
                Coexistence.RoslynAfter(report);
            }
#else
            RunSdkFixtures(sdk, inputs, outDir, report);
#endif
        }
        catch (Exception e)
        {
            report.Expect("harness.completed", false, e.GetType().FullName + ": " + e.Message);
        }

        File.WriteAllText(Path.Combine(outDir, "results.txt"), report.Text);
        Console.Write(report.Text);
        Console.WriteLine($"SUMMARY passes={report.Passes} failures={report.Failures}");
        return report.Failures == 0 ? 0 : 1;
    }

    private static void RunSdkFixtures(string sdk, string inputs, string outDir, Report report)
    {
        var host = new SdkRazorHost(sdk);
        report.Info("compiler assembly=" + host.Razor.FullName + " file=" + Path.GetRelativePath(sdk, host.CompilerPath) + " sha256=" + Sha256(host.CompilerPath));
        foreach (var a in host.LoadedInContext)
            report.Info("isolated-context assembly=" + a.GetName().Name + " version=" + a.GetName().Version + " file=" + Path.GetRelativePath(sdk, a.Location));
        Fixtures.RunAll(host, inputs, outDir, report);
    }
}
