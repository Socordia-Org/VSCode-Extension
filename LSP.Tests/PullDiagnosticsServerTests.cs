using System.IO.Pipes;
using System.Text;
using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Server;
using Xunit;

namespace Socordia.LSP.Tests;

// Drives the server over stdio with pull diagnostics advertised, the way the VS Code client does. The server must
// answer the pull request and must not also push the same problems, because the editor shows both collections.
public class PullDiagnosticsServerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static async Task<(JObject Response, List<JObject> Pushed)> Run(
        string text = "func Run() {\n    return 1;\n    let x: i32 = 1;\n}\n")
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"lsp_{Guid.NewGuid():N}")).FullName;
        var document = Path.Combine(root, "main.scs");

        File.WriteAllText(document, text);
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
                    capabilities = new
                    {
                        textDocument = new
                        {
                            diagnostic = new { dynamicRegistration = true },
                            codeLens = new { dynamicRegistration = true }
                        },
                        workspace = new { diagnostics = new { refreshSupport = true } }
                    }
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

            await Send(toServer, new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "textDocument/diagnostic",
                @params = new { textDocument = new { uri = documentUri } }
            });

            var pushed = new List<JObject>();
            while (true)
            {
                var message = await Step("diagnostic Antwort", ReadMessage(fromServer));

                if (message["id"] is not null && message["method"] is not null)
                {
                    await Send(toServer, new { jsonrpc = "2.0", id = message["id"]!.Value<object>(), result = (object?)null });
                    continue;
                }

                if (message["method"]?.Value<string>() == "textDocument/publishDiagnostics" &&
                    string.Equals(message["params"]?["uri"]?.Value<string>(), documentUri, StringComparison.OrdinalIgnoreCase))
                {
                    pushed.Add(message);
                }

                if (message["id"]?.Value<int>() == 2)
                    return (message, pushed);
            }
        }
        finally
        {
            server?.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("mixin V<..T> for interface { }\nfunc main() { }\n", 0)]
    [InlineData("func main() { let x = ", 5000)]
    public async Task Server_AnswersAfterABrokenFile(string text, int parentheses)
    {
        var (response, _) = await Run(text + new string('(', parentheses)).WaitAsync(Timeout);

        Assert.NotEmpty(response["result"]?["items"]?.Children<JObject>() ?? []);
    }
    [Fact]
    public async Task Server_DoesNotPushDiagnosticsWhenClientSupportsPull()
    {
        var (response, pushed) = await Run().WaitAsync(Timeout);

        Assert.Empty(pushed);
        var items = response["result"]?["items"]?.Children<JObject>() ?? [];
        Assert.Contains(items, item => item["code"]?.Value<string>() == "SOC006");
    }

    // Changing a severity through the server command writes the .editorconfig and must refresh the open documents right
    // away, without waiting for the editor's file watcher to report the saved file.
    [Fact]
    public async Task Server_RefreshesDiagnosticsAfterSeverityChange()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"lsp_{Guid.NewGuid():N}")).FullName;
        var document = Path.Combine(root, "main.scs");
        var config = Path.Combine(root, ".editorconfig");

        File.WriteAllText(document, "func Run() {\n    return 1;\n    let x: i32 = 1;\n}\n");
        File.WriteAllText(Path.Combine(root, "Socordia.scsproj"), "<Project Sdk=\"Socordia.Sdk\" />");
        File.WriteAllText(config, "root = true\n[*.scs]\n");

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
                    capabilities = new
                    {
                        textDocument = new
                        {
                            diagnostic = new { dynamicRegistration = true },
                            codeLens = new { dynamicRegistration = true }
                        },
                        workspace = new { diagnostics = new { refreshSupport = true } }
                    }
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

            await Send(toServer, new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "workspace/executeCommand",
                @params = new { command = "socordia.lsp.setSeverity", arguments = new object[] { documentUri, "SOC006", "none" } }
            });

            var refreshed = false;
            while (true)
            {
                var message = await Step("Befehl Antwort", ReadMessage(fromServer));
                var method = message["method"]?.Value<string>();

                if (method == "workspace/applyEdit" && message["id"] is not null)
                {
                    var changes = Assert.IsType<JObject>(message["params"]?["edit"]?["changes"]);
                    foreach (var change in changes.Properties())
                    {
                        foreach (var textEdit in Assert.IsType<JArray>(change.Value).Children<JObject>())
                        {
                            var newText = (string?)textEdit["newText"];
                            Assert.NotNull(newText);
                            File.WriteAllText(new Uri(change.Name).LocalPath, newText!);
                        }
                    }

                    await Send(toServer, new { jsonrpc = "2.0", id = message["id"]!.Value<object>(), result = new { applied = true } });
                    continue;
                }

                if (method == "workspace/diagnostic/refresh" && message["id"] is not null)
                {
                    refreshed = true;
                    await Send(toServer, new { jsonrpc = "2.0", id = message["id"]!.Value<object>(), result = (object?)null });
                    continue;
                }

                if (message["id"] is not null && method is not null)
                {
                    await Send(toServer, new { jsonrpc = "2.0", id = message["id"]!.Value<object>(), result = (object?)null });
                    continue;
                }

                if (message["id"]?.Value<int>() == 2)
                    break;
            }

            Assert.True(refreshed, "Der Server hat kein workspace/diagnostic/refresh gesendet.");
            Assert.Contains("socordia_diagnostic.SOC006.severity = none", File.ReadAllText(config));

            await Send(toServer, new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "textDocument/diagnostic",
                @params = new { textDocument = new { uri = documentUri } }
            });

            while (true)
            {
                var message = await Step("diagnostic Antwort", ReadMessage(fromServer));

                if (message["id"] is not null && message["method"] is not null)
                {
                    await Send(toServer, new { jsonrpc = "2.0", id = message["id"]!.Value<object>(), result = (object?)null });
                    continue;
                }

                if (message["id"]?.Value<int>() != 3)
                    continue;

                var items = message["result"]?["items"]?.Children<JObject>() ?? [];
                Assert.DoesNotContain(items, item => item["code"]?.Value<string>() == "SOC006");
                return;
            }
        }
        finally
        {
            server?.Dispose();
            Directory.Delete(root, recursive: true);
        }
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
