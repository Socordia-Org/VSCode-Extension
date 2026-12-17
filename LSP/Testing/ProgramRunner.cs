using System.Diagnostics;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.LSP.Core;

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
        if (projectFile is null)
            return new TestRunOutcome(false, "No Socordia project file was found for this document.");

        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (var argument in BuildArguments(projectFile))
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
