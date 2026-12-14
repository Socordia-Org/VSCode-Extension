using System.Text.Json;
using MediatR;
using OmniSharp.Extensions.DebugAdapter.Protocol.Events;
using OmniSharp.Extensions.DebugAdapter.Protocol.Models;
using OmniSharp.Extensions.DebugAdapter.Protocol.Requests;
using OmniSharp.Extensions.DebugAdapter.Server;
using Thread = OmniSharp.Extensions.DebugAdapter.Protocol.Models.Thread;
using Socordia.DebugAdapter;

// The debug adapter: VS Code starts this process and talks the Debug Adapter Protocol over stdin and stdout.
var server = await DebugAdapterServer.From(options => options
    .WithInput(Console.OpenStandardInput())
    .WithOutput(Console.OpenStandardOutput())
    .OnRequest("initialize", (InitializeRequestArguments _) => Task.FromResult(new InitializeResponse { SupportsConfigurationDoneRequest = true }))
    .OnLaunch(args =>
    {
        // "program" is not a typed field, so it is read from the extension data that holds unknown launch fields.
        Session.Path = args.ExtensionData is { } data && data.TryGetValue("program", out var value) ? value?.ToString() : null;
        Session.Runtime = Session.Path is { } file && File.Exists(file) ? new MockRuntime(File.ReadAllText(file)) : null;
        return Task.FromResult(new LaunchResponse());
    })
    .OnRequest("setBreakpoints", (SetBreakpointsArguments args) =>
    {
        Session.Runtime?.SetBreakpoints(args.Breakpoints?.Select(b => (int)b.Line) ?? []);
        return Task.FromResult(new SetBreakpointsResponse
        {
            Breakpoints = new Container<Breakpoint>((args.Breakpoints ?? []).Select(b => new Breakpoint { Verified = true, Line = b.Line }))
        });
    })
    .OnRequest("configurationDone", (ConfigurationDoneArguments _) => Task.FromResult(new ConfigurationDoneResponse()))
    .OnRequest("threads", (ThreadsArguments _) => Task.FromResult(new ThreadsResponse { Threads = new Container<Thread>(new Thread { Id = 1, Name = "main" }) }))
    .OnRequest("stackTrace", (StackTraceArguments _) => Task.FromResult(new StackTraceResponse
    {
        StackFrames = new Container<StackFrame>(new StackFrame { Id = 1, Name = "main", Line = Session.Runtime?.CurrentLine ?? 1, Column = 1, Source = new Source { Path = Session.Path } }),
        TotalFrames = 1
    }))
    .OnRequest("scopes", (ScopesArguments _) => Task.FromResult(new ScopesResponse
    {
        Scopes = new Container<Scope>(new Scope { Name = "Locals", VariablesReference = 1, Expensive = false })
    }))
    .OnRequest("variables", (VariablesArguments _) => Task.FromResult(new VariablesResponse
    {
        Variables = new Container<Variable>([.. (Session.Runtime?.Variables() ?? new Dictionary<string, string>())
            .Select(v => new Variable { Name = v.Key, Value = v.Value, VariablesReference = 0 })])
    }))
    .OnRequest("next", (NextArguments _) => { Step(); return Task.FromResult(new NextResponse()); })
    .OnRequest("continue", (ContinueArguments _) => { Resume(); return Task.FromResult(new ContinueResponse()); })
    .OnRequest("disconnect", (DisconnectArguments _) => { Session.Finished.TrySetResult(); return Task.FromResult(new DisconnectResponse()); })
);

await Session.Finished.Task;

static void Step()
{
    var runtime = Session.Runtime;
    if (runtime is null) return;
    runtime.Step();
    Announce(runtime);
}

static void Resume()
{
    var runtime = Session.Runtime;
    if (runtime is null) return;
    runtime.Continue();
    Announce(runtime);
}

static void Announce(MockRuntime runtime)
{
    Session.Server?.SendNotification("stopped", new StoppedEvent { Reason = runtime.Finished ? "entry" : "step", ThreadId = 1, AllThreadsStopped = true });
}

// Holds the current debug session. Only one session runs at a time, as in the Mock Debug sample.
static class Session
{
    public static MockRuntime? Runtime { get; set; }
    public static string? Path { get; set; }
    public static DebugAdapterServer? Server { get; set; }
    public static readonly TaskCompletionSource Finished = new();
}
