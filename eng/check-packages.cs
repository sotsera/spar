// Checks Spar's packages as the release workflow packed them, before anything is pushed (decision "Spar's own packages:
// the implementation's choices (M4a step 8)"):
//   dotnet run eng/check-packages.cs -- <packages folder> <version> <commit>
//
// - Exactly Spar's ten packages at <version>, and a symbol package (.snupkg) for each one with build output of its own.
// - Each nuspec: the id, the version, the authors, the MIT licence expression, the readme (and the file it names), the
//   project URL, and the repository with the commit that was packed.
// - Every assembly Spar built (lib/, tools/, and the tool's own) is a deterministic build: its debug directory has the
//   Reproducible entry. Spar.Sdk's task assembly and generator are checked too; third-party assemblies the tool or the
//   SDK carry are not Spar's builds and are skipped.
// - Every symbol file maps its sources to the repository at that commit through SourceLink, and holds no absolute path
//   from the build machine (deterministic source paths, /_/).
// - No .pdb inside a .nupkg but the tool's own, which a .NET tool package keeps beside it for line numbers in its
//   stack traces: symbols go to the symbol package.
//
// The exit code is 0 when every check passes, and 1 otherwise, with each failure on its own line.

using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Xml.Linq;

string[] packageIds =
[
    "Spar", "Spar.Windows", "Spar.Linux", "Spar.Loopback", "Spar.OpenTelemetry", "Spar.Testing", "Spar.Testing.Browser",
    "Spar.Sdk", "Spar.Templates", "Spar.Tool",
];
string[] withoutSymbols = ["Spar.Sdk", "Spar.Templates"];
const string Authors = "Sotsera";
const string Licence = "MIT";
const string Repository = "https://github.com/sotsera/spar";

// The SourceLink entry of a portable PDB's custom debug information (Portable PDB format specification).
var sourceLinkKind = new Guid("CC110556-A091-4D38-9FEC-25AB9A351A6A");

if (args.Length != 3)
{
    Console.Error.WriteLine("usage: dotnet run eng/check-packages.cs -- <packages folder> <version> <commit>");
    return 1;
}

var folder = Path.GetFullPath(args[0]);
var version = args[1];
var commit = args[2];
var failures = new List<string>();

var expected = packageIds.Select(id => $"{id}.{version}.nupkg")
    .Concat(packageIds.Except(withoutSymbols).Select(id => $"{id}.{version}.snupkg"))
    .Order(StringComparer.Ordinal)
    .ToList();
var found = Directory.EnumerateFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
foreach (var missing in expected.Except(found!))
{
    failures.Add($"missing: {missing}");
}

foreach (var extra in found.Except(expected))
{
    failures.Add($"not one of Spar's packages: {extra}");
}

var assemblies = 0;
var symbolFiles = 0;
foreach (var id in packageIds)
{
    var package = Path.Combine(folder, $"{id}.{version}.nupkg");
    if (!File.Exists(package))
    {
        continue;
    }

    using var zip = ZipFile.OpenRead(package);
    CheckNuspec(id, zip);

    foreach (var entry in zip.Entries)
    {
        if (entry.FullName.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) && entry.FullName != "tools/net11.0/any/Spar.Tool.pdb")
        {
            failures.Add($"{id}: {entry.FullName} is in the package, not in its symbol package");
        }

        if (IsSparAssembly(entry.FullName))
        {
            CheckDeterministic($"{id}: {entry.FullName}", entry);
            assemblies++;
        }
    }

    var symbols = Path.Combine(folder, $"{id}.{version}.snupkg");
    if (!File.Exists(symbols))
    {
        continue;
    }

    using var symbolZip = ZipFile.OpenRead(symbols);
    var pdbs = symbolZip.Entries.Where(entry => entry.FullName.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)).ToList();
    if (pdbs.Count == 0)
    {
        failures.Add($"{id}: its symbol package holds no .pdb");
    }

    foreach (var pdb in pdbs)
    {
        CheckSourceLink($"{id}: {pdb.FullName}", pdb);
        symbolFiles++;
    }
}

foreach (var failure in failures)
{
    Console.Error.WriteLine(failure);
}

