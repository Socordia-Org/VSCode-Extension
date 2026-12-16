namespace Socordia.LSP.Analysis;

// The task type an async function returns, and the expressions that make its synchronous equivalent still return a task.
internal sealed class TaskReturnType
{
    public TaskReturnType(bool generic, string completedExpression, string wrapPrefix)
    {
        Generic = generic;
        CompletedExpression = completedExpression;
        WrapPrefix = wrapPrefix;
    }

    public bool Generic { get; }
    public string CompletedExpression { get; }
    public string WrapPrefix { get; }
}
