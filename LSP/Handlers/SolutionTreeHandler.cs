using MediatR;
using OmniSharp.Extensions.JsonRpc;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// The solution of the folder that holds a document, as a tree of solution folders, projects and the references of each
// project. The project outline asks for it.
[Method(Name, Direction.ClientToServer)]
public record SolutionTreeParams(string Document) : IRequest<SolutionTreeResult>
{
    public const string Name = "socordia/solutionTree";
}

// Solution is the path of the solution file, or null when the folder has none. Nodes is its tree.
public record SolutionTreeResult(string? Solution, IReadOnlyList<SolutionNode> Nodes);

public class SolutionTreeHandler : IJsonRpcRequestHandler<SolutionTreeParams, SolutionTreeResult>
{
    // A solution is searched for in the folder of the document and in up to three folders above it, so a solution that
    // holds the project is found even when the document sits in a subfolder.
    private const int MaxFoldersUp = 3;

    public Task<SolutionTreeResult> Handle(SolutionTreeParams request, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(request.Document));
        string? solution = null;
        for (var depth = 0; directory is not null && depth <= MaxFoldersUp && solution is null; depth++)
        {
            solution = ProjectModel.SolutionFileIn(directory);
            directory = Path.GetDirectoryName(directory);
        }

        if (solution is null)
            return Task.FromResult(new SolutionTreeResult(null, []));

        return Task.FromResult(new SolutionTreeResult(solution, SolutionTree.Read(solution)));
    }
}
