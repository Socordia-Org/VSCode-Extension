using System.IO.Pipes;

namespace Socordia.DebugAdapter;

// A runtime started with DOTNET_DefaultDiagnosticPortSuspend waits at startup until a diagnostics client sends
// ResumeStartup. The debugger attaches first and the adapter then releases the runtime through its IPC pipe.
public static class DiagnosticPort
{
    private static readonly byte[] Magic = "DOTNET_IPC_V1\0"u8.ToArray();

    // Header: magic, size 20, command set Process (0x04), command ResumeRuntime (0x01), reserved.
    private static byte[] ResumeStartupMessage()
    {
        var message = new byte[Magic.Length + 6];
        Magic.CopyTo(message, 0);
        message[Magic.Length] = 20;
        message[Magic.Length + 2] = 0x04;
        message[Magic.Length + 3] = 0x01;
        return message;
    }

    public static async Task<bool> ResumeAsync(int processId, TimeSpan timeout)
    {
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", $"dotnet-diagnostic-{processId}", PipeDirection.InOut,
                PipeOptions.Asynchronous);
            await pipe.ConnectAsync(cancellation.Token);

            var message = ResumeStartupMessage();
            await pipe.WriteAsync(message, cancellation.Token);
            await pipe.FlushAsync(cancellation.Token);

            var reply = new byte[Magic.Length + 6];
            var read = await pipe.ReadAsync(reply, cancellation.Token);
            return read >= Magic.Length && reply.AsSpan(0, Magic.Length).SequenceEqual(Magic);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or TimeoutException)
        {
            return false;
        }
    }
}