Console.WriteLine($"Checked {found.Count} files: {assemblies} assemblies, {symbolFiles} symbol files, {failures.Count} failures.");
return failures.Count == 0 ? 0 : 1;

// Spar's own assemblies: those named Spar or Spar.*; the third-party ones the tool and the SDK carry are skipped.
static bool IsSparAssembly(string path)
{
    var name = Path.GetFileName(path);
    return name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
        && (name.Equals("Spar.dll", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Spar.", StringComparison.OrdinalIgnoreCase));
}

void CheckNuspec(string id, ZipArchive zip)
{
    var entry = zip.Entries.SingleOrDefault(e => e.FullName == $"{id}.nuspec");
    if (entry is null)
    {
        failures.Add($"{id}: no {id}.nuspec");
        return;
    }

    using var stream = entry.Open();
    var metadata = XDocument.Load(stream).Root!.Elements().Single(e => e.Name.LocalName == "metadata");
    string? Value(string name) => metadata.Elements().SingleOrDefault(e => e.Name.LocalName == name)?.Value;

    Expect(id, "id", Value("id"), id);
    Expect(id, "version", Value("version"), version);
    Expect(id, "authors", Value("authors"), Authors);
    Expect(id, "license", Value("license"), Licence);
    Expect(id, "projectUrl", Value("projectUrl"), Repository);
    Expect(id, "readme", Value("readme"), "README.md");
    if (zip.GetEntry("README.md") is null)
    {
        failures.Add($"{id}: the readme README.md is not in the package");
    }

    var repository = metadata.Elements().SingleOrDefault(e => e.Name.LocalName == "repository");
    Expect(id, "repository url", (string?)repository?.Attribute("url"), Repository);
    Expect(id, "repository commit", (string?)repository?.Attribute("commit"), commit);
}

void Expect(string id, string what, string? actual, string wanted)
{
    if (actual != wanted)
    {
        failures.Add($"{id}: {what} is '{actual}', not '{wanted}'");
    }
}

void CheckDeterministic(string name, ZipArchiveEntry entry)
{
    using var pe = new PEReader(Copy(entry));
    var reproducible = pe.ReadDebugDirectory().Any(debug => debug.Type == DebugDirectoryEntryType.Reproducible);
    if (!reproducible)
    {
        failures.Add($"{name} is not a deterministic build (no Reproducible debug entry)");
    }
}

void CheckSourceLink(string name, ZipArchiveEntry entry)
{
    using var provider = MetadataReaderProvider.FromPortablePdbStream(Copy(entry));
    var reader = provider.GetMetadataReader();

    string? sourceLink = null;
    foreach (var handle in reader.CustomDebugInformation)
    {
        var information = reader.GetCustomDebugInformation(handle);
        if (reader.GetGuid(information.Kind) == sourceLinkKind)
        {
            sourceLink = System.Text.Encoding.UTF8.GetString(reader.GetBlobBytes(information.Value));
        }
    }

    if (sourceLink is null)
    {
        failures.Add($"{name} has no SourceLink");
        return;
    }

    var targets = JsonDocument.Parse(sourceLink).RootElement.GetProperty("documents").EnumerateObject()
        .Select(document => document.Value.GetString()).ToList();
    var raw = $"https://raw.githubusercontent.com/sotsera/spar/{commit}/";
    if (targets.Count == 0 || targets.Any(target => target is null || !target.StartsWith(raw, StringComparison.Ordinal)))
    {
        failures.Add($"{name}: SourceLink maps to {string.Join(", ", targets)}, not to {raw}");
    }

    foreach (var handle in reader.Documents)
    {
        var path = reader.GetString(reader.GetDocument(handle).Name);
        var embedded = path.Contains("/obj/", StringComparison.Ordinal) || path.Contains("\\obj\\", StringComparison.Ordinal);
        if (!path.StartsWith("/_/", StringComparison.Ordinal) && !embedded)
        {
            failures.Add($"{name}: a source path from the build machine, {path}");
            return;
        }
    }
}

// PEReader and the PDB reader need a seekable stream; a zip entry's is not.
static MemoryStream Copy(ZipArchiveEntry entry)
{
    var copy = new MemoryStream();
    using (var stream = entry.Open())
    {
        stream.CopyTo(copy);
    }

    copy.Position = 0;
    return copy;
}
