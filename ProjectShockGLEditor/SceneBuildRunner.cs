using System.Diagnostics;

namespace ProjectShockGLEditor;

internal static class SceneBuildRunner
{
    internal sealed record Result(bool Success, string Output);
    
    internal static async Task<Result> Build(string project, string configuration)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(project) || !File.Exists(project) ||
                !Path.GetExtension(project).Equals(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                return new(false, "Set [Play] ProjectPath in EditorSettings.ini to the game's .csproj.");
            }

            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(project))!,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };

            start.ArgumentList.Add("build");
            start.ArgumentList.Add(Path.GetFullPath(project));
            start.ArgumentList.Add("--configuration");
            start.ArgumentList.Add(configuration);
            start.ArgumentList.Add("--nologo");

            using var process = Process.Start(start) ??
                                throw new InvalidOperationException("Could not start dotnet build.");

            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();

            await process.WaitForExitAsync().ConfigureAwait(false);

            return new(process.ExitCode == 0,
                await output.ConfigureAwait(false) + "\n" + await errors.ConfigureAwait(false));
        }
        catch (Exception error)
        {
            return new(false, error.ToString());
        }
    }
}
