using System.Reflection;
using System.Text.Json;
using ContinenteSiga.McpServer.Prompts;
using ContinenteSiga.McpServer.Tools;
using ModelContextProtocol.Server;

namespace ContinenteSiga.McpServer.Tests;

public sealed class ContractSnapshotTests
{
    private static readonly Type[] ReadOnlyToolTypes =
    [
        typeof(ProductSearchTools),
        typeof(PersonalizedTools),
        typeof(ShoppingListReadTools),
        typeof(SessionTools)
    ];

    private static readonly Type[] WriteToolTypes =
    [
        typeof(ShoppingListWriteTools)
    ];

    [Fact]
    public void ToolAndPromptContract_MatchesPinnedSnapshot()
    {
        var repoRoot = FindRepoRoot();
        var contractPath = Path.Combine(repoRoot, "tests", "contract", "tools.json");
        Assert.True(File.Exists(contractPath), $"Missing pinned contract file at {contractPath}");

        using var expectedDoc = JsonDocument.Parse(File.ReadAllText(contractPath));

        var actualTools = ReadOnlyToolTypes.Select(t => (Type: t, IsWrite: false))
            .Concat(WriteToolTypes.Select(t => (Type: t, IsWrite: true)))
            .SelectMany(entry => entry.Type
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(m => (Method: m, Attr: m.GetCustomAttribute<McpServerToolAttribute>(), entry.IsWrite))
                .Where(x => x.Attr is not null))
            .OrderBy(x => x.Attr!.Name, StringComparer.Ordinal)
            .Select(x => new
            {
                name = x.Attr!.Name,
                title = x.Attr.Title,
                readOnly = x.Attr.ReadOnly,
                destructive = x.Attr.Destructive,
                idempotent = x.Attr.Idempotent,
                openWorld = x.Attr.OpenWorld,
                writeTool = x.IsWrite,
                parameters = x.Method.GetParameters()
                    .Where(p => p.ParameterType != typeof(CancellationToken))
                    .Select(p => p.Name)
                    .ToArray()
            })
            .ToArray();

        var actualPrompts = typeof(SigaPrompts)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(m => (Method: m, Attr: m.GetCustomAttribute<McpServerPromptAttribute>()))
            .Where(x => x.Attr is not null)
            .OrderBy(x => x.Attr!.Name, StringComparer.Ordinal)
            .Select(x => new
            {
                name = x.Attr!.Name,
                parameters = x.Method.GetParameters()
                    .Where(p => p.ParameterType != typeof(CancellationToken))
                    .Select(p => p.Name)
                    .ToArray()
            })
            .ToArray();

        var actualJson = JsonSerializer.Serialize(new { tools = actualTools, prompts = actualPrompts });
        var expectedJson = JsonSerializer.Serialize(expectedDoc.RootElement);

        Assert.Equal(expectedJson, actualJson);

        // Verify ReadOnlyToolTypes contain zero write tools, and WriteToolTypes contain only non-ReadOnly tools
        Assert.All(actualTools.Where(t => !t.writeTool), t => Assert.True(t.readOnly));
        Assert.All(actualTools.Where(t => t.writeTool), t => Assert.False(t.readOnly));
    }

    internal static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ContinenteSigaMcp.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root containing ContinenteSigaMcp.slnx.");
    }
}
