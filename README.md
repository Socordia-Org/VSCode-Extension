# VSCode-Extension

Editor support for the Socordia language: the LSP server in `LSP/`, the debug adapter in `DebugAdapter/` and the
VS Code client in `Source/`.

## Reference count above a declaration

The server answers `textDocument/codeLens`, so the editor shows how often a name is used — the same code lens the
C# extension shows. The count covers the open documents and leaves out the declaration itself, comments and
strings; clicking it opens the list, which is what "Find All References" returns as well.

`socordia.referencesCodeLens.enabled` (default `true`) turns it off. The setting is read when the server starts,
so a restart applies a change.

The wording follows the language of the editor: `3 references`, or `3 Verweise` in a German editor.

## Run tests above MSTest classes and methods

The server answers `textDocument/codeLens` with a "Run test" lens above every method annotated `@TestMethod` and a
"Run tests" lens above every class annotated `@TestClass`. Clicking it runs the matching tests through `dotnet test`
with the MSTest adapter (`--filter FullyQualifiedName~<name>`); the result is shown as an editor notification.

`socordia.testsCodeLens.enabled` (default `true`) turns the lens off. The setting is read when the server starts, so
a restart applies a change. The wording follows the language of the editor: `Run test`, or `Test ausführen` in a
German editor.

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
