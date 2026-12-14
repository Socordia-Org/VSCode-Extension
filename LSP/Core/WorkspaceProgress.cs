using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.WorkDone;

namespace Socordia.LSP.Core;

// Shows a progress indicator in the editor while a folder of the workspace is read, since a large project can take a
// while. The indicator is only shown when the editor asked for progress reports.
public sealed class WorkspaceProgress(IServerWorkDoneManager progress, FeatureSettings features)
{
    public async Task RunAsync(string title, Action work)
    {
        if (!features.Progress)
        {
            work();
            return;
        }

        var observer = await progress.Create(new WorkDoneProgressBegin { Title = title });
        observer.OnNext(new WorkDoneProgressReport { Message = "Reading the project" });

        await Task.Run(work);

        observer.OnNext(new WorkDoneProgressReport { Message = "Done" });
        observer.OnCompleted();
    }
}