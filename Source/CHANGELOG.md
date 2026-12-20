# Change Log

Notable changes to the Socordia extension. Every release ships the language
server that was current when it was packaged, so the entries also say what that
build understands in the editor.

## 1.1.28 – 2026-12-20

Language server rebuilt from the compiler at `628d7572`.

### Fixed
- Changing a diagnostic's severity through the quick fix refreshes open documents immediately instead of waiting for the editor's file watcher.
- The language server sends `workspace/diagnostic/refresh` as a request, as VS Code expects, so diagnostics are re-pulled after `.editorconfig` changes.

## 1.1.27 – 2026-12-20

Language server rebuilt from the compiler at `628d7572`.

### Changed
- Each diagnostic now configures its `.editorconfig` severity through one quick fix that opens a QuickPick instead of three separate severity entries per rule.

## 1.1.26 – 2026-12-20

Language server rebuilt from the compiler at `628d7572`.

### Fixed
- Diagnostics in the editor are shown only once. The server pushed diagnostics and also served them through pull requests, so VS Code displayed both collections.
- Async iterators no longer get the SOC024 warning for not awaiting when they only use `yield return`.

## 1.1.25 – 2026-12-20

Language server rebuilt from the compiler at `438ee6ce`.

### Added
- `yield` is offered in completion, highlighted in the grammar and painted as a keyword by semantic tokens. Hover explains `yield return` and `yield break`, and the language server understands `yield` iterators including inside `try`/`catch`/`finally` and `defer`.
- Completion after a namespace dot offers the sub-namespaces and public types of that namespace. A namespace is checked before a value of the same name.
- The language server understands async loops.
- Unreachable code is grayed out with the `unnecessary` diagnostic tag.

### Fixed
- The break-chained-calls code fix keeps the dot and uses the document's line ending instead of always inserting `\n`.

## 1.1.24 – 2026-12-18

Language server rebuilt from the compiler at `eca64d56`.

### Added
- Completion offers properties on instances, through `self.` inside a type, and static properties (including members of a static class). Static properties appear as properties with their type as detail.
- Syntax highlighting for `.scsproj` project files: MSBuild tags, attributes, strings, comments, CDATA, entities and `$(...)`/`@(...)`/`%(...)` expressions.
- Command **Socordia: Update SDK Version** reads the latest `Socordia.Sdk` version from NuGet and writes it into the `Project Sdk` attribute of every `.scsproj` file in the workspace.
- Quick fix for SOC035: inside an async function, a call to an overload with a `CancellationToken` is marked and the fix forwards the cancellation token parameter.
- Formatter puts `where` clauses of a declaration on indented lines of their own.
- Generic mixins support `where` constraints, and mixin `$code`/`$rule` and parameter-list `$fields` loops are built from the syntax graph.

## 1.1.23 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Added
- When a project has not been compiled yet, decompiling asks whether to compile it now. Accepting runs `dotnet build` on the project and then continues; declining or a failed build stops the decompile.

### Fixed
- The decompile lens of a free function looked up `Globals` without its namespace and could find the `Globals` of another namespace, which gave an empty result. The lens now passes the namespace too.

## 1.1.22 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Changed
- Syntax highlighting for the decompiled IL covers method names after `::`, qualified type names after an assembly reference, escape sequences in strings, `::` and more opcodes.

## 1.1.21 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Added
- Quick fix for SOC013 (type name does not match the file): **Rename file to 'Collection'** renames the file to the name of its type. The file is renamed on disk, its text is unchanged.

## 1.1.20 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Added
- Syntax highlighting for the decompiled IL: comments, strings, directives, labels, modifiers, types, opcodes, numbers and type references. The IL document of a decompile command or lens is opened in the `socordia-il` language.

### Fixed
- Members of a mixin, including its `implement SELF` functions, no longer get a decompile lens. The mixin itself keeps its lens.

## 1.1.19 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Added
- The decompile lens also appears on type tag declarations. It decompiles the `Evaluate` method that holds the tag's condition, from the type the compiler emits for the tag (`Tag` plus the name in PascalCase).

