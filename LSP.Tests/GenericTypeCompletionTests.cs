using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class GenericTypeCompletionTests
{
    private static List<string> Labels(string textWithCaret, params string[] assemblies)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('|');
        var text = normalized.Remove(offset, 1);

        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\generic.scs", text);

        return [.. GenericTypeCompletion.GetItems(unit, [unit], text, offset, assemblies)
            .Select(item => item.Label ?? string.Empty)];
    }

    [Fact]
    public void InTypeArgumentList_OffersTypes()
    {
        var labels = Labels("""
            class Box<T> { }
            class Marked { }
            func use(value: Box<|i32>) -> none { }
            """);

        Assert.Contains("i32", labels);
        Assert.Contains("string", labels);
        Assert.Contains("Marked", labels);
    }

    [Fact]
    public void InGenericCall_OffersTypes()
    {
        var labels = Labels("""
            func Identity<T>(value: T) -> T { return value; }
            func use() -> none { let x = Identity<|i32>(1); }
            """);

        Assert.Contains("i32", labels);
        Assert.Contains("string", labels);
    }

    [Fact]
    public void InterfaceConstraint_OffersOnlyImplementingTypes()
    {
        var labels = Labels("""
            interface IMarker { }
            class Marked : IMarker { }
            class Other { }
            class Box<T> where T : IMarker { }
            func use(value: Box<|Marked>) -> none { }
            """);

        Assert.Contains("Marked", labels);
        Assert.DoesNotContain("Other", labels);
        Assert.DoesNotContain("i32", labels);
        Assert.DoesNotContain("string", labels);
    }

    [Fact]
    public void FunctionConstraint_OffersOnlyImplementingTypes()
    {
        var labels = Labels("""
            interface IMarker { }
            class Marked : IMarker { }
            class Other { }
            func Only<T>(value: T) -> T where T : IMarker { return value; }
            func use() -> none { let x = Only<|Marked>(Marked::new()); }
            """);

        Assert.Contains("Marked", labels);
        Assert.DoesNotContain("Other", labels);
        Assert.DoesNotContain("i32", labels);
    }

    [Fact]
    public void MethodConstraint_OffersOnlyImplementingTypes()
    {
        var labels = Labels("""
            interface IMarker { }
            class Marked : IMarker { }
            class Other { }
            class Container {
                func Map<T>(value: T) -> T where T : IMarker { return value; }
            }
            func use(c: Container) -> none { let x = c.Map<|Marked>(Marked::new()); }
            """);

        Assert.Contains("Marked", labels);
        Assert.DoesNotContain("Other", labels);
        Assert.DoesNotContain("string", labels);
    }

    [Fact]
    public void ClassConstraint_OffersReferenceTypes()
    {
        var labels = Labels("""
            class Marked { }
            class RefBox<T> where T : class { }
            func use(value: RefBox<|string>) -> none { }
            """);

        Assert.Contains("Marked", labels);
        Assert.Contains("string", labels);
        Assert.Contains("obj", labels);
        Assert.DoesNotContain("i32", labels);
    }

    [Fact]
    public void StructConstraint_OffersValueTypes()
    {
        var labels = Labels("""
            class Marked { }
            class ValueBox<T> where T : struct { }
            func use(value: ValueBox<|i32>) -> none { }
            """);

        Assert.Contains("i32", labels);
        Assert.Contains("bool", labels);
        Assert.DoesNotContain("string", labels);
        Assert.DoesNotContain("Marked", labels);
    }

    [Fact]
    public void NewConstraint_OffersTypesWithParameterlessConstructor()
    {
        var labels = Labels("""
            class WithCtor { }
            class WithoutCtor { let value: i32; }
            class DerivedWithoutCtor : WithoutCtor { }
            class Box<T> where T : new() { }
            func use(value: Box<|WithCtor>) -> none { }
            """);

        Assert.Contains("WithCtor", labels);
        Assert.DoesNotContain("WithoutCtor", labels);
        Assert.DoesNotContain("DerivedWithoutCtor", labels);
        Assert.Contains("i32", labels);
        Assert.DoesNotContain("string", labels);
    }

    [Fact]
    public void ConstraintOfSecondTypeParameter_IsUsedForSecondPosition()
    {
        var labels = Labels("""
            interface IMarker { }
            class Marked : IMarker { }
            class Other { }
            class Pair<T, U> where T : IMarker where U : struct { }
            func use(value: Pair<Marked, |i32>) -> none { }
            """);

        Assert.Contains("i32", labels);
        Assert.DoesNotContain("Marked", labels);
        Assert.DoesNotContain("Other", labels);
    }

    [Fact]
    public void WithUnclosedArgumentList_StillOffersFilteredTypes()
    {
        var clean = "class Box<T> where T : struct { }\nfunc use() -> none { }";
        var raw = "class Box<T> where T : struct { }\nfunc use() -> none { let x: Box<";
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\generic.scs", clean);

        var labels = GenericTypeCompletion.GetItems(unit, [unit], raw, raw.Length, [])
            .Select(item => item.Label ?? string.Empty)
            .ToList();

        Assert.Contains("i32", labels);
        Assert.DoesNotContain("string", labels);
    }

    [Fact]
    public void GenericMixinArgument_OffersTypes()
    {
        var labels = Labels("""
            mixin Producer<T> { }
            class Container includes Producer<|i32> { }
            """);

        Assert.Contains("i32", labels);
        Assert.Contains("string", labels);
    }

    [Fact]
    public void GenericLibraryMethodArgument_OffersTypes()
    {
        var labels = Labels("""
            func use() -> none { let x = System.HashCode::Combine<|i32, i32>(1, 2); }
            """);

        Assert.Contains("i32", labels);
        Assert.Contains("string", labels);
    }
}
