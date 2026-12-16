using SNChat.Core.Models;
using SNChat.Core.Services;
using SNChat.Core.Tools;

namespace SNChat.Tests;

/// <summary>
/// The tool-group version has to survive the frontmatter, and this is the one
/// thing the migration's own tests cannot show.
///
/// A mistyped YAML key fails silently and in the worst possible direction: the
/// version reads back as zero, so every open looks like a conversation that has
/// never been migrated, and a group the user switched off is switched back on
/// each time - which is precisely what the version exists to prevent. It would
/// look like the migration working.
///
/// Driven through the real StorageService because there is no seam in it, so
/// this writes a conversation under %APPDATA%\SNChat and deletes it again. The
/// id is a fresh Guid and cleanup is in a finally, so a failure here leaves at
/// most one stray folder rather than something in the conversation list.
/// </summary>
public class ToolGroupPersistenceTests
{
    [Fact]
    public async Task The_group_selection_and_its_version_survive_the_frontmatter()
    {
        var storage = new StorageService();

        var conversation = new Conversation
        {
            Title = "snchat-test-tool-group-version",
            ToolGroups = new List<string> { ToolGroups.Build, ToolGroups.Files },
            ToolGroupsVersion = ToolGroupMigration.CurrentVersion
        };

        try
        {
            await storage.SaveConversationAsync(conversation);

            var reloaded = await storage.LoadConversationAsync(conversation.Id);

            Assert.NotNull(reloaded);
            Assert.Equal(
                new[] { ToolGroups.Build, ToolGroups.Files },
                reloaded!.ToolGroups);

            // The assertion this file exists for.
            Assert.Equal(ToolGroupMigration.CurrentVersion, reloaded.ToolGroupsVersion);
        }
        finally
        {
            await storage.DeleteConversationAsync(conversation.Id);
        }
    }

    /// <summary>
    /// Every conversation written before the version existed, which is the set
    /// the migration has to recognise. Zero is what makes them recognisable, so
    /// a missing key must not read as anything else.
    /// </summary>
    [Fact]
    public async Task A_conversation_saved_without_a_version_reads_back_as_zero()
    {
        var storage = new StorageService();

        var conversation = new Conversation
        {
            Title = "snchat-test-tool-group-no-version",
            ToolGroups = new List<string> { ToolGroups.Build }
        };

        try
        {
            await storage.SaveConversationAsync(conversation);

            var path = storage.GetConversationFilePath(conversation.Id);
            var markdown = await File.ReadAllTextAsync(path);

            // Rewritten to look like a file from before the field existed.
            await File.WriteAllTextAsync(
                path,
                string.Join(
                    Environment.NewLine,
                    markdown.Split(Environment.NewLine)
                        .Where(line => !line.StartsWith("tool_groups_version"))));

            var reloaded = await storage.LoadConversationAsync(conversation.Id);

            Assert.NotNull(reloaded);
            Assert.Equal(0, reloaded!.ToolGroupsVersion);
        }
        finally
        {
            await storage.DeleteConversationAsync(conversation.Id);
        }
    }
}
