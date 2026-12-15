# Issues

- Ein fertig implementiertes Issue immer auf GitHub schließen (mit Kommentar zur Umsetzung). Steht es in einer
  Roadmap, den Punkt dort abhaken.

# Completion

- Wird im Socordia-Compiler ein neues Sprachfeature implementiert (Syntax, Schlüsselwort, Deklaration, Typform),
  prüfen, ob die Completion im LSP dahingehend erweitert werden muss: Kontext in `CaretContextResolver` bzw.
  `TypePositionDetector`, passende Provider und Filter.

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

# Release bauen

- **Version und Datum:** `Source/package.json` (`version`) um eine Patch-Version erhöhen und oben in
  `Source/CHANGELOG.md` einen Eintrag `## <version> – <YYYY-MM-DD>` mit
  ``Language server rebuilt from the compiler at `<kurzer Hash>` `` anlegen. Der Hash ist der Stand des
  Socordia-Repos (`git log --oneline -1`).
- **Lokal bauen** (Socordia-Repo liegt neben der Extension):
  1. `dotnet publish LSP/LSP-Server.csproj -c Release -o Source/bin` — der LSP wird inklusive der referenzierten
     Socordia-Projekte nach `Source/bin` publiziert.
  2. `cd Source` und bei Bedarf `npm install`.
  3. `npm run vscode:prepublish` — baut den Client per webpack (`Source/dist`).
  4. `npx --yes @vscode/vsce package --no-dependencies -o socordia-<version>.vsix` — erzeugt die VSIX-Datei
     `Source/socordia-<version>.vsix` (`*.vsix` ist ignoriert).
- **Release-Commit:** enthält `Source/package.json`, `Source/CHANGELOG.md` und die neu gebauten Dateien in
  `Source/bin`.
- **CI:** `.github/workflows/release.yml` läuft bei einem Push auf den Branch `release`, berechnet die Version mit
  GitVersion (`GitVersion.yml`), setzt sie per `npm version`, publiziert den LSP, baut die Extension, packt die
  VSIX und veröffentlicht sie mit Trusted Publishing. Lokal ist GitVersion oft nicht installiert; dann die Version
  von Hand setzen.