# VSCode-Extension

Editor support for the Socordia language: the LSP server in `LSP/`, the debug adapter in `DebugAdapter/` and the
VS Code client in `Source/`.

## Features at a glance

The extension has four parts: a language server (LSP) for editing `.scs` files, a debug adapter for running and
debugging programs, a VS Code client with views and commands, and the syntax support for the three file types. The
sections below list what each part offers. The chapters after this list describe the most important features in more
detail.

### Languages and syntax

| Language | File | Support |
| --- | --- | --- |
| Socordia | `.scs` | Syntax highlighting, snippets, language configuration, and the language server features listed below |
| Socordia IL | `.il` | Syntax highlighting of the IL that **Decompile** produces: directives, types, modifiers and all opcodes |
| Socordia Project | `.scsproj` | Syntax highlighting of the project file |

- **Snippets** for declarations and statements: `class`, `struct`, `singleton`, `interface`, `func`, `fnstatic`,
  `ctor`, `pctor`, `dtor`, `prop`, `main`, `macro`, `macroq`, `if`, `while`, `for`, `switch`, `match`, `cw`.
- **Language configuration** for `.scs`: comment toggling, bracket matching, auto-closing pairs, surrounding pairs,
  `// {` / `// }` folding markers and indentation rules.
- **Keybinding** `Ctrl+Alt+I` runs **Socordia: Sort Imports** in `.scs` files.
- The `.scs` language is active for `.scs` files, and the extension starts when the first `.scs` file is opened or
  when VS Code has finished starting.

### Windows and views

- **Socordia activity bar**: the Socordia icon in the activity bar opens the **Project Outline** view.
- **Project Outline**: the solution (or the single project, see below) with its solution folders, projects, files,
  folders and references grouped as **Packages** and **Projects**. Each project shows whether it is **built**, **outdated**
  (a source changed since the last build) or **not built**. Drag a `.scs` file onto a folder or project to move it.
  - Title actions: **Run All Tests**, **New Project in Solution**, **Open Solution or Project**, **Manage NuGet
    Packages**, **Add Existing Project to Solution** and **Refresh**.
  - Project menu: **New Socordia File**, **New Folder**, **Build Project**, **Run Tests of This Project**, **Open
    Project File**, **Manage NuGet Packages**, **Reveal in File Explorer**, **Remove from Solution**.
  - Folder menu: **New Folder**, **Reveal in File Explorer**.
  - File menu: **Rename**, **Delete**, **Reveal in File Explorer**.
  - Packages menu: **Add NuGet Package**. Projects menu: **Add Project Reference**.
  - The outline hides `bin`, `obj`, `node_modules`, hidden entries and project files from the list of files, because the
    project node already stands for its project file. The extension hides `*.*proj` files in the Explorer by default
    (`files.exclude`), for the same reason.
- **NuGet explorer**: a panel per project (**NuGet: <project>**) with a **Browse** tab to search NuGet, including
  prerelease packages, and an **Installed** tab that lists the packages the project references with an update badge
  when a newer stable version exists. Each package can be installed in a chosen version or removed. Changes run
  `dotnet add package` and `dotnet remove package`.
- **Output channel** **Socordia Language Server**: the server log and the output of every build.
- **Status bar, left**: **Socordia: build outdated** appears when the project of the active `.scs` file changed since
  its last build. Clicking it builds the project.
- **Status bar, right**: the state of the language server (starting, running, stopped). Clicking it restarts the server.
- **Read-only documents** that open beside the editor: the declarations of referenced types, the source of referenced
  mixins, the IL of a document or of one type or method, the IR of a file and the code a type's mixins generated.

### Language server features

A file that can not be parsed does not stop the server. Each file has a time budget of 2 seconds, deeply nested code
is reported as a diagnostic, and the server process is limited to 2 GB of heap. A parse that still runs after 30
seconds ends the process; the restarted server skips that file until its text changes. A macro or mixin source of a
referenced library that the server can not read is skipped and written to the output channel. The server warns when a
project uses a newer `Socordia.Sdk` than it was built for.

The server answers the following LSP requests. Features marked with a switch can be turned off in the settings.

**Editing**

- Completion (`textDocument/completion`) for keywords, declarations, members, imports and snippets; XML documentation
  tags, attributes and the values of `name`, `cref` and `langword` inside `///` lines.
