namespace Socordia.Core.CompilerService;

// The same attribute the compiler writes on a type with a default type argument, declared here so a test library can
// carry it without referencing Socordia.Runtime. The editor finds it by its full name.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface, AllowMultiple = true)]
public class TypeParameterDefaultAttribute(string parameter, string type) : Attribute
{
    public string Parameter { get; } = parameter;

    public string Type { get; } = type;
}
