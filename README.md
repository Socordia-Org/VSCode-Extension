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

## Type hints for variables

A variable written without a type shows the type of its initializer as a hint after its name: `let count = 3;` reads
as `let count: i32 = 3;`. The type comes from the initializer, so where it cannot be inferred - a call to a function
that is not known, for example - there is no hint instead of a wrong one.

`socordia.inlayHints.variableTypes` (default `true`) turns it off; `editor.inlayHints.enabled` turns off all the
hints of the editor, as usual.
