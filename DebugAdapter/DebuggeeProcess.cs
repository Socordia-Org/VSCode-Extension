using System.Diagnostics;
using System.Text;

namespace Socordia.DebugAdapter;

// netcoredbg in VS Code mode gives the program an internal stdin pipe that nothing writes to, so `Console.ReadLine`
// never returns. The adapter therefore starts the program itself with redirected streams, lets netcoredbg attach and
// writes the text of the debug console into the program's stdin.
public sealed class DebuggeeProcess : IDisposable
{
    private readonly Process _process;

    private DebuggeeProcess(Process process) => _process = process;

    public int Id => _process.Id;

    public bool HasExited => _process.HasExited;

    public static DebuggeeProcess? Start(string program, IEnumerable<string> arguments, string? cwd,
        IReadOnlyDictionary<string, string>? environment, Action<string, string> onOutput, out string? error)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        if (!string.IsNullOrWhiteSpace(cwd))
            info.WorkingDirectory = cwd;

        info.ArgumentList.Add(program);
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);

        if (environment is not null)
        {
            foreach (var (key, value) in environment)
                info.Environment[key] = value;
        }

        // The runtime waits for ResumeStartup, so the debugger is attached before the first line of the program runs.
        info.Environment["DOTNET_DefaultDiagnosticPortSuspend"] = "1";

        // netcoredbg cannot switch the JIT to unoptimized code for a process it attaches to. Without these settings
        // the debugger treats the build as a Release build and leaves its breakpoints pending.
        info.Environment["DOTNET_TieredCompilation"] = "0";
        info.Environment["DOTNET_TC_QuickJitForLoops"] = "0";
        info.Environment["DOTNET_ReadyToRun"] = "0";
        info.Environment["DOTNET_JitMinOpts"] = "1";

        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (Exception exception)
        {
            error = $"Could not start 'dotnet {program}': {exception.Message}";
            return null;
        }

        if (process is null)
        {
            error = $"Could not start 'dotnet {program}'.";
            return null;
        }

        var debuggee = new DebuggeeProcess(process);
        _ = Task.Run(() => Pump(process.StandardOutput, "stdout", onOutput));
        _ = Task.Run(() => Pump(process.StandardError, "stderr", onOutput));
        error = null;
        return debuggee;
    }

    // The runtime prints a notice about the suspended start; it is not output of the program.
    private static void Pump(StreamReader reader, string category, Action<string, string> onOutput)
    {
        var buffer = new char[4096];
        var pending = new StringBuilder();

        try
        {
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                pending.Append(buffer, 0, read);
                var text = pending.ToString();
                if (text.StartsWith("The runtime has been configured to pause", StringComparison.Ordinal))
                {
                    var end = text.LastIndexOf("DOTNET_DefaultDiagnosticPortSuspend=1", StringComparison.Ordinal);
                    if (end < 0)
                        continue;

                    var newline = text.IndexOf('\n', end);
                    if (newline < 0)
                        continue;

                    text = text[(newline + 1)..];
                }

                pending.Clear();
                if (text.Length > 0)
                    onOutput(category, text);
            }
        }
        catch (Exception)
        {
            // The process ended while the stream was being read.
        }
    }

    public bool WriteLine(string text)
    {
        try
        {
            _process.StandardInput.WriteLine(text);
            _process.StandardInput.Flush();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Kill()
    {
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // The process already ended.
        }
    }

    public void Dispose()
    {
        Kill();
        _process.Dispose();
    }
}
