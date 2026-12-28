using System.IO.Pipes;
using System.Text;
using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Server;
using Xunit;

namespace Socordia.LSP.Tests;

// Drives the server over the same stdio protocol the editor uses, so the published diagnostic and its unnecessary
// tag reach the client as JSON instead of only being set on the in-memory object.
public class UnreachableCodeServerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static async Task<JObject> Run(bool edit = false)
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"lsp_{Guid.NewGuid():N}")).FullName;
        var document = Path.Combine(root, "main.scs");

        File.WriteAllText(document, "func Run() {\n    return 1;\n    let x: i32 = 1;\n}\n");
        File.WriteAllText(Path.Combine(root, "Socordia.scsproj"), "<Project Sdk=\"Socordia.Sdk\" />");

        using var toServer = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.None, 1 << 20);
        using var fromServer = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None, 1 << 20);
        using var serverIn = new AnonymousPipeClientStream(PipeDirection.In, toServer.ClientSafePipeHandle);
        using var serverOut = new AnonymousPipeClientStream(PipeDirection.Out, fromServer.ClientSafePipeHandle);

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
                    // The editor registers capabilities dynamically, so the server asks before document notifications
                    // are accepted.
                    capabilities = new { textDocument = new { codeLens = new { dynamicRegistration = true } } }
                }
            });

            var initialize = await Step("initialize Antwort", ReadMessage(fromServer));
            Assert.Equal("Socordia LSP", initialize["result"]?["serverInfo"]?["name"]?.Value<string>());

            await Send(toServer, new { jsonrpc = "2.0", method = "initialized", @params = new { } });
            server = await Step("Serverstart", starting);

            var registration = await Step("Registrierung", ReadMessage(fromServer));
            Assert.Equal("client/registerCapability", registration["method"]?.Value<string>());
            await Send(toServer, new
            {
                jsonrpc = "2.0",
                id = registration["id"]!.Value<int>(),
                result = (object?)null
            });

            var documentUri = new Uri(document).AbsoluteUri;
            await Send(toServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new
                {
                    textDocument = new
                    {
                        uri = documentUri,
                        languageId = "socordia",
                        version = 1,
                        text = File.ReadAllText(document)
                    }
                }
            });

            var initialReceived = false;
            while (true)
            {
                var message = await Step("publishDiagnostics", ReadMessage(fromServer));

                // Answer any request the server sends so it does not wait for a response while publishing.
                if (message["id"] is not null && message["method"] is not null)
                {
                    await Send(toServer, new { jsonrpc = "2.0", id = message["id"]!.Value<object>(), result = (object?)null });
                    continue;
                }

                // The server normalizes the file URI, so on Windows its drive letter is lower case.
                if (message["method"]?.Value<string>() != "textDocument/publishDiagnostics" ||
                    !string.Equals(message["params"]?["uri"]?.Value<string>(), documentUri, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!edit || initialReceived)
                    return message;

                initialReceived = true;
                using var messages = new MemoryStream();
                await SendChange(2, File.ReadAllText(document));
                await SendChange(3, "func Run() {}\n");
                await SendChange(2, File.ReadAllText(document));
                await toServer.WriteAsync(messages.ToArray());
                await toServer.FlushAsync();

                Task SendChange(int version, string text) => Send(messages, new
                {
                    jsonrpc = "2.0",
                    method = "textDocument/didChange",
                    @params = new { textDocument = new { uri = documentUri, version }, contentChanges = new[] { new { text } } }
                });
            }
        }
        finally
        {
            server?.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Server_PublishesUnreachableCodeWithTheUnnecessaryTag()
    {
        var message = await Run().WaitAsync(Timeout);
        var diagnostic = message["params"]!["diagnostics"]!.Children<JObject>()
            .Single(item => item["code"]?.Value<string>() == "SOC006");

        Assert.Contains("follows a return", diagnostic["message"]?.Value<string>());
        Assert.Contains(1, diagnostic["tags"]!.Values<int>());
    }

    [Fact]
    public async Task Server_PublishesOnlyTheNewestVersionAfterRapidEdits()
    {
        var message = await Run(edit: true).WaitAsync(Timeout);
        Assert.Equal(3, message["params"]?["version"]?.Value<int>());
        Assert.DoesNotContain(message["params"]!["diagnostics"]!.Children<JObject>(),
            item => item["code"]?.Value<string>() == "SOC006");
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

    private static async Task<JObject> ReadMessage(Stream stream)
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

        return JObject.Parse(Encoding.UTF8.GetString(buffer));
    }

    private static async Task<int> ReadHeader(Stream stream)
    {
        var line = new StringBuilder();
        var single = new byte[1];
        var length = -1;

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
