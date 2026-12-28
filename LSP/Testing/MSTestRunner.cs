using System.Diagnostics;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.LSP.Core;

namespace Socordia.LSP.Testing;

public sealed record TestRunOutcome(bool Success, string Message);

// Runs tests through MSTest's Visual Studio adapter by invoking `dotnet test` on the project that holds the document.
// The language server does not compile or execute the tests itself; the same command works from a terminal.
public static class MSTestRunner
{
    public static string FilterOf(string name) => $"FullyQualifiedName~{name}";

    // A null filter runs every test of the project.
    public static IReadOnlyList<string> BuildArguments(string projectFile, string? filter)
    {
        List<string> arguments = ["test", projectFile];
        if (filter is not null)
            arguments.AddRange(["--filter", FilterOf(filter)]);
        arguments.AddRange(["--verbosity", "minimal"]);
        return arguments;
    }

    // Runs every test of the project that holds the document, or of the first project when no document is given.
    public static async Task<TestRunOutcome> RunAllAsync(string? documentPath, CancellationToken cancellationToken = default)
    {
        var projectFile = documentPath is null ? null : ProjectModel.FindProjectFile(documentPath);
        if (projectFile is null)
            return new TestRunOutcome(false, "No Socordia project file was found for this document.");

        return await RunProjectAsync(projectFile, null, cancellationToken);
    }

    public static Task<TestRunOutcome> RunAsync(DocumentUri documentUri, string filter,
        CancellationToken cancellationToken = default) =>
        RunAsync(documentUri.GetFileSystemPath(), filter, cancellationToken);

    public static async Task<TestRunOutcome> RunAsync(string documentPath, string filter,
        CancellationToken cancellationToken = default)
    {
        var projectFile = ProjectModel.FindProjectFile(documentPath);
        if (projectFile is null)
            return new TestRunOutcome(false, "No Socordia project file was found for this document.");

        return await RunProjectAsync(projectFile, filter, cancellationToken);
    }

    public static async Task<TestRunOutcome> RunProjectAsync(string projectFile, string? filter,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (var argument in BuildArguments(projectFile, filter))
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
            return new TestRunOutcome(false, $"Test run failed: {exception.Message}");
        }
    }

    private static string FormatResult(bool success, int exitCode, string output)
    {
        var lines = output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .TakeLast(12)
            .ToList();

        var header = success ? "Tests passed." : $"Tests failed (exit code {exitCode}).";

        return lines.Count == 0 ? header : header + Environment.NewLine + string.Join(Environment.NewLine, lines);
    }
}