## 1.1.18 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Added
- The decompile lens also appears on properties (the getter's IL) and on mixins.

### Fixed
- The decompile lens showed an empty document. The query was decoded twice, which mangled the document path and the type name, so the server found nothing and returned an empty result. The query is now read once, and a type that is not in the assembly gives a message instead of an empty document.

## 1.1.17 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Changed
- Rebuild of 1.1.16 with the version number raised. No functional change.

## 1.1.16 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Added
- The decompile lenses also appear on enums, unions, units, delegates, structs and interfaces. A free function gets a **Decompile method** lens; it is decompiled from the `Globals` type of its namespace.

### Fixed
- The decompile lens of a type showed an empty document. The server only matched the full namespaced name, while the lens passes the source name. A source name now finds the type.

## 1.1.15 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Added
- A **Decompile type** lens above each class and a **Decompile method** lens above each of its methods. Each opens the IL of only that type or method beside the editor, read-only. The method lens matches the name the source gives; compiler-added accessors such as `get_Item` are not included.

## 1.1.14 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Added
- **Socordia: Decompile Current File** opens the IL of the built assembly of the active `.scs` file in a read-only document beside the editor. The assembly is the one the build writes to `bin`, the same one the launch configuration starts.

### Fixed
- Commands that change or act on text, and completion, do nothing in a declaration document. Rename, formatting, code actions, code lenses and completion are switched off for it.

## 1.1.13 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Fixed
- Goto definition on a type inside a declaration document, such as `IDictionary`, did nothing. The declaration document is now parsed when it opens and kept for goto definition only. Searches over the open documents do not see it.

## 1.1.12 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Fixed
- Goto definition on a framework type such as `ICollection<T>` opened an empty document. The editor sends the document's query with `=` encoded as `%3D`, and the server only accepted a literal `=`, so it returned no text. The server now reads the encoded query too. This is the actual cause; the change in 1.1.10 did not fix it.

## 1.1.10 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Fixed
- Goto definition on a framework type such as `ICollection<T>` took very long or kept loading. The editor opened the read-only declaration document, and the server read its fake path as a folder: the root of the drive. It then scanned the whole drive for `.scs` files. Opening a declaration document no longer reads a folder.

## 1.1.9 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Fixed
- Goto definition on a framework type such as `ICollection<T>` showed "no definition found". The search now also covers the reference assemblies of the installed .NET runtime, and it reads them without loading them into the server.

## 1.1.8 – 2026-12-18

Language server rebuilt from the compiler at `42de386`.

### Added
- Goto definition on a type that only a referenced assembly declares opens a read-only virtual document. It shows the module, fields, properties, constructors and methods as Socordia declarations. Method bodies decompiled from the assembly are translated where the statement is in the supported subset; any other statement is kept as a C# comment.

## 1.1.6 – 2026-12-17

Language server rebuilt from the compiler at `1749b456`.

### Fixed
- Typing into the debug console did nothing and ended with `error: 0x80131302`. netcoredbg gives the program no standard input, so `Console.ReadLine` never returned. The debug adapter now starts the program itself, attaches the debugger and passes what you type into the debug console to the program while it runs. While the program is stopped at a breakpoint, the console still evaluates expressions.
- Starting a debug session opened an extra tab with "The source 'program.scs' could not be loaded". The debugger reports the source path relative to the project, which the editor cannot open. The debug adapter now turns it into the absolute path of the file in the launch folder.

## 1.1.5 – 2026-12-17

Language server rebuilt from the compiler at `1749b456`.

### Fixed
- The type hint of `let input = System.Console::ReadLine();` showed `System.Console`, the type left of `::`. It now shows the return type of the library function, `string`. A call whose overloads return different types shows no hint.

## 1.1.4 – 2026-12-17

Language server rebuilt from the compiler at `1749b456`.

### Fixed
- Breakpoints in a Socordia project were never hit. The build records the source path relative to the project, but the editor sends absolute paths. The debug adapter now maps breakpoint paths in the launch folder to the name in the PDB.

## 1.1.3 – 2026-12-17

Language server rebuilt from the compiler at `1749b456`.

### Fixed
- Debugging started a mock runtime instead of the application. The packaged debug adapter was a build from before netcoredbg, so it is now rebuilt from the current adapter (netcoredbg behind the DAP proxy, launch preparation).

## 1.1.2 – 2026-12-17

Language server rebuilt from the compiler at `1749b456`.

### Fixed
- Breakpoints could not be set in `.scs` files. The extension now declares `scs` as a breakpoint language, so the editor accepts breakpoints in the gutter for Socordia sources.

## 1.1.1 – 2026-12-17

Language server rebuilt from the compiler at `1749b456`.

### Fixed
- **New Project** created C# projects. The command now passes `--language Socordia`, so `library`, `mstest` and `console` produce Socordia projects.

## 1.1.0 – 2026-12-17

Language server rebuilt from the compiler at `1749b456`.

### Changed
- Version bump to 1.1.0 with no change to the language server or the feature set; the 1.0.99 build is the same code.

## 1.0.99 – 2026-12-17

Language server rebuilt from the compiler at `1749b456`.

### Added
- Command **Socordia: New Project** creates a library, test or app project. The user picks the type, enters a name and chooses a folder; the project is created from the Socordia.Templates package (library, mstest or console).

## 1.0.98 – 2026-12-17

Language server rebuilt from the compiler at `1749b456`.

### Added
- Debug adapter unit tests (`DebugAdapter.Tests`) for launch preparation and netcoredbg lookup. The adapter forwards to netcoredbg and reads the PDB, so breakpoints and locals work in a Debug session.
## 1.0.97 – 2026-12-16

Language server rebuilt from the compiler at `f3027015`.

### Added
- Self-contained language server bundles for `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64` and `osx-arm64`, packaged as platform-specific VSIX files so no system-wide .NET runtime is required.

## 1.0.96 – 2026-12-15

Language server rebuilt from the compiler at `3b966d2a`.

## 1.0.95 – 2026-12-14

Language server rebuilt from the compiler at `54ad35dc`.

### Added
- Diagnostics SOC008 to SOC018: parentheses around mixed operators, unused parameter (prefix with `_`), empty `if` body, shadowed local, magic number, module name mismatch, unused function, unsorted imports, extra blank lines and trailing whitespace, each with a quick fix where it applies. Every rule has its own file and can be set per file through `.editorconfig`.
- Naming rule SOC019: `socordia_naming.<kind>.prefix`, `.suffix` and `.casing` set the prefix, suffix and casing (pascal, camel, snake, upper_snake) of classes, structs, unions, interfaces, enums, functions, properties, fields and variables. Its quick fix renames the declaration and every use of the name in the open documents and in project files.
- A quick fix that sets a diagnostic's severity in the nearest `.editorconfig` (none, warning or error).
- More editor features: document highlights, selection ranges, range formatting, format on save, type definition, implementation, declaration, call hierarchy, type hierarchy, pull diagnostics, document links, inline values, a file rename that rewrites imports, and workspace folder changes. Each feature can be switched in the extension settings.
- Formatter options through `.editorconfig`: brace placement, spaces around operators, spacing after commas and inside parentheses, blank lines between declarations, single-line blocks, case label indentation, line wrapping, assignment alignment and sorting imports. Formatting is skipped when it would change the code.
- Analyzers from the project: `<SocordiaAnalyzer>` items and NuGet packages under `analyzers/socordia` are loaded like Roslyn analyzers, with a shared contract in `Socordia.Analyzers.Api`.

### Changed
- Built-in diagnostics now live in `Socordia.Analyzers.BuiltIn` and run in the compiler as well, with the `.editorconfig` severity of each file; a rule set to none stays silent in the build too.

### Fixed
- Signature help shows the XML doc comment of the function or method instead of repeating the signature; `paramref`, `see` and `param` elements are rendered as text.
- Rename of a top-level name changes every use in open documents and in project files that are not open.
## 1.0.94 – 2026-12-14

Language server rebuilt from the compiler at `8af30114`.

### Changed
- The missing documentation comment (SOC007) also covers a `unit_group`: a group without a `/// <summary>` is reported, under the name of the group. A single `unit cm of f64;` still needs no sentence.

### Added
- The build understands the unit syntax the compiler gained: a `unit_group ... prefixed` makes `kW`, `cm` and `mg` units without a declaration, a multiplication of two units composes their type (`m * m` is `m²`, `m * s` is `m*s`), a group name is a type in every module that imports it (`let m: mass`), and the library ships `px` without a rule to a length. Nothing has to be configured in the editor; these read like any other unit.
## 1.0.93 – 2026-12-14

Language server rebuilt from the compiler at `0917f282`.

### Fixed
- Two mixins of one `includes` clause could be painted differently: `class Pipe includes Shout, Summary` showed `Shout` as a function, because the mixin contributes a member of its own name and the expansion declares that member in the file. The name in the clause is painted from its own position now, so it always reads as a type, while a call of the member stays a function.
- The server read the `.scs` copies a build wrote into `bin` and `obj`, so every declaration of those folders was known twice. The folder scan skips them now, as it already did when looking for project files.

## 1.0.92 – 2026-12-14

Language server rebuilt from the compiler at `0917f282`.

### Fixed
- An incomplete file froze the server: the parser kept reading past the end of the document, so a `type Shape = ` while typing, an open brace or an unfinished generic type never ended the parse and the process grew until the editor was unusable. The parse now stops at the last token, and a broken discriminated union, generic type, initializer list, `rules` block or class body recovers instead of looping.
- Clicking the reference count above a declaration failed with `argument does not match one of these constraints`: the server sent the plain editor command, which only accepts the editor's own types. It sends `socordia.showReferences` now and the extension builds the arguments.
- Mixed `+` and `*` in one expression was reported as an error; it is a warning now. The severity of a message is passed on as it is, so an info or a hint no longer turns into an error.
- The formatter put no space before the brace of a declaration; `class Point{` is now `class Point {`.

### Added
- The missing documentation comment (SOC007) also covers type declarations: a class, struct, interface, enum, union, mixin or bit field without `/// <summary>` is reported, under the keyword that declares it. A constructor, destructor and finalizer stay quiet, because what they do belongs to the comment of the type.

## 1.0.91 – 2026-12-14

Language server rebuilt from the compiler at `fc1bd53a`.

### Fixed
- `Macro 'x' is declared more than once.` appeared in almost every open file: the message had no position at all and was drawn at the top of whichever document was published. It now carries the position of the declaration it is about, and a document only shows the messages of its own text.
- A mixin name is a type also in the editor: it reads as `class` at its declaration and in an `includes` clause, including the mixins of `Socordia.Base`.
- A type named by a qualified path keeps its class color at a static call, `System.IO.BinaryReader::new(stream)`.

## 1.0.90 – 2026-12-14

Language server rebuilt from the compiler at `4dccfce7`.

### Changed
- The mixins of `Socordia.Base` render `$fields` on its own line, which is what the template carries; the parser reads the same code as before.
## 1.0.89 – 2026-12-14

### Fixed
- `mixin`, `includes` and `requires` are keywords of the grammar, so they no longer read as names.
- `$rule`, `$code`, `$fields`, `$field`, `$fieldType`, `$elementType`, `$value` and `$<parameter>` stand out as placeholders.
- A type named by a qualified path keeps its class color: `System.IO.BinaryReader::new(stream)`.
- The name in an `includes` clause is a class also when the mixin comes from a referenced library.
## 1.0.88 – 2026-12-14

Language server rebuilt from the compiler at `4dccfce7`.

### Changed
- A mixin declaration compiles to a type that carries its own template: `Describe()` returns the kinds, parameters, requirements, annotations, members and rules as an object graph of fragments (`SELF`, `$field`, `$fields`, `$code`, `$value`). The declaration's source no longer travels in `MacroLibAttribute`, which is left to the macros.
- A mixin of a referenced library is applied from that template, so the editor and the build expand it from the assembly, without its source.

### Added
- Hovering a mixin name shows the whole definition as a highlighted code block: as written for a mixin of the open document, rendered from the template for one of a library.
## 1.0.87 – 2026-12-13

### Fixed
- A mixin of a referenced library is known to the editor. Only the macros of a library were read from its assembly, so every type that included `Equality`, `Packable`, `DebugPrint` and the other standard mixins was reported as `Mixin 'DebugPrint' is not known.` while the compiler accepted it.
- Hovering a member that a mixin generated now shows its signature and `From mixin 'DebugPrint'`, also when the mixin lives in a library. Go to definition still needs the mixin's source in a file, which a library does not have.

## 1.0.86 – 2026-12-13

Language server rebuilt from the compiler at `327796e1`.

### Added
- Numbers widen implicitly: `let x: i64 = 3;` and passing an `i32` where an `i64` is expected are understood.
- Values box into `obj`, and `as` unpacks an object or assigns it to an interface.
- `$`-placeholders are accepted in name and type positions, and a field declared in `implement SELF` belongs to the target type.
- The standard mixins `Serialize`, `Deserialize` and `DebugPrint`.

### Fixed
- Struct fields and properties can be assigned (`point.X = 5;`).
- A duplicate local declaration, a field whose type is declared later in the file, and a qualified `implement Shop.Point` target are reported or resolved instead of silently misbehaving.

### Build
- The version calculation failed silently on `feature/*` branches because `GitVersion.yml` overrode the branch defaults only partially. The server was stamped `1.0.0`; it is versioned again.

## 1.0.85 – 2026-12-13

### Fixed
- `u64` is highlighted. The grammar listed `u8`, `u16` and `u32` but not `u64`, and `i32` appeared twice.

The language server stayed at the 1.0.84 build in this release.

## 1.0.84 – 2026-12-13

Language server rebuilt from the compiler at `6e282311`.

### Added
- `for` over a range, ascending and descending. A descending range counts backwards.

## 1.0.83 – 2026-12-13

Language server rebuilt from the compiler at `0bbb0711`.

### Added
- The field code of a mixin is moved into the mixin itself, so `implement SELF` keeps its fields.
- Arrays are packed, and an array can be created from a runtime length.

## 1.0.82 – 2026-12-13

Language server rebuilt from the compiler at `bf690bca`.

### Added
- A field of a packable type packs itself with its own `Pack` and `Unpack`, so packing nests.

## 1.0.81 – 2026-12-13

Language server rebuilt from the compiler at `8c4ff7a9`.

### Added
- The `Packable` mixin and what it needs from the compiler.
- A struct is a real value type, and calls are attached where they are used.
- The `Disposable` mixin, a parameterless struct constructor, and `default` taking the type of the place it is stored in.
- Members of BCL types resolve, and text concatenates with `+`.
- `Socordia.Base.Mixins` is imported by default.

### Fixed
- Each branch of an `if` gets its own block.
- The members of an interface are emitted and mapped to the class.

## 1.0.80 – 2026-12-13

Language server rebuilt from the compiler at `42e0c605`.

### Added
- Operators are ordered by precedence, and conditions combine with `&&` and `||`.
- Properties, auto properties and expression bodies.
- Standard mixins: `Equality`, `Hashing`, `Comparable`, `Copy` and the whole-number mixins.
- A library carries its own mixins, and a macro defaults its arguments.
- Mixins are shown in the editor, and a mixed-in member jumps to the mixin that declared it.
- An import path completes one segment at a time; `unit` offers only unit types and unit groups; `@` offers attribute types and imports `System` implicitly; imported free functions are suggested together with their overloads.
- A doc comment documents the parameters and the result.

## 1.0.79 – 2026-12-13

### Fixed
- Go to definition and hover resolve again, macro diagnostics are reported, and static members are offered after `::`.

## 1.0.78 – 2026-12-13

### Added
- The `finalizer` is highlighted and offered in member completion.

## 1.0.77 – 2026-12-13

### Added
- Completion is aware of the position, and `unit` keywords are painted by the semantic tokens.

### Changed
- SOC007 is a warning, and `main` is exempt from the doc-comment requirement.

### Fixed
- Grammar corrections. (1.0.76 was never published; the version moved from 1.0.75 to 1.0.77 in one commit.)

## 1.0.75 – 2026-12-13

The first release with a GitVersion-derived version number and with the rebuilt language server.

### Fixed
- SOC007 and SOC008 report the correct range.

## 0.1.1 – 2026-12-13

### Added
- Every compiler keyword is highlighted by the grammar, not only a subset.

### Fixed
- The project scan no longer follows links into `node_modules`.
- The debug configuration uses `net11.0`.

## 0.1.0 – 2026-12-13

### Added
- The language server was ported to the Socordia AST and grew navigation, diagnostics, scope-aware completion, quick fixes, refactorings and user-extensible analyzers.
- A debug adapter for `scs` files, with a launch configuration for the current file.
- Rule settings for the analyzers, a status bar entry, and the commands `Socordia: Restart Language Server` and `Socordia: Sort Imports` (`Ctrl+Alt+I`).
- A Socordia icon replaces the old Backlang one.

### Changed
- The package is published as `socordia` instead of `sc`.

## Earlier history

Recorded before this changelog was maintained; the wording is unchanged, only
the headings moved one level down.

### v0.0.59
- Basic Context Based Autocompletion

### Basic Autocompletion Added

### [First Release]

- Syntax Highlighting