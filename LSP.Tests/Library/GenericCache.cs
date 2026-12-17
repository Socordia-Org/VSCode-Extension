namespace Socordia.LSP.Tests.Library;

// A generic library type with a public constructor, read by reflection for the signature help of a constructor call.
// The default of V is written as the compiler writes it.
[Socordia.Core.CompilerService.TypeParameterDefault("V", "string")]
public class GenericCache<K, V>
{
    public GenericCache(int size)
    {
    }
}