- Signature help (`textDocument/signatureHelp`) for functions, overloads, member calls and mixin arguments.
- Hover (`textDocument/hover`) with the declaration, the XML summary of library types, and the overloads of a call.
- Linked editing (`textDocument/linkedEditingRange`) of XML documentation tags and their closing tags.
- Formatting (`textDocument/formatting`) with the Socordia formatter, which the compiler `scc format` shares.
- Range formatting (`textDocument/rangeFormatting`), switch `socordia.features.rangeFormatting` (default `true`).
- On-type formatting (`textDocument/onTypeFormatting`), switch `socordia.features.onTypeFormatting` (default `false`).
- Format on save (`textDocument/willSaveWaitUntil`), switch `socordia.features.formatOnSave` (default `false`).
- Selection range (`textDocument/selectionRange`) that grows from a word to the enclosing blocks, switch
  `socordia.features.selectionRange`.
- Folding (`textDocument/foldingRange`) of every multi-line block.
- Rename (`textDocument/rename`, `textDocument/prepareRename`) across files and projects that reference the declaration.

**Navigation**

- Go to definition (`textDocument/definition`), declaration (`textDocument/declaration`), type definition
  (`textDocument/typeDefinition`, switch `socordia.features.typeDefinition`) and implementation
  (`textDocument/implementation`), which lists the `includes` and `implement` blocks of a mixin.
- Find references (`textDocument/references`) and document highlight (`textDocument/documentHighlight`, switch
  `socordia.features.documentHighlight`).
- Document symbols (`textDocument/documentSymbol`) and workspace symbols (`workspace/symbol`).
- Call hierarchy (`textDocument/prepareCallHierarchy`) with incoming and outgoing calls.
- Type hierarchy (`textDocument/prepareTypeHierarchy`) with supertypes (the types a type includes) and subtypes.
- Document links (`textDocument/documentLink`, switch `socordia.features.documentLinks`) that make the module of an
  import clickable.

**Code lenses and hints**

- Code lenses (`textDocument/codeLens`) above declarations: the reference count (`socordia.referencesCodeLens.enabled`),
  **Run test** and **Run tests** above MSTest classes and methods (`socordia.testsCodeLens.enabled`), **Show generated
  code** above types that include mixins, **Show expanded type** above types (including mixins applied in other project
  files; both controlled by `socordia.generatedCodeLens.enabled`), **Decompile type** and **Decompile
    function**, the implementation count of mixins and types, and **▶ Run** and **Debug** above `main`.
- Inlay hints (`textDocument/inlayHint`) for the type of a variable written without one (`socordia.inlayHints.variableTypes`).
- Inline values (`textDocument/inlineValue`) for the variables of the visible range while the debugger runs.
- Semantic tokens (`textDocument/semanticTokens/full`) that paint types, functions, methods and macros, including the
  members of referenced libraries.

**Diagnostics and code actions**

- Diagnostics are published while you type (`textDocument/publishDiagnostics`) and can also be pulled by the editor
  (`textDocument/diagnostic`). Analyzers report findings with rule codes such as `SOC046`.
- Code actions (`textDocument/codeAction`) for the findings: quick fixes such as adding a missing import, removing an
  unused import, removing an unused local or parameter, implementing an interface, base class or block members, adding
  a doc comment, naming prefixes and type names, unreachable code, trailing whitespace and extra blank lines. Each finding
  can also set its severity in `.editorconfig`, or raise the `SocordiaLangVersion` of the project.
- Refactorings (`source.*` and `refactor` kinds): **Sort imports** (`source.organizeImports`), **Put chained calls on
  separate lines** and **Convert call chain to pipeline**.

**Commands and files**

- Server commands (`workspace/executeCommand`): `socordia.lsp.sortImports`, `socordia.lsp.runTest`,
  `socordia.lsp.runAllTests`, `socordia.lsp.runProgram`, `socordia.lsp.setSeverity` and
  `socordia.lsp.setLanguageVersion`. Sorting the imports is switched by `socordia.features.executeCommands`.
- Workspace folder changes (`workspace/didChangeWorkspaceFolders`) and changed files, including `.editorconfig`
  (`workspace/didChangeWatchedFiles`), keep the source index and the analyzer options current.
- Renaming a file (`workspace/willRenameFiles`) does not change imports, because module names come from the `module`
  declarations and not from the file name.
- Text synchronization (`textDocument/didOpen`, `didChange`, `didSave`, `didClose`) with full document sync.

**Socordia requests**

The client uses these custom requests to fill the views and the virtual documents. They are not standard LSP.

