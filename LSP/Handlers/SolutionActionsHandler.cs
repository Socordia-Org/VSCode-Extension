using System.Diagnostics;
using MediatR;
using OmniSharp.Extensions.JsonRpc;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// A project template of the Socordia templates. Short is the name `dotnet new` takes.
public record ProjectTemplate(string Short, string Name);

// Lists the installed Socordia project templates, so the outline can offer them.
[Method(Name, Direction.ClientToServer)]
public record ListTemplatesParams : IRequest<ListTemplatesResult>
{
    public const string Name = "socordia/listTemplates";
}

public record ListTemplatesResult(IReadOnlyList<ProjectTemplate> Templates, string? Error);

// Rebuilds the project index from the project files and their assets, so packages installed while the server runs are
// known without a restart.
[Method(ReloadProjectsParams.MethodName, Direction.ClientToServer)]
public record ReloadProjectsParams : IRequest<ReloadProjectsResult>
{
    public const string MethodName = "socordia/reloadProjects";
}

public record ReloadProjectsResult;

public class ReloadProjectsHandler(Workspace workspace) : IJsonRpcRequestHandler<ReloadProjectsParams, ReloadProjectsResult>
{
    public Task<ReloadProjectsResult> Handle(ReloadProjectsParams request, CancellationToken cancellationToken)
    {
        workspace.ReloadProjects();
        return Task.FromResult(new ReloadProjectsResult());
    }
}

// Creates a project from a template beside the solution and adds it to the solution.
[Method(MethodName, Direction.ClientToServer)]
public record AddProjectParams(string Solution, string Template, string Name) : IRequest<AddProjectResult>
{
    public const string MethodName = "socordia/addProject";
}

public record AddProjectResult(string? Project, string? Error);

public class ListTemplatesHandler : IJsonRpcRequestHandler<ListTemplatesParams, ListTemplatesResult>
{
    public async Task<ListTemplatesResult> Handle(ListTemplatesParams request, CancellationToken cancellationToken)
    {
        var result = await DotnetCommand.RunAsync(["new", "list", "--language", "Socordia"], null, cancellationToken);
        if (result.ExitCode != 0)
            return new ListTemplatesResult([], result.Output.Trim());

        return new ListTemplatesResult(TemplatesIn(result.Output), null);
    }

    // The table has a header with a Short Name column. The column starts where the header says, so the rows are cut at
    // that position, which works in every display language. Continuation rows without a short name are skipped.
    public static IReadOnlyList<ProjectTemplate> TemplatesIn(string output)
    {
        var lines = output.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var header = lines.FirstOrDefault(line => line.Contains("Short Name", StringComparison.Ordinal)
            || line.Contains("Kurzname", StringComparison.Ordinal));
        if (header is null)
            return [];

        var shortNameColumn = header.IndexOf(header.Contains("Short Name", StringComparison.Ordinal) ? "Short Name" : "Kurzname",
            StringComparison.Ordinal);

        // The rows follow the header and the dashed line under it. The display name is left of the short name column.
        var rows = lines.SkipWhile(line => line != header).Skip(2);
        var templates = new List<ProjectTemplate>();
        foreach (var row in rows)
        {
            if (row.Length <= shortNameColumn)
                continue;

            var displayName = row[..shortNameColumn].Trim();
            var shortColumn = row[shortNameColumn..].Trim();
            if (displayName.Length == 0 || shortColumn.Length == 0)
                continue;

            templates.Add(new ProjectTemplate(shortColumn.Split(',', StringSplitOptions.TrimEntries)[0].Split(' ')[0], displayName));
        }

        return templates.DistinctBy(template => template.Short).ToList();
    }
}

public class AddProjectHandler : IJsonRpcRequestHandler<AddProjectParams, AddProjectResult>
{
    public async Task<AddProjectResult> Handle(AddProjectParams request, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(request.Solution));
        if (folder is null)
            return new AddProjectResult(null, "The solution has no folder.");

        // The project lives in a folder of its name beside the solution.
        var output = Path.Combine(folder, request.Name);
        var created = await DotnetCommand.RunAsync(["new", request.Template, "--language", "Socordia", "--name", request.Name,
            "--output", output], folder, cancellationToken);
        if (created.ExitCode != 0)
            return new AddProjectResult(null, created.Output.Trim());

        // Any MSBuild project file counts, so a template for another language still adds its project.
        var project = Directory.EnumerateFiles(output, "*.*proj", SearchOption.TopDirectoryOnly).FirstOrDefault();
        if (project is null)
            return new AddProjectResult(null, "The template did not create a project file.");

        // `dotnet sln add` writes the entry in the format of the solution, so a .slnx stays a .slnx.
        var added = await DotnetCommand.RunAsync(["sln", request.Solution, "add", project], folder, cancellationToken);
        if (added.ExitCode != 0)
            return new AddProjectResult(null, added.Output.Trim());

        return new AddProjectResult(project, null);
    }
}

// Runs the dotnet CLI in a folder and returns its exit code and output. A failure to start yields exit code -1.
internal static class DotnetCommand
{
    public static async Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> arguments, string? workingDirectory,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo);
        if (process is null)
            return (-1, "Could not start 'dotnet'.");

        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return (process.ExitCode, await stdout + await stderr);
    }
}
