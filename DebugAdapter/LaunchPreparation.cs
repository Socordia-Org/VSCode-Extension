using System.Diagnostics;
using System.Text.Json.Nodes;
using SocordiaC;

namespace Socordia.DebugAdapter;

public sealed record LaunchResult(bool Success, string? Error);

// Resolves the `program` of a launch request to a compiled assembly the debugger can run. A `.scs` file or `.scsproj`
// is built in Debug configuration first, so the compiler writes symbols and PDB that the debugger uses.
public static class LaunchPreparation
{
    public static async Task<LaunchResult> PrepareAsync(JsonObject args)
    {
        var programText = args["program"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(programText))
            return new(false, "The launch configuration has no 'program'.");

        var cwd = args["cwd"]?.GetValue<string>();
        if (!Path.IsPathRooted(programText) && !string.IsNullOrWhiteSpace(cwd))
            programText = Path.Combine(cwd, programText);

        string program;
        try
        {
            program = Path.GetFullPath(programText);
        }
        catch (Exception exception)
        {
            return new(false, $"The program path '{programText}' is not valid: {exception.Message}");
        }

        var extension = Path.GetExtension(program);
        if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            if (!File.Exists(program))
                return new(false, $"The compiled program '{program}' does not exist.");

            args["program"] = program;
            EnsureCwd(args, Path.GetDirectoryName(program)!);
            return Complete(args, program);
        }

        if (extension.Equals(".scs", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".scsproj", StringComparison.OrdinalIgnoreCase))
        {
            var project = extension.Equals(".scsproj", StringComparison.OrdinalIgnoreCase)
                ? program
                : FindProject(Path.GetDirectoryName(program));

            if (project is null)
            {
                // A .scs file without a project is compiled on its own, so it can be debugged like a project.
                if (!extension.Equals(".scs", StringComparison.OrdinalIgnoreCase))
                {
                    return new(false,
                        $"No .scsproj was found for '{program}'. Build the project first or point 'program' at the compiled DLL.");
                }

                var loose = await LooseProgram.BuildAsync(program);
                if (!loose.Success)
                    return new(false, $"Compiling '{program}' failed:\n{loose.Error}");

                args["program"] = loose.Assembly;
                EnsureCwd(args, Path.GetDirectoryName(program)!);
                return Complete(args, loose.Assembly!);
            }

            var build = await BuildAsync(project);
            if (!build.Success)
                return build;

            var output = FindOutput(project);
            if (output is null)
                return new(false, $"The build of '{project}' produced no Debug output with a runtimeconfig.json.");

            args["program"] = output;
            EnsureCwd(args, Path.GetDirectoryName(project)!);
            return Complete(args, output);
        }

        if (!File.Exists(program))
            return new(false, $"The program '{program}' does not exist.");

        args["program"] = program;
        EnsureCwd(args, Path.GetDirectoryName(program)!);
        return Complete(args, program);
    }

    private static LaunchResult Complete(JsonObject args, string program)
    {
        var runtimeConfig = Path.ChangeExtension(program, ".runtimeconfig.json");
        if (!File.Exists(runtimeConfig))
        {
            return new(false,
                $"The program '{program}' has no runtimeconfig.json beside it. Build the project in Debug configuration.");
        }

        return new(true, null);
    }

    private static void EnsureCwd(JsonObject args, string directory)
    {
        if (args["cwd"] is null || string.IsNullOrWhiteSpace(args["cwd"]?.GetValue<string>()))
            args["cwd"] = directory;
    }

    private static string? FindProject(string? startDirectory)
    {
        for (var directory = startDirectory; !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
        {
            if (!Directory.Exists(directory))
                continue;

            var projects = Directory.GetFiles(directory, "*.scsproj", SearchOption.TopDirectoryOnly);
            if (projects.Length > 0)
                return projects.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).First();
        }

        return null;
    }

    private static async Task<LaunchResult> BuildAsync(string project)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(project)!
        };
        psi.ArgumentList.Add("build");
        psi.ArgumentList.Add(project);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("Debug");
        psi.ArgumentList.Add("--nologo");
        psi.ArgumentList.Add("--verbosity");
        psi.ArgumentList.Add("quiet");

        try
        {
            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var output = (await stdout + await stderr).Trim();

            return process.ExitCode == 0
                ? new(true, null)
                : new(false, $"dotnet build failed ({process.ExitCode}):\n{output}");
        }
        catch (Exception exception)
        {
            return new(false, $"Could not run 'dotnet build': {exception.Message}");
        }
    }

    private static string? FindOutput(string project)
    {
        var directory = Path.GetDirectoryName(project)!;
        var name = Path.GetFileNameWithoutExtension(project) + ".dll";

        try
        {
            return Directory.GetFiles(directory, name, SearchOption.AllDirectories)
                .Where(file => file.Replace('\\', '/')
                    .Contains("/bin/Debug/", StringComparison.OrdinalIgnoreCase))
                .Where(file => File.Exists(Path.ChangeExtension(file, ".runtimeconfig.json")))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
