namespace Socordia.LSP.Tests.Library.Deep;

// A module below the one in `Library`, so a test can tell a wildcard import from a plain one: `import ...Library.*;`
// reaches this function, `import ...Library;` does not.
public static class Globals
{
    public static int DeepAnswer() => 7;
}
