using System.Diagnostics;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.LSP.Core;
using SocordiaC;

namespace Socordia.LSP.Testing;

// Runs the program of the project that holds a document, by invoking `dotnet run` on the project file. Like the test
// runner, the language server does not execute the program itself; the same command works from a terminal.
public static class ProgramRunner
{
    public static IReadOnlyList<string> BuildArguments(string projectFile) =>
    [
        "run",
        "--project",
        projectFile
    ];

    public static Task<TestRunOutcome> RunAsync(DocumentUri documentUri,
        CancellationToken cancellationToken = default) =>
        RunAsync(documentUri.GetFileSystemPath(), cancellationToken);

    public static async Task<TestRunOutcome> RunAsync(string documentPath, CancellationToken cancellationToken = default)
    {
        var projectFile = ProjectModel.FindProjectFile(documentPath);

        // A .scs file without a project is compiled on its own and its assembly is run with `dotnet`.
        var looseSource = projectFile is null && Path.GetExtension(documentPath)
            .Equals(".scs", StringComparison.OrdinalIgnoreCase);

        if (projectFile is null && !looseSource)
            return new TestRunOutcome(false, "No Socordia project file was found for this document.");

        IReadOnlyList<string> arguments;
        string workingDirectory;
        if (projectFile is null)
        {
            var build = await LooseProgram.BuildAsync(documentPath, cancellationToken);
            if (!build.Success)
                return new TestRunOutcome(false, $"Compiling the program failed:{Environment.NewLine}{build.Error}");

            arguments = [build.Assembly!];
            workingDirectory = Path.GetDirectoryName(documentPath)!;
        }
        else
        {
            arguments = BuildArguments(projectFile);
            workingDirectory = Path.GetDirectoryName(projectFile)!;
        }

        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
                return new TestRunOutcome(false, "Could not start 'dotnet'.");

            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);

            await process.WaitForExitAsync(cancellationToken);

            var output = await stdout + await stderr;
            var success = process.ExitCode == 0;

            return new TestRunOutcome(success, FormatResult(success, process.ExitCode, output));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new TestRunOutcome(false, $"Program run failed: {exception.Message}");
        }
    }

    private static string FormatResult(bool success, int exitCode, string output)
    {
        var lines = output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .TakeLast(12)
            .ToList();

        var header = success ? "Program finished." : $"Program failed (exit code {exitCode}).";

        return lines.Count == 0 ? header : header + Environment.NewLine + string.Join(Environment.NewLine, lines);
    }
}
