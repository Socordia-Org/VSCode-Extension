namespace Socordia.LSP.Tests.Library;

// A module of a referenced library as the compiler writes one: the free functions of a module stand in its `Globals`
// type, and the namespace of that type is the module. A test document imports this module to reach the function.
public static class Globals
{
    public static int Answer() => 42;
}
