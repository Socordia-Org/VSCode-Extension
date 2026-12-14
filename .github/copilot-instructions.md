# C#-Stil

- **Immer Collection-Expressions statt `ToArray()`.** `x.ToArray()` wird zu `[.. x]`,
  `seq.Select(f).ToArray()` zu `[.. seq.Select(f)]`. Gilt auch für `ToList()` und `new T[] { ... }`.
  - Fehlt der Zieltyp (`var`), den Typ hinschreiben: `Location[] locations = [.. ...];`.
  - `Container<T>` aus OmniSharp kennt kein `Add`; dort den Konstruktor mit Collection-Expression füllen:
    `new Container<T>([.. ...])`.

# Beispiel-.editorconfig

- Wird eine neue Formatierungsoption oder eine neue Diagnostic (SOC-ID) implementiert, wird
  `Source/docs/example.editorconfig` im selben Zug ergänzt: der Schlüssel mit dem Standardwert und einem kurzen
  Kommentar. Diagnostics mit Standardstufe `none` bekommen ebenfalls einen Eintrag.
- Die Tests in `LSP.Tests/EditorConfigSeverityTests.cs` prüfen, dass jede Diagnostic und jede Formatierungsoption
  in der Datei steht und dem Code-Standard entspricht. Sie schlagen fehl, wenn der Eintrag fehlt.
