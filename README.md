# VSCode-Extension

Editor support for the Socordia language: the LSP server in `LSP/`, the debug adapter in `DebugAdapter/` and the
VS Code client in `Source/`.

## Reference count above a declaration

The server answers `textDocument/codeLens`, so the editor shows how often a declaration is used. The count
uses symbol resolution rather than spelling and excludes the declaration itself. Clicking it opens the
reference list.

`socordia.referencesCodeLens.enabled` (default `true`) turns it off. The setting is read when the server starts,
so a restart applies a change.

The wording follows the language of the editor: `3 references`, or `3 Verweise` in a German editor.

## Run tests above MSTest classes and methods

The server answers `textDocument/codeLens` with a "Run test" lens above every method carrying `@TestMethod` and a
"Run tests" lens above every class carrying `@TestClass`. Clicking it runs the matching tests through `dotnet test`
with the MSTest adapter (`--filter FullyQualifiedName~<name>`); the result is shown as an editor notification.

`socordia.testsCodeLens.enabled` (default `true`) turns the lens off. The setting is read when the server starts, so
a restart applies a change. The wording follows the language of the editor: `Run test`, or `Test ausführen` in a
German editor.

## First start: install the required tools

The extension activates when VS Code starts and when a `.scs` file is opened. On the first
start it offers to install everything Socordia needs: the .NET SDK 11.0 (only when no SDK of
that channel or newer is installed), the Socordia SDK, the compiler `scc` as a global tool, the project templates and,
on Windows, the `.scs` file association. The notification reports the progress of every step and afterwards what was
installed or why a step failed; a failed step does not stop the following ones, and when the .NET SDK cannot be
installed the steps that need `dotnet` are skipped. Accepting **Install** remembers the answer, so the question stays
away; **Not now** and closing the notification ask again on the next start.

The command **Socordia: Install Required Tools** runs the same setup at any time. What is already installed is skipped,
so the command only fills in what is missing.

## Windows file association

On Windows the extension registers `.scs` for the current user on first activation: the registry entry points to
VS Code (`Code.exe "%1"`) and uses `media/logo.ico` as the Explorer icon, so a `.scs` file opens in the editor and shows
the Socordia icon. The registration runs again when the VS Code path or extension install path changes; the command
**Socordia: Register .scs File Association (Windows)** performs it manually. If another default app was explicitly
chosen for `.scs` in Windows Settings, Windows keeps that choice.

## Install the .NET SDK and compiler

The command **Socordia: Install .NET SDK (11.0)** downloads Microsoft's `dotnet-install` script and installs the latest
supported .NET SDK into the standard user location (`%LocalAppData%\Microsoft\dotnet` on Windows, `~/.dotnet`
elsewhere). The Socordia compiler targets `net11.0`, so this is the newest SDK it runs with. The installation is added
to the extension's `PATH` for the current session; to use `dotnet` in other terminals, add the reported directory to
your `PATH`.

The command **Socordia: Install Compiler as Global Tool** runs `dotnet tool install --global SocordiaC` and installs
the latest compiler on NuGet. Afterwards `scc` is available in every terminal. The .NET SDK must be installed; the
command above installs the supported version.

The command **Socordia: Install Socordia SDK** downloads the latest `Socordia.Sdk` package from nuget.org and installs
it into the `Sdks` folder of the highest installed .NET SDK, next to `Microsoft.NET.Sdk`. Projects can then reference
the SDK without a version: `<Project Sdk="Socordia.Sdk">`. A running MSBuild server is stopped first, and an existing
installation is only replaced after the new content has been staged, so a locked installation stays intact. On Windows
the command asks for administrator rights, because the dotnet installation is usually protected.

## Type hints for variables

A variable written without a type shows the type of its initializer as a hint after its name: `let count = 3;` reads
as `let count: i32 = 3;`. The type comes from the initializer, so where it cannot be inferred - a call to a function
that is not known, for example - there is no hint instead of a wrong one.

`socordia.inlayHints.variableTypes` (default `true`) turns it off; `editor.inlayHints.enabled` turns off all the
hints of the editor, as usual.

## Colors for type and function names

The server answers `textDocument/semanticTokens/full`, so the names the file declares are painted the way the C#
extension paints them: a type reads as a class, a function or a method as a function, a macro as a macro. The color
follows the name to the places that use it, which is what makes `Point::new(3, 4)` and `point.Deconstruct(x, y)`
readable. Comments and string literals are not code, so the same word inside them stays plain.

The colors come from the theme: `class` is the color of a type, `function` the one of a method. A local variable and
a field keep what the editor's own grammar gives them.

Types and members of the referenced libraries take the same colors: `JsonConvert::SerializeObject(...)` paints the
type and its static member, `text.ToUpper()` finds `System.String` behind the receiver, and `text.Length` paints the
property as a value. The free function of an imported module stands in the `Globals` type of that module in the
library, so a call of it is a function too - with `import Lib.*` the modules below `Lib` count as imported as well. A
name the library does not declare keeps the color of the grammar, so a typo does not turn green.

## Code snippets

Completion returns snippets with `InsertTextFormat.Snippet` at the positions where declarations, statements or members
fit: the top level offers declarations such as `class`, `interface`, `implement`, `func` and `main`, a body offers
`if`, `for`, `while` and `let`, and a type body offers members such as `prop`, `constructor`, `override` and `abstract`.
The snippets use LSP placeholders (`$1`, `${1:name}`, `$0`) and are supplied by the language server, so every client
gets them, not only VS Code.

## Completion in documentation comments

Inside a `///` documentation line the server completes the XML tags after `<` and `</`, the attributes inside a tag,
and the values of `name`, `cref` and `langword`. The values come from the declaration the comment belongs to (its
parameters, type parameters and name), so `<param name="...">` offers the parameter names of the function below.

