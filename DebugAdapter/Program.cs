using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Socordia.DebugAdapter;

// The debug adapter proxies the Debug Adapter Protocol between VS Code and netcoredbg. A `launch` request whose
// program is a `.scs` file or `.scsproj` is built in Debug configuration first, then forwarded with the compiled DLL.
var clientInput = new BufferedStream(Console.OpenStandardInput());
var clientOutput = Console.OpenStandardOutput();
var outputGate = new object();
var debuggerInputGate = new object();
long injectedSequence = 10_000_000;

var netcoredbgPath = NetcoredbgLocator.Find();
Process? debugger = null;
string? startupError = null;
string? launchDirectory = null;
DebuggeeProcess? debuggee = null;
var session = new SessionState();
var pendingBreakpoints = new System.Collections.Concurrent.ConcurrentDictionary<long, BreakpointRequest>();

if (netcoredbgPath is null)
{
    startupError = "netcoredbg was not found. Set SOCORDIA_NETCOREDBG or place netcoredbg beside the debug adapter.";
}
else
{
    try
    {
        var info = new ProcessStartInfo
        {
            FileName = netcoredbgPath,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        info.ArgumentList.Add("--interpreter=vscode");
        debugger = Process.Start(info);
        if (debugger is null)
            startupError = $"Could not start netcoredbg at '{netcoredbgPath}'.";
    }
    catch (Exception exception)
    {
        startupError = $"Could not start netcoredbg at '{netcoredbgPath}': {exception.Message}";
    }
}

if (startupError is not null)
    Console.Error.WriteLine(startupError);

if (debugger is not null)
{
    var childOutput = new BufferedStream(debugger.StandardOutput.BaseStream);
    _ = Task.Run(() =>
    {
        while (true)
        {
            byte[]? message;
            try
            {
                message = DapProtocol.ReadMessage(childOutput);
            }
            catch (Exception)
            {
                break;
            }

            if (message is null)
                break;

            SendClient(MapSourcePaths(TrackSession(message)));
        }
    });

    _ = Task.Run(() =>
    {
        try
        {
            string? line;
            while ((line = debugger.StandardError.ReadLine()) is not null)
                Console.Error.WriteLine(line);
        }
        catch (Exception)
        {
            // The debugger process ended while a line was being read.
        }
    });
}

while (true)
{
    byte[]? raw;
    try
    {
        raw = DapProtocol.ReadMessage(clientInput);
    }
    catch (Exception)
    {
        break;
    }

    if (raw is null)
        break;

    string? type = null;
    string? command = null;
    long requestSequence = 0;

    try
    {
        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("type", out var typeElement) && typeElement.ValueKind == JsonValueKind.String)
                type = typeElement.GetString();
            if (root.TryGetProperty("command", out var commandElement) && commandElement.ValueKind == JsonValueKind.String)
                command = commandElement.GetString();
            if (root.TryGetProperty("seq", out var sequenceElement) && sequenceElement.TryGetInt64(out var sequence))
                requestSequence = sequence;
        }
    }
    catch (JsonException)
    {
        // An unparsable message is still forwarded so the debugger can report it.
    }

    if (debugger is null)
    {
        if (type == "request")
            SendError(requestSequence, command ?? string.Empty,
                startupError ?? "The netcoredbg process is not running.");
        continue;
    }

    if (type == "request" && command == "launch")
    {
        var launch = ParseObject(raw);
        if (launch is not null)
        {
            if (launch["arguments"] is not JsonObject)
                launch["arguments"] = new JsonObject();

            var arguments = launch["arguments"]!.AsObject();
            var prepared = await LaunchPreparation.PrepareAsync(arguments);
            if (!prepared.Success)
            {
                var message = prepared.Error ?? "Could not prepare the launch.";
                SendOutput(message + "\n");
                SendError(requestSequence, "launch", message);
                continue;
            }

            launchDirectory = arguments["cwd"]?.GetValue<string>();

            var attach = StartDebuggee(arguments, requestSequence, out var startError);
            if (startError is not null)
            {
                SendOutput(startError + "\n");
                SendError(requestSequence, "launch", startError);
                continue;
            }

            Forward(attach is not null ? Encoding.UTF8.GetBytes(attach.ToJsonString()) : Encoding.UTF8.GetBytes(launch.ToJsonString()));
            continue;
        }
    }

    if (type == "request" && command == "configurationDone" && debuggee is not null)
    {
        Forward(raw);
        if (!await DiagnosticPort.ResumeAsync(debuggee.Id, TimeSpan.FromSeconds(10)))
            SendOutput("The program could not be resumed after the debugger attached.\n");

        continue;
    }

    if (type == "request" && command == "evaluate" && debuggee is not null)
    {
        var evaluate = ParseObject(raw);
        if (evaluate is not null && ConsoleInputRouting.TryGetProgramInput(evaluate, session.Stopped, out var input))
        {
            debuggee.WriteLine(input);
            SendResponse(requestSequence, "evaluate", new JsonObject { ["result"] = string.Empty, ["variablesReference"] = 0 });
            continue;
        }
    }

    if (type == "request" && command == "disconnect" && debuggee is not null)
    {
        var disconnect = ParseObject(raw);
        if (disconnect is not null)
        {
            if (disconnect["arguments"] is not JsonObject)
                disconnect["arguments"] = new JsonObject();

            disconnect["arguments"]!["terminateDebuggee"] = true;
            Forward(Encoding.UTF8.GetBytes(disconnect.ToJsonString()));
            debuggee.Kill();
            continue;
        }
    }

    if (type == "request" && command is "continue" or "next" or "stepIn" or "stepOut")
        session.Stopped = false;

    if (type == "request" && command == "breakpointLocations")
    {
        var locations = ParseObject(raw);
        if (locations is not null)
        {
            SendResponse(requestSequence, "breakpointLocations", BreakpointLocations.Answer(locations));
            continue;
        }
    }

    if (type == "request" && command == "setBreakpoints")
    {
        var breakpoints = ParseObject(raw);
        if (breakpoints is not null)
        {
            var restriction = BreakpointLocations.Restrict(breakpoints);
            if (restriction is not null)
                pendingBreakpoints[requestSequence] = restriction;

            BreakpointPathMapping.ToPdbPath(breakpoints, launchDirectory);
            Forward(Encoding.UTF8.GetBytes(breakpoints.ToJsonString()));
            continue;
        }
    }

    Forward(raw);
}

debuggee?.Dispose();

if (debugger is not null)
{
    try
    {
        if (!debugger.HasExited)
            debugger.Kill(entireProcessTree: true);
    }
    catch (Exception)
    {
        // The process already ended.
    }
}

return 0;

void Forward(byte[] message)
{
    lock (debuggerInputGate)
    {
        try
        {
            DapProtocol.WriteMessage(debugger.StandardInput.BaseStream, message);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Forwarding a request to netcoredbg failed: {exception.Message}");
        }
    }
}

void SendClient(byte[] message)
{
    lock (outputGate)
    {
        try
        {
            DapProtocol.WriteMessage(clientOutput, message);
        }
        catch (Exception)
        {
            // The editor closed the connection.
        }
    }
}

byte[] MapSourcePaths(byte[] message)
{
    var directory = launchDirectory;
    if (directory is null || message.AsSpan().IndexOf("\"path\""u8) < 0)
        return message;

    var parsed = ParseObject(message);
    return parsed is not null && BreakpointPathMapping.ToEditorPath(parsed, directory)
        ? Encoding.UTF8.GetBytes(parsed.ToJsonString())
        : message;
}

void SendObject(JsonObject message) => SendClient(Encoding.UTF8.GetBytes(message.ToJsonString()));

long NextSequence() => Interlocked.Increment(ref injectedSequence);

void SendError(long requestSequence, string command, string message)
{
    SendObject(new JsonObject
    {
        ["seq"] = NextSequence(),
        ["type"] = "response",
        ["request_seq"] = requestSequence,
        ["success"] = false,
        ["command"] = command,
        ["message"] = message
    });
}

void SendOutput(string text, string category = "stderr")
{
    SendObject(new JsonObject
    {
        ["seq"] = NextSequence(),
        ["type"] = "event",
        ["event"] = "output",
        ["body"] = new JsonObject
        {
            ["category"] = category,
            ["output"] = text
        }
    });
}

void SendResponse(long requestSequence, string command, JsonObject body)
{
    SendObject(new JsonObject
    {
        ["seq"] = NextSequence(),
        ["type"] = "response",
        ["request_seq"] = requestSequence,
        ["success"] = true,
        ["command"] = command,
        ["body"] = body
    });
}

// Starts the program with redirected streams and returns the `attach` request that replaces the editor's `launch`.
// A launch that stops at the entry point, or a program that is not a DLL, stays with netcoredbg's own launch.
JsonObject? StartDebuggee(JsonObject arguments, long requestSequence, out string? error)
{
    error = null;
    var program = arguments["program"]?.GetValue<string>();
    if (program is null
        || !program.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
        || arguments["stopAtEntry"]?.GetValue<bool>() == true)
        return null;

    var programArguments = arguments["args"] is JsonArray array
        ? array.Select(node => node?.GetValue<string>() ?? string.Empty).ToList()
        : [];

    Dictionary<string, string>? environment = null;
    if (arguments["env"] is JsonObject env)
    {
        environment = [];
        foreach (var (key, value) in env)
            environment[key] = value?.GetValue<string>() ?? string.Empty;
    }

    debuggee = DebuggeeProcess.Start(program, programArguments, arguments["cwd"]?.GetValue<string>(), environment,
        (category, text) => SendOutput(text, category), out error);
    if (debuggee is null)
        return null;

    session.LaunchRequestSequence = requestSequence;
    return new JsonObject
    {
        ["seq"] = requestSequence,
        ["type"] = "request",
        ["command"] = "attach",
        ["arguments"] = new JsonObject
        {
            ["processId"] = debuggee.Id,
            ["justMyCode"] = arguments["justMyCode"]?.GetValue<bool>() ?? true,
            ["enableStepFiltering"] = arguments["enableStepFiltering"]?.GetValue<bool>() ?? true
        }
    };
}

// Follows whether the program is stopped and answers the editor's `launch` with the response to the `attach` request.
byte[] TrackSession(byte[] message)
{
    var parsed = ParseObject(message);
    if (parsed is null)
        return message;

    var kind = parsed["type"]?.GetValue<string>();
    if (kind == "event")
    {
        switch (parsed["event"]?.GetValue<string>())
        {
            case "stopped":
                session.Stopped = true;
                break;
            case "continued":
                session.Stopped = false;
                break;
        }

        return message;
    }

    if (kind == "response" && parsed["request_seq"]?.GetValue<long>() is { } requestSeq
        && pendingBreakpoints.TryRemove(requestSeq, out var pending))
    {
        BreakpointLocations.Restore(parsed, pending);
        return Encoding.UTF8.GetBytes(parsed.ToJsonString());
    }

    if (kind == "response" && parsed["command"]?.GetValue<string>() == "initialize" && parsed["body"] is JsonObject capabilities)
    {
        capabilities["supportsBreakpointLocationsRequest"] = true;
        return Encoding.UTF8.GetBytes(parsed.ToJsonString());
    }

    var launchSequence = session.LaunchRequestSequence;
    if (kind == "response" && launchSequence != 0 && parsed["command"]?.GetValue<string>() == "attach"
        && parsed["request_seq"]?.GetValue<long>() == launchSequence)
    {
        parsed["command"] = "launch";
        return Encoding.UTF8.GetBytes(parsed.ToJsonString());
    }

    return message;
}

static JsonObject? ParseObject(byte[] raw)
{
    try
    {
        return JsonNode.Parse(raw) as JsonObject;
    }
    catch (JsonException)
    {
        return null;
    }
}
