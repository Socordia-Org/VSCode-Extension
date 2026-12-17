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

            SendClient(MapSourcePaths(message));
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
            Forward(Encoding.UTF8.GetBytes(launch.ToJsonString()));
            continue;
        }
    }

    if (type == "request" && command == "setBreakpoints")
    {
        var breakpoints = ParseObject(raw);
        if (breakpoints is not null)
        {
            BreakpointPathMapping.ToPdbPath(breakpoints, launchDirectory);
            Forward(Encoding.UTF8.GetBytes(breakpoints.ToJsonString()));
            continue;
        }
    }

    Forward(raw);
}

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

void SendOutput(string text)
{
    SendObject(new JsonObject
    {
        ["seq"] = NextSequence(),
        ["type"] = "event",
        ["event"] = "output",
        ["body"] = new JsonObject
        {
            ["category"] = "stderr",
            ["output"] = text
        }
    });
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
