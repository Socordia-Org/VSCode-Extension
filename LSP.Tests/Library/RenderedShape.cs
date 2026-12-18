namespace Socordia.LSP.Tests.Library;

// A referenced type with every member kind the declaration rendering shows: a generic parameter list, a constructor, a
// field, a property and a method with a generic parameter.
public class RenderedShape<T>
{
    public int Count;

    public RenderedShape(int size)
    {
    }

    public string Label { get; set; } = string.Empty;

    public T Pick<U>(U first) => default!;
}
