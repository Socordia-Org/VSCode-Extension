# C#-Stil

- **Immer Collection-Expressions statt `ToArray()`.** `x.ToArray()` wird zu `[.. x]`,
  `seq.Select(f).ToArray()` zu `[.. seq.Select(f)]`. Gilt auch für `ToList()` und `new T[] { ... }`.
  - Fehlt der Zieltyp (`var`), den Typ hinschreiben: `Location[] locations = [.. ...];`.
  - `Container<T>` aus OmniSharp kennt kein `Add`; dort den Konstruktor mit Collection-Expression füllen:
    `new Container<T>([.. ...])`.