| Request | Used for |
| --- | --- |
| `socordia/solutionTree` | The Project Outline: solution, folders, projects and references |
| `socordia/ilSource` | The IL of a document, the build state of a project, and the build check |
| `socordia/metadataSource` | Declarations of a referenced type and the source of a referenced mixin |
| `socordia/generatedSource` | The code a type's mixins generated |
| `socordia/packageReferences` | The packages of a project in the NuGet explorer |
| `socordia/listTemplates` | The project templates offered by the outline |
| `socordia/addProject` | Adding a new project to a solution |

### Build, run and test

- **Run** and **Debug** above `main` start the program of the project. **Socordia: Run File Without Project** compiles and
  runs a single `.scs` file without a project.
- **Run tests** above a test class or method, **Socordia: Run All Tests** and **Run Tests of This Project** run
  `dotnet test` with the MSTest adapter. The result of the last run is shown on the lens.
- **Socordia: Build Project** builds the project of the active file with `dotnet build`. The build output goes to the
  output channel.
- **Socordia: Show IR of Current File** and **Socordia: Decompile Current File** open the IR and the IL of the file.
  A project that has never been built is compiled first after asking; a project with changes is rebuilt.
- **Socordia: New Project** creates a library, a test or a console project from the Socordia templates.
- **Socordia: Update SDK Version** sets the `Socordia.Sdk` version of every `.scsproj` in the workspace to the latest
  version on NuGet.

### Debugging

- The debug type `socordia` (**Socordia Debug**) runs the program through the debug adapter in `Source/debugAdapter`,
  which uses netcoredbg. The extension offers to install netcoredbg the first time a debug session starts.
- A breakpoint can be set in every `.scs` file.
- The **Debug** lens above `main` starts a session for the program of the document. A launch configuration for a
  project (`type: socordia`) can be written into `.vscode/launch.json` with a build task as pre-launch step.

### Tasks

- The task type `socordia` takes the `.scs` file or `.scsproj` to build with `scc`.
- The problem matcher `socordia` reports the `Error:` and `Warning:` lines of `scc` as problems with their file, line
  and column.

### Tools and setup

- **Socordia: Install Required Tools** checks and installs the .NET SDK, the Socordia SDK, the compiler `scc`, the
  project templates and the `.scs` file association. The steps that are already installed are skipped. The extension
  offers this on first start.
- **Socordia: Install .NET SDK (11.0)**, **Socordia: Install Compiler as Global Tool** and **Socordia: Install Socordia
  SDK** install one tool each. See [Install the .NET SDK and compiler](#install-the-net-sdk-and-compiler).
- **Socordia: Register .scs File Association (Windows)** opens `.scs` files in VS Code.
- **Socordia: Restart Language Server** restarts the server, for example after a change of the project setup.
- **Socordia: Refresh Project Outline** reloads the Project Outline.

### Settings

| Setting | Default | Effect |
| --- | --- | --- |
| `socordia.referencesCodeLens.enabled` | `true` | Reference count above every declaration |
| `socordia.testsCodeLens.enabled` | `true` | Run lens above MSTest classes and methods |
| `socordia.generatedCodeLens.enabled` | `true` | Show generated code and expanded type lenses |
| `socordia.inlayHints.variableTypes` | `true` | Type hints of variables written without a type |
| `socordia.features.documentHighlight` | `true` | Highlight of the symbol under the cursor |
| `socordia.features.selectionRange` | `true` | Expand selection to enclosing blocks |
| `socordia.features.rangeFormatting` | `true` | Format the selected lines |
| `socordia.features.formatOnSave` | `false` | Format a document before it is saved |
| `socordia.features.typeDefinition` | `true` | Go to the declaration of a variable's type |
| `socordia.features.onTypeFormatting` | `false` | Re-indent after `}` or `;` |
| `socordia.features.documentLinks` | `true` | Clickable imports |
| `socordia.features.executeCommands` | `true` | Server commands such as sorting imports |

The lens and feature settings are read when the server starts, so a change restarts the server.

## Project Outline: solution or single project

The Project Outline shows the solution of the workspace. When the folder has no solution, it shows the single project
instead. Use **Socordia: Open Solution or Project** (the folder icon in the view title) to open a `.sln` or `.slnx`
file, or a project file such as `.scsproj` or `.csproj`. The folder of the chosen file is opened as the workspace.

With a single project the outline lists the project, its files and folders and its references. Commands that act on a
solution, such as **New Project in Solution**, **Add Existing Project to Solution** and **Remove from Solution**, report
that no solution was found, because a project on its own has no solution to add to. Use **New Socordia File**, **Add NuGet
Package** and **Add Project Reference** on the project instead.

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
