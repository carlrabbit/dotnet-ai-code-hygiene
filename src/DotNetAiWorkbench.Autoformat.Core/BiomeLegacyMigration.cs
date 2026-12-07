using System.Diagnostics;
using System.Text;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The native Biome 1.x to 2.x configuration migration, used only by explicit `init --biome` on a legacy root biome.json. The legacy text is copied
/// alone into a disposable scratch directory, migrated there by the verified repository-local executable, and the migrated text is returned for the
/// caller to validate. The repository root is never the migration target, and the scratch directory is removed on every path.
/// </summary>
internal static class BiomeLegacyMigration
{
    /// <summary>Migrates the legacy configuration text with native `biome migrate --write` in a scratch copy; returns the migrated text.</summary>
    internal static string Migrate(BiomeTool tool, string legacyText, ExecutionScope scope)
    {
        string directory = Path.Combine(Path.GetTempPath(), "autoformat-biome-migrate-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            string config = Path.Combine(directory, BiomePolicy.ConfigFileName);
            File.WriteAllText(config, legacyText, new UTF8Encoding(false));

            // The scratch directory is both the working directory and the explicit configuration target, so no repository configuration is searched.
            var start = new ProcessStartInfo(tool.Executable)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add("migrate");
            start.ArgumentList.Add("--write");
            start.ArgumentList.Add("--config-path=" + config);
            ObservedProcessResult result = ObservedProcess.Run(scope, "biome.migrate", start);
            string output = (result.StandardOutput + result.StandardError).Trim();
            if (result.ExitCode != 0)
            {
                throw new ProductException($"The native Biome migration of the legacy configuration failed with exit code {result.ExitCode}; the legacy root biome.json is unchanged. {output}");
            }

            if (!File.Exists(config))
            {
                throw new ProductException("The native Biome migration left no migrated configuration; the legacy root biome.json is unchanged.");
            }

            return File.ReadAllText(config);
        }
        finally
        {
            DeleteScratch(directory);
        }
    }

    private static void DeleteScratch(string directory)
    {
        if (!Directory.Exists(directory)) { return; }
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // A best-effort cleanup of owned scratch data: the repository is never touched by this path.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
