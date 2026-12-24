using System.Diagnostics;
using System.Text.Json;
using static Paduraksa.Tests.Architecture.SolutionLayers;

namespace Paduraksa.Tests.Architecture;

/// <summary>
/// Enforces the layer graph at the <b>project</b> level, so it holds even before there is any
/// code (type-level rules pass vacuously on empty projects, and the compiler drops unused
/// references from <c>Assembly.GetReferencedAssemblies()</c>).
/// </summary>
/// <remarks>
/// References are read from MSBuild's <em>evaluated</em> items (<c>dotnet msbuild -getItem</c>), so
/// references added by <c>Directory.Build.props</c>, <c>Update</c>/<c>Remove</c>, conditions and
/// metadata are all seen exactly as the build sees them. Only direct references are checked;
/// transitive ones (e.g. Admin → Application → Data) are unavoidable at the project level and the
/// type-level rules forbid actually using them.
/// </remarks>
public sealed class ProjectReferenceTests
{
    /// <summary>The typed-ID source generator; any project may use it, but only as an analyzer.</summary>
    private const string TypedIdsGenerator = "TypedIds.Generator";

    public static TheoryData<string> Layers => [.. All];

    [Theory]
    [MemberData(nameof(Layers))]
    public async Task ProjectReferencesFollowDependencyGraph(string layer)
    {
        var violations = Violations(layer, await ProjectReferencesAsync($"Paduraksa.{layer}"));

        Assert.True(
            violations.Count == 0,
            $"Paduraksa.{layer} may reference only [{string.Join(", ", AllowedDependencies[layer])}] "
            + $"(PLAN §1) plus {TypedIdsGenerator} as an analyzer, but references [{string.Join(", ", violations)}]");
    }

    [Fact]
    public async Task TypedIdsGeneratorReferencesNoSolutionProjects() =>
        Assert.Empty(await ProjectReferencesAsync($"Paduraksa.{TypedIdsGenerator}"));

    [Fact]
    public void EveryLayerHasAProject()
    {
        var projects = Directory.GetDirectories(Path.Combine(Repository.Root, "src"))
            .Where(dir => Directory.EnumerateFiles(dir, "*.csproj").Any())
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ToList();
        var expected = All.Select(l => $"Paduraksa.{l}").Append($"Paduraksa.{TypedIdsGenerator}").Order(StringComparer.Ordinal);

        // A new project must also be added to the graph in SolutionLayers.
        Assert.Equal(expected, projects);
    }

    /// <summary>Paduraksa.ProxyProtocol is a NuGet package for projects that don't run ASP.NET Core: the base class library and nothing else.</summary>
    [Fact]
    public void TheParserPackageUsesTheBaseClassLibraryOnly()
    {
        var references = LoadAssembly(Layer.ProxyProtocol).GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.DoesNotContain(references, n => n.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) || n.StartsWith("Paduraksa.", StringComparison.Ordinal));
        Assert.DoesNotContain("FrameworkReference", File.ReadAllText(CsprojPath("Paduraksa.ProxyProtocol")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SanityEvaluationSeesReferences()
    {
        // Holds whether the generator is referenced from Core.csproj or from Directory.Build.props.
        var core = await ProjectReferencesAsync($"Paduraksa.{Layer.Core}");
        Assert.Contains(new ProjectReference(TypedIdsGenerator, IsAnalyzerOnly: true), core);

        var application = (await ProjectReferencesAsync($"Paduraksa.{Layer.Application}")).Select(r => r.Name).ToList();
        Assert.Contains(Layer.Data, application);
        Assert.Contains(Layer.Proxy, application);
    }

    [Fact]
    public void SanityRuleFlagsForbiddenAndRuntimeGeneratorReferences()
    {
        Assert.Empty(Violations(Layer.Proxy, [new(Layer.Core, false), new(TypedIdsGenerator, true)]));
        Assert.Equal(
            [Layer.Data, $"{TypedIdsGenerator} (runtime reference)", $"{Layer.Contracts} (analyzer)"],
            Violations(Layer.Proxy, [new(Layer.Data, false), new(TypedIdsGenerator, false), new(Layer.Contracts, true)]));
    }

    /// <summary>A direct project reference, named by layer (the part after <c>Paduraksa.</c>).</summary>
    public sealed record ProjectReference(string Name, bool IsAnalyzerOnly);

    public static List<string> Violations(string layer, IEnumerable<ProjectReference> references) =>
    [
        .. references.Select(r => r switch
        {
            { Name: TypedIdsGenerator, IsAnalyzerOnly: true } => null,
            { Name: TypedIdsGenerator } => $"{r.Name} (runtime reference)",
            { IsAnalyzerOnly: true } => $"{r.Name} (analyzer)",
            _ when AllowedDependencies[layer].Contains(r.Name) => null,
            _ => r.Name,
        }).OfType<string>(),
    ];

    private static async Task<List<ProjectReference>> ProjectReferencesAsync(string project)
    {
        using var json = JsonDocument.Parse(await GetEvaluatedItemsAsync(CsprojPath(project), "ProjectReference"));
        if (!json.RootElement.GetProperty("Items").TryGetProperty("ProjectReference", out var items))
        {
            return [];
        }

        return
        [
            .. items.EnumerateArray().Select(i => new ProjectReference(
                Name: i.GetProperty("Filename").GetString()!.Replace("Paduraksa.", "", StringComparison.Ordinal),
                IsAnalyzerOnly: Metadata(i, "ReferenceOutputAssembly").Equals("false", StringComparison.OrdinalIgnoreCase)
                    && Metadata(i, "OutputItemType").Equals("Analyzer", StringComparison.OrdinalIgnoreCase))),
        ];
    }

    private static string Metadata(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";

    /// <summary>Runs <c>dotnet msbuild &lt;project&gt; -getItem:&lt;item&gt;</c> (evaluation only, no build).</summary>
    private static async Task<string> GetEvaluatedItemsAsync(string csproj, string item)
    {
        var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = Repository.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { "msbuild", csproj, $"-getItem:{item}", "-nologo" },
        };

        // Don't let the test host's MSBuild environment leak into the child evaluation.
        foreach (var name in new[] { "MSBuildExtensionsPath", "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildLoadMicrosoftTargetsReadOnly" })
        {
            psi.Environment.Remove(name);
        }

        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.True(process.ExitCode == 0, $"dotnet msbuild {csproj} -getItem:{item} failed:\n{await stdout}\n{await stderr}");
        return await stdout;
    }

    private static string CsprojPath(string project) => Path.Combine(Repository.Root, "src", project, $"{project}.csproj");
}
