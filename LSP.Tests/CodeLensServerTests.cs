using System.IO.Pipes;
using System.Text;
using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Server;
using Xunit;

namespace Socordia.LSP.Tests;

// Drives the server the editor starts, over the same stdio protocol, so the code lens capability, the handler
// registration and the JSON the editor reads are all covered - not just the handler in isolation.
public class CodeLensServerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static async Task<(JObject Resolve, JObject Hints)> Run()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"lsp_{Guid.NewGuid():N}")).FullName;
        var document = Path.Combine(root, "use.scs");

        File.WriteAllText(document, """
            func triple(v: i32) -> i32 { return v * 3; }

            func use() -> i32 { let count = triple(1); return triple(count); }
            """);
        File.WriteAllText(Path.Combine(root, "Socordia.scsproj"), "<Project Sdk=\"Socordia.Sdk\" />");

        using var toServer = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.None, 1 << 20);
        using var fromServer = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None, 1 << 20);
        using var serverIn = new AnonymousPipeClientStream(PipeDirection.In, toServer.ClientSafePipeHandle);
        using var serverOut = new AnonymousPipeClientStream(PipeDirection.Out, fromServer.ClientSafePipeHandle);

        // The server completes its own start only after the handshake, so it is started without waiting for it.
        var starting = LSP.Program.CreateServer(serverIn, serverOut);
        LanguageServer? server = null;

        try
        {
            await Send(toServer, new
            {
                jsonrpc = "2.0",
                id = 1,
                method = "initialize",
                @params = new
                {
                    processId = Environment.ProcessId,
                    rootUri = new Uri(root).AbsoluteUri,
                    // VS Code registers dynamically, so the capability arrives as a request after the handshake.
                    capabilities = new { textDocument = new { codeLens = new { dynamicRegistration = true } } }
                }
            });

            var initialize = await Step("initialize Antwort", Read(fromServer));
            Assert.Equal("Socordia LSP", initialize["result"]?["serverInfo"]?["name"]?.Value<string>());

            // The server finishes its own start only after the editor has confirmed the handshake, and then asks the
            // editor to register the code lens capability.
            await Send(toServer, new { jsonrpc = "2.0", method = "initialized", @params = new { } });
            server = await Step("Serverstart", starting);

            var registration = await Step("Registrierung", Read(fromServer));
            Assert.Equal("client/registerCapability", registration["method"]?.Value<string>());
            Assert.Contains("textDocument/codeLens",
                registration["params"]!["registrations"]!.Children<JObject>()
                    .Select(item => item["method"]?.Value<string>()));

            // Answering the registration completes the client side of the dynamic capability.
            await Send(toServer, new { jsonrpc = "2.0", id = registration["id"]!.Value<int>(), result = (object?)null });

            await Send(toServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new
                {
                    textDocument = new
                    {
                        uri = new Uri(document).AbsoluteUri,
                        languageId = "socordia",
                        version = 1,
                        text = File.ReadAllText(document)
                    }
                }
            });

            await Send(toServer, new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "textDocument/codeLens",
                @params = new { textDocument = new { uri = new Uri(document).AbsoluteUri } }
            });

            var lenses = await Step("codeLens Antwort", Read(fromServer));
            var lens = lenses["result"]!.Children<JObject>()
                .Single(item => item["data"]?["name"]?.Value<string>() == "triple");

            await Send(toServer, new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "codeLens/resolve",
                @params = lens
            });

            var resolved = await Step("resolve Antwort", Read(fromServer));

            await Send(toServer, new
            {
                jsonrpc = "2.0",
                id = 4,
                method = "textDocument/inlayHint",
                @params = new
                {
                    textDocument = new { uri = new Uri(document).AbsoluteUri },
                    range = new
                    {
                        start = new { line = 0, character = 0 },
                        end = new { line = 10, character = 0 }
                    }
                }
            });

            return (resolved, await Step("inlayHint Antwort", Read(fromServer)));
        }
        finally
        {
            server?.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Server_ResolvesTheReferenceCountOfTheLens()
    {
        var (resolved, _) = await Run().WaitAsync(Timeout);
        var command = resolved["result"]!["command"]!;

        Assert.Equal("2 references", command["title"]?.Value<string>());
        Assert.Equal("socordia.showReferences", command["command"]?.Value<string>());

        // The arguments are the document, the position and the places, so the uses are the fourth one.
        Assert.Equal(2, command["arguments"]![3]!.Count());
    }

    // The same session answers the inlay hint request, so the capability is registered and the type of `count`
    // reaches the editor.
    [Fact]
    public async Task Server_ServesTheTypeOfAVariableWithoutOne()
    {
        var (_, hints) = await Run().WaitAsync(Timeout);

        var hint = Assert.Single(hints["result"]!.Children<JObject>());

        Assert.Equal(": i32", hint["label"]?.Value<string>());
    }

    private static async Task<T> Step<T>(string label, Task<T> task)
    {
        try
        {
            return await task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException($"Zeitüberschreitung bei: {label}");
        }
    }

    private static async Task Send(Stream stream, object message)
    {
        var body = Encoding.UTF8.GetBytes(JObject.FromObject(message).ToString(Newtonsoft.Json.Formatting.None));
        var head = Encoding.UTF8.GetBytes($"Content-Length: {body.Length}\r\n\r\n");

        await stream.WriteAsync(head);
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    // Reads the next framed message, skipping the server's log notifications.
    private static async Task<JObject> Read(Stream stream)
    {
        while (true)
        {
            var length = await ReadHeader(stream);
            var buffer = new byte[length];
            var read = 0;

            while (read < length)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(read));
                Assert.True(count > 0, "Der Server hat die Verbindung geschlossen.");

                read += count;
            }

            var message = Parse(Encoding.UTF8.GetString(buffer), length);

            if (message.ContainsKey("id"))
                return message;
        }
    }

    private static JObject Parse(string text, int declared)
    {
        try
        {
            return JObject.Parse(text);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Ungültige Nachricht ({declared} Bytes): {text[^80..]}", exception);
        }
    }

    private static async Task<int> ReadHeader(Stream stream)
    {
        var line = new StringBuilder();
        var single = new byte[1];
        var length = -1;

        // The header block ends with a blank line, so the length is remembered until that line arrives. Returning
        // right after the Content-Length line would leave the closing "\r\n" for the body reader to swallow.
        while (true)
        {
            var count = await stream.ReadAsync(single);
            Assert.True(count > 0, "Der Server hat die Verbindung geschlossen.");

            var character = (char)single[0];

            if (character == '\n')
            {
                var text = line.ToString();
                line.Clear();

                if (text.Length == 0)
                {
                    if (length >= 0)
                        return length;

                    continue;
                }

                if (text.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    length = int.Parse(text["Content-Length:".Length..].Trim());

                continue;
            }

            if (character != '\r')
                line.Append(character);
        }
    }
}


