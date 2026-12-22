# Issues

- Ein fertig implementiertes Issue immer auf GitHub schließen (mit Kommentar zur Umsetzung). Steht es in einer
  Roadmap, den Punkt dort abhaken.

# Completion

- Wird im Socordia-Compiler ein neues Sprachfeature implementiert (Syntax, Schlüsselwort, Deklaration, Typform),
  prüfen, ob die Completion im LSP dahingehend erweitert werden muss: Kontext in `CaretContextResolver` bzw.
  `TypePositionDetector`, passende Provider und Filter.
- Wird ein neues Sprachfeature eingeführt, prüfen, ob auch das gemeinsame Semantikmodell (`Socordia.Semantics`)
  angepasst werden muss — etwa für Bindung, Typauflösung, Überladungsauswahl, Symbole oder Modellabfragen des LSP.

# C#-Stil

- **Jede Klasse in eine eigene Datei.** Jede Klasse und jeder eigene Typ (auch `record`, `struct`, `enum`)
  bekommt eine eigene `.cs`-Datei mit passendem Namen; keine Sammeldateien mit mehreren Typen.
- **Immer Collection-Expressions statt `ToArray()`.** `x.ToArray()` wird zu `[.. x]`,
  `seq.Select(f).ToArray()` zu `[.. seq.Select(f)]`. Gilt auch für `ToList()` und `new T[] { ... }`.
  - Fehlt der Zieltyp (`var`), den Typ hinschreiben: `Location[] locations = [.. ...];`.
  - `Container<T>` aus OmniSharp kennt kein `Add`; dort den Konstruktor mit Collection-Expression füllen:
    `new Container<T>([.. ...])`.

# Beispiel-.editorconfig

- Wird eine neue Formatierungsoption oder eine neue Diagnostic (SOC-ID) implementiert, wird
  `Source/docs/example.editorconfig` im selben Zug ergänzt: der Schlüssel mit dem Standardwert und einem kurzen
  Kommentar. Diagnostics mit Standardstufe `none` bekommen ebenfalls einen Eintrag.
- Wird eine neue Diagnostic (SOC-ID) implementiert, wird die Tabelle in `learn/src/diagnostics.md` im selben Zug ergänzt:
  ID, Titel, Kategorie, Standardstufe (`DefaultLevel` oder `Severity`) und eine kurze Beschreibung. Die Tabelle ist die Grundlage, damit man entscheiden kann, welche Diagnostics in die `.editorconfig` kommen.
- Die Tests in `LSP.Tests/EditorConfigSeverityTests.cs` prüfen, dass jede Diagnostic und jede Formatierungsoption
  in der Datei steht und dem Code-Standard entspricht. Sie schlagen fehl, wenn der Eintrag fehlt.

# Release bauen

- **Version und Datum:** `Source/package.json` (`version`) um eine Patch-Version erhöhen und oben in
  `Source/CHANGELOG.md` einen Eintrag `## <version> – <YYYY-MM-DD>` mit
  ``Language server rebuilt from the compiler at `<kurzer Hash>` `` anlegen. Der Hash ist der Stand des
  Socordia-Repos (`git log --oneline -1`).
- **Lokal bauen** (Socordia-Repo liegt neben der Extension, .NET SDK 11 und Node.js 20+ werden nur zum Bauen
  benötigt):
  1. `node scripts/publish-server.mjs` — publiziert den LSP selbstständig (`--configuration Release`,
     `--runtime <rid>`, `--self-contained true`) für `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`,
     `osx-x64` und `osx-arm64` nach `Source/server/<rid>`. Alternativ eine RID als Argument angeben. `Source/server`
     ist generiert und ignoriert. Single-File und Trimming sind bewusst deaktiviert, weil der Server Bibliotheken
     und Analyzer über Pfade und Reflection lädt.
  2. `cd Source` und `npm install`.
  3. `npm run test:unit`, optional `npm run test:packaging` (sofern die RIDs gebaut sind) und `npm run test:vsix`.
  4. `npm run package:vsix` — erzeugt pro Ziel `Source/socordia-<version>-<target>.vsix` und packt nur das jeweils
     passende `server/<rid>` samt Executable-Permissions ein. Optional:
     `node ../scripts/verify-vsix.mjs socordia-<version>-<target>.vsix --target <target>`.
- **Release-Commit:** enthält `Source/package.json` und `Source/CHANGELOG.md`. Die früher mitgelieferten
  `Source/bin`-Dateien und die generierten VSIX-Dateien werden nicht mehr committet.
- **CI:** `.github/workflows/release.yml` läuft bei einem Push auf den Branch `release`, berechnet die Version mit
  GitVersion (`GitVersion.yml`), testet LSP und Extension, publiziert alle sechs RIDs auf den passenden
  Host-Betriebssystemen, packt und verifiziert eine VSIX pro Plattform, lädt die Artefakte hoch und veröffentlicht
  sie mit Trusted Publishing. `.github/workflows/ci.yml` führt Tests und Plattform-Builds/Paketierung bei Pushes
  und Pull Requests aus. Lokal ist GitVersion oft nicht installiert; dann die Version von Hand setzen.