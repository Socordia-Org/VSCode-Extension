using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.Disassembler;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using ICSharpCode.Decompiler.Metadata;
using MediatR;
using OmniSharp.Extensions.JsonRpc;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// The IL of the built assembly of the project that holds a document. The client asks for it from the decompile command.
[Method(Name, Direction.ClientToServer)]
public record IlSourceParams(string Document, string? TypeName = null, string? MethodName = null) : IRequest<IlSourceResult>
{
    public const string Name = "socordia/ilSource";
}

// NotBuilt is set when the project has no build output yet, so the editor can offer to compile it. Stale is set when a
// source or project file changed after the assembly was built, so the editor rebuilds before it decompiles. Project is
// the project file to build.
public record IlSourceResult(string? Text, string? Error, bool NotBuilt = false, string? Project = null, bool Stale = false);

public class IlSourceHandler(Workspace workspace) : IJsonRpcRequestHandler<IlSourceParams, IlSourceResult>
{
    public Task<IlSourceResult> Handle(IlSourceParams request, CancellationToken cancellationToken)
    {
        var project = ProjectModel.FindProjectFile(request.Document);
        var assembly = BuiltAssemblyOf(request.Document);
        if (assembly is null)
        {
            return Task.FromResult(new IlSourceResult(null,
                "The project has no built assembly yet.", NotBuilt: true, Project: project));
        }

        var stale = IsStale(project!, assembly);

        // Without a type the whole assembly is shown, the way the command for the current file does.
        if (request.TypeName is null)
            return Task.FromResult(new IlSourceResult(Disassemble(assembly, null, null), null, Project: project, Stale: stale));

        // An empty method name is the lens of the type itself: the command passes it as an empty string, not as null.
        var methodName = string.IsNullOrEmpty(request.MethodName) ? null : request.MethodName;
        return Task.FromResult(new IlSourceResult(Disassemble(assembly, request.TypeName, methodName), null,
            Project: project, Stale: stale));
    }

    // True when a source or project file of the project was written after the assembly was built.
    private static bool IsStale(string project, string assembly)
    {
        var built = File.GetLastWriteTimeUtc(assembly);
        var projectDirectory = Path.GetDirectoryName(project)!;
        var pending = new Stack<string>();
        pending.Push(projectDirectory);

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                {
                    var extension = Path.GetExtension(file);
                    if ((extension.Equals(".scs", StringComparison.OrdinalIgnoreCase)
                         || extension.EndsWith("proj", StringComparison.OrdinalIgnoreCase))
                        && File.GetLastWriteTimeUtc(file) > built)
                        return true;
                }

                // The build output holds copies of the sources, so its folders are skipped.
                foreach (var folder in Directory.EnumerateDirectories(current))
                {
                    if (!ProjectModel.IsBuildOutput(folder))
                        pending.Push(folder);
                }
            }
            catch (Exception)
            {
                // An unreadable folder cannot hold a newer source.
            }
        }

        return false;
    }

    // The assembly the build writes for the project of the document: bin/<config>/<tfm>/<name>.dll, the path the launch
    // configuration also uses. The newest build output wins when several configurations exist.
    private static string? BuiltAssemblyOf(string document)
    {
        var project = ProjectModel.FindProjectFile(document);
        if (project is null)
            return null;

        var name = Path.GetFileNameWithoutExtension(project);
        var bin = Path.Combine(Path.GetDirectoryName(project)!, "bin");
        if (!Directory.Exists(bin))
            return null;

        return Directory.EnumerateFiles(bin, $"{name}.dll", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    // The IL of the whole assembly, or of one type: its emitted name is the namespace and the source name, with the
    // generic arity. A method name limits the output to the methods of that name. The compiler also emits accessors
    // such as get_Item and add_X, so the match is by the name the source gives and not by an exact signature.
    private static string Disassemble(string assemblyPath, string? typeName, string? methodName)
    {
        using var peFile = new PEFile(assemblyPath);
        var output = new StringWriter();
        var disassembler = new ReflectionDisassembler(new PlainTextOutput(output), CancellationToken.None);

        if (typeName is null)
        {
            disassembler.WriteAssemblyHeader(peFile);
            disassembler.WriteModuleContents(peFile);
            return output.ToString();
        }

        var metadata = peFile.Metadata;
        var handle = metadata.TypeDefinitions.FirstOrDefault(candidate => IsNamed(metadata, candidate, typeName));
        if (handle.IsNil)
            return $"// No type named '{typeName}' is in the built assembly.";

        if (methodName is null)
        {
            disassembler.DisassembleType(peFile, (TypeDefinitionHandle)handle);
            return output.ToString();
        }

        // A method is matched by the name the source gives it. Accessors the compiler adds, such as get_Item, are not
        // part of that name and are not shown for it.
        var definition = metadata.GetTypeDefinition((TypeDefinitionHandle)handle);
        foreach (var methodHandle in definition.GetMethods())
        {
            if (metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == methodName)
                disassembler.DisassembleMethod(peFile, methodHandle);
        }

        return output.ToString();
    }

    // A lens names the type by its source name, which the compiler emits inside its namespace. A name without a namespace
    // matches the type of that source name; a full name matches exactly.
    private static bool IsNamed(MetadataReader metadata, TypeDefinitionHandle handle, string requestedName)
    {
        var definition = metadata.GetTypeDefinition(handle);
        var @namespace = metadata.GetString(definition.Namespace);
        var name = metadata.GetString(definition.Name);
        var full = @namespace.Length == 0 ? name : $"{@namespace}.{name}";
        return full == requestedName || (!requestedName.Contains('.') && name == requestedName);
    }
}
