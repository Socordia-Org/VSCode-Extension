using System.Xml;
using System.Xml.Linq;
using MediatR;
using OmniSharp.Extensions.JsonRpc;

namespace Socordia.LSP.Handlers;

// A package a project references, with the version written in the project file. A version that comes from a property or
// a range is passed on as written.
public record InstalledPackage(string Id, string? Version);

// Lists the packages a project references. The NuGet explorer shows them as installed.
[Method(Name, Direction.ClientToServer)]
public record PackageReferencesParams(string Project) : IRequest<PackageReferencesResult>
{
    public const string Name = "socordia/packageReferences";
}

public record PackageReferencesResult(IReadOnlyList<InstalledPackage> Packages, string? Error);

public class PackageReferencesHandler : IJsonRpcRequestHandler<PackageReferencesParams, PackageReferencesResult>
{
    public Task<PackageReferencesResult> Handle(PackageReferencesParams request, CancellationToken cancellationToken)
    {
        if (!File.Exists(request.Project))
            return Task.FromResult(new PackageReferencesResult([], "The project file does not exist."));

        try
        {
            var document = XDocument.Load(request.Project);
            var packages = document.Descendants()
                .Where(element => element.Name.LocalName == "PackageReference")
                .Select(element => new InstalledPackage(
                    element.Attribute("Include")?.Value ?? string.Empty,
                    element.Attribute("Version")?.Value ?? element.Element(element.Name.Namespace + "Version")?.Value))
                .Where(package => package.Id.Length > 0)
                .OrderBy(package => package.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return Task.FromResult(new PackageReferencesResult(packages, null));
        }
        catch (Exception exception) when (exception is XmlException or IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(new PackageReferencesResult([], exception.Message));
        }
    }
}
