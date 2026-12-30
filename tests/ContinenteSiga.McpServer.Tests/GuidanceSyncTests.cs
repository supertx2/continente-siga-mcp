using ContinenteSiga.McpServer.Prompts;

namespace ContinenteSiga.McpServer.Tests;

public sealed class GuidanceSyncTests
{
    [Theory]
    [InlineData("shopping-list-planner", SigaPrompts.ShoppingListPlannerBody)]
    [InlineData("promo-hunter", SigaPrompts.PromoHunterBody)]
    public void PromptBody_MatchesSkillMarkdownBody(string skillName, string promptBody)
    {
        var repoRoot = ContractSnapshotTests.FindRepoRoot();
        var skillPath = Path.Combine(repoRoot, "skills", skillName, "SKILL.md");
        Assert.True(File.Exists(skillPath), $"Missing skill file: {skillPath}");

        var markdown = File.ReadAllText(skillPath).Replace("\r\n", "\n");
        var body = StripFrontMatter(markdown).Trim();
        var normalizedPrompt = promptBody.Replace("\r\n", "\n").Trim();

        Assert.Equal(body, normalizedPrompt);
    }

    [Fact]
    public void ServerInstructions_IncludeReadOnlyNoticeOnlyWhenEnabled()
    {
        var normal = McpServerMetadata.BuildServerInstructions(readOnly: false);
        var readOnly = McpServerMetadata.BuildServerInstructions(readOnly: true);

        Assert.DoesNotContain("Read-only mode is enabled", normal);
        Assert.Contains("Read-only mode is enabled", readOnly);
        Assert.Contains("shopping-list-planner", normal);
        Assert.Contains("promo-hunter", normal);
    }

    private static string StripFrontMatter(string markdown)
    {
        if (!markdown.StartsWith("---\n", StringComparison.Ordinal))
        {
            return markdown;
        }

        var closingIndex = markdown.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        return closingIndex >= 0 ? markdown[(closingIndex + 5)..] : markdown;
    }
}