## Rename across projects and Go to Base

Rename and Find References follow the resolved declaration across files, including in projects that reference
its project. An unrelated declaration with the same name is left alone. Type hierarchy and **Go to Base** follow
base classes, implemented interfaces and mixins.

The language server resolves assemblies and analyzers in the requesting document's project context. It uses the
NuGet restore assets when available and refreshes its index as source files, project files and workspace folders
change. Other projects' cached CLR types do not become visible merely because their files were opened first.
Import links use the declared module, not the filename. Renaming a source file does not rewrite imports, because
that operation does not rename a Socordia module.

## Organize imports and live diagnostics

**Socordia: Sort Imports** runs the same `source.organizeImports` action as VS Code's **Organize Imports**.
To run it on save, set `"editor.codeActionsOnSave": { "source.organizeImports": "explicit" }` in the `[scs]`
settings.

When you edit a document, the server updates its syntax tree immediately and runs diagnostic analyzers after a short
pause. A newer edit supersedes the previous diagnostic run. To log analysis durations to the server's standard error,
start it with `SOCORDIA_LSP_DIAGNOSTIC_TIMINGS=1` in its environment.

## Building and releasing

The extension requires VS Code 1.91.0 or newer. `npm run test:extension-host` exercises the packaged VSIX in the
minimum VS Code version, including activation, hover and sorting imports.

The language server is shipped as a self-contained .NET executable for every supported platform. The extension
starts that executable directly through `context.extensionPath/server/<rid>/LSP-Server[.exe]` and does not require a
separately installed .NET runtime on the user's machine.

### Supported platforms

| VS Code target | .NET runtime identifier | Server binary |
| --- | --- | --- |
| `win32-x64` | `win-x64` | `LSP-Server.exe` |
| `win32-arm64` | `win-arm64` | `LSP-Server.exe` |
| `linux-x64` | `linux-x64` | `LSP-Server` |
| `linux-arm64` | `linux-arm64` | `LSP-Server` |
| `darwin-x64` | `osx-x64` | `LSP-Server` |
| `darwin-arm64` | `osx-arm64` | `LSP-Server` |

### Prerequisites for local builds

- .NET SDK 11.0.x (only needed on the build machine, not on machines running the extension).
- Node.js 20+ with npm. `@vscode/vsce` is fetched with `npx`, and extension tests use the built-in `node:test` runner.
- The compiler repository checked out as a sibling named `Socordia`, because `LSP/LSP-Server.csproj` references its
  `Socordia.CodeAnalysis`, `Socordia.Runtime`, `Socordia.Analyzers.Api` and `Socordia.Analyzers.BuiltIn` projects.

### Build, test and publish commands

Run the server commands from the repository root and the extension commands from `Source/`:

```powershell
dotnet test LSP.Tests/LSP.Tests.csproj --configuration Release

node scripts/publish-server.mjs                 # publish all six RIDs into Source/server/<rid>
node scripts/publish-server.mjs win-x64         # publish only one RID

cd Source
npm install
npm run test:unit                               # platform/architecture selection and chmod tests
npm run package:vsix                            # one VSIX per target: socordia-<version>-<target>.vsix
npm run test:packaging                          # packages/verifies every server/<rid> that has been built
npm run test:vsix                               # starts the current platform's VSIX and checks the LSP handshake
```

`test:vsix` can be pointed at a specific packaged VSIX with `SOCORDIA_VSIX` and `SOCORDIA_TARGET` (a VS Code target
or runtime identifier). Verify a single package from the repository root with:

```powershell
node scripts/verify-vsix.mjs Source/socordia-<version>-<win32-x64>.vsix --target win32-x64
```

### Self-contained publishing and packaging

`scripts/publish-server.mjs` runs `dotnet publish LSP/LSP-Server.csproj --configuration Release --runtime <rid>
--self-contained true --output Source/server/<rid>` (with `PublishSingleFile=false` and `PublishTrimmed=false`) and
checks that the executable, `LSP-Server.dll` and the core runtime (`coreclr.dll`, `libcoreclr.so` or
`libcoreclr.dylib`) exist. `Source/server/` is generated and ignored by git.

`scripts/package-extension.mjs` creates a target-specific ignore file from `Source/.vscodeignore` so a VSIX contains
only `server/<rid>` for its target, excludes other targets, legacy `Source/bin`, debug symbols, tests and local build
artifacts, and packages with `@vscode/vsce package --target <target>`. On Linux and macOS the apphost must be
executable (`chmod 755`); the extension enforces this at startup, and the packaging script also patches the
executable mode in the VSIX central directory when cross-packaging on Windows.

Single-file publishing and trimming stay disabled: the server loads referenced project libraries and analyzers by
path and inspects metadata/reflection at runtime. Invariant globalization is enabled because the server selects its
UI wording from the LSP locale itself and does not need ICU; this avoids requiring a system ICU package on Linux.
The self-contained runtime still maps native OS libraries for runtime features such as cryptography/network
libraries where those are used. Cross-architecture binaries are verified as packages, but startup must be verified on
a matching host or CI runner. The optional debug adapter under `Source/debugAdapter` is still launched with `dotnet`
as before; only the language server is self-contained.

The release workflow computes the version with GitVersion, runs the tests, publishes all six RIDs in a matrix on the
corresponding host OS family, packages and verifies every target VSIX, uploads the VSIX artifacts and publishes all
six platform-specific packages with Marketplace Trusted Publishing. Release commits contain `Source/package.json`
and `Source/CHANGELOG.md`; `Source/bin` and the generated VSIX files are no longer committed.
