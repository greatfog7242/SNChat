using System.Globalization;
using System.Text;
using System.Text.Json;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using SNChat.Core.Interfaces;
using SNChat.Core.Models;

namespace SNChat.Core.Services;

public class StorageService : IStorageService
{
    private readonly string _baseDirectory;
    private readonly ISerializer _yamlSerializer;
    private readonly IDeserializer _yamlDeserializer;

    public StorageService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _baseDirectory = Path.Combine(appData, "SNChat");

        // Ensure directories exist
        Directory.CreateDirectory(Path.Combine(_baseDirectory, "conversations"));
        Directory.CreateDirectory(Path.Combine(_baseDirectory, "templates"));
        Directory.CreateDirectory(Path.Combine(_baseDirectory, "attachments"));

        _yamlSerializer = new SerializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .Build();

        _yamlDeserializer = new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .Build();
    }

    public string GetConversationDirectory(Guid id, DateTime? timestamp = null)
    {
        var date = timestamp ?? DateTime.UtcNow;
        var monthDir = Path.Combine(_baseDirectory, "conversations", $"{date.Year}-{date.Month:D2}");
        var conversationDir = Path.Combine(monthDir, id.ToString());
        return conversationDir;
    }

    public string GetConversationFilePath(Guid id)
    {
        // Stays in the folder it was first filed under, so a conversation
        // continued after a month boundary does not split in two and leave its
        // attachments behind.
        var conversationDir = FindConversationDirectory(id) ?? GetConversationDirectory(id);

        Directory.CreateDirectory(conversationDir);
        Directory.CreateDirectory(
            Path.Combine(conversationDir, ConversationPaths.AttachmentsFolderName));

        return Path.Combine(conversationDir, "conversation.md");
    }

    public async Task SaveConversationAsync(Conversation conversation)
    {
        conversation.UpdatedAt = DateTime.UtcNow;
        conversation.FilePath = GetConversationFilePath(conversation.Id);

        var markdown = GenerateMarkdown(conversation);
        await File.WriteAllTextAsync(conversation.FilePath, markdown);
    }

    public async Task<Conversation?> LoadConversationAsync(Guid id)
    {
        // Try to find the conversation directory
        var conversationsDir = Path.Combine(_baseDirectory, "conversations");
        if (!Directory.Exists(conversationsDir))
            return null;

        // Search through all month directories for the conversation
        var monthDirs = Directory.GetDirectories(conversationsDir, "*", SearchOption.TopDirectoryOnly);
        foreach (var monthDir in monthDirs)
        {
            var conversationDir = Path.Combine(monthDir, id.ToString());
            var filePath = Path.Combine(conversationDir, "conversation.md");

            if (File.Exists(filePath))
            {
                return await LoadConversationFromFileAsync(filePath);
            }
        }

        return null;
    }

    public async Task<Conversation?> LoadConversationFromFileAsync(string filePath)
    {
        if (!File.Exists(filePath))
            return null;

        var content = await File.ReadAllTextAsync(filePath);
        return ParseMarkdown(content, filePath);
    }

    public async Task<List<string>> GetAllConversationFilesAsync()
    {
        var conversationsDir = Path.Combine(_baseDirectory, "conversations");
        if (!Directory.Exists(conversationsDir))
            return new List<string>();

        var conversationFiles = new List<string>();
        var monthDirs = Directory.GetDirectories(conversationsDir, "*", SearchOption.TopDirectoryOnly);

        foreach (var monthDir in monthDirs)
        {
            var conversationDirs = Directory.GetDirectories(monthDir, "*", SearchOption.TopDirectoryOnly);
            foreach (var convDir in conversationDirs)
            {
                var filePath = Path.Combine(convDir, "conversation.md");
                if (File.Exists(filePath))
                {
                    conversationFiles.Add(filePath);
                }
            }
        }

        return conversationFiles;
    }

    public async Task DeleteConversationAsync(Guid id)
    {
        var conversationsDir = Path.Combine(_baseDirectory, "conversations");
        if (!Directory.Exists(conversationsDir))
            return;

        var monthDirs = Directory.GetDirectories(conversationsDir, "*", SearchOption.TopDirectoryOnly);
        foreach (var monthDir in monthDirs)
        {
            var conversationDir = Path.Combine(monthDir, id.ToString());
            if (Directory.Exists(conversationDir))
            {
                Directory.Delete(conversationDir, recursive: true);
                return;
            }
        }
    }

    public string GetAttachmentsDirectory(Guid conversationId)
    {
        // Deliberately not GetConversationDirectory: that derives the month
        // folder from today, so a conversation started last month would have its
        // attachments written beside a conversation.md that is not there.
        var conversationDir = FindConversationDirectory(conversationId)
                              ?? GetConversationDirectory(conversationId);

        return Path.Combine(conversationDir, ConversationPaths.AttachmentsFolderName);
    }

    /// <summary>
    /// Locates the folder a conversation already occupies, whichever month it
    /// was filed under. Returns null when it has never been saved.
    /// </summary>
    private string? FindConversationDirectory(Guid id)
    {
        var conversationsDir = Path.Combine(_baseDirectory, "conversations");
        if (!Directory.Exists(conversationsDir))
            return null;

        foreach (var monthDir in Directory.GetDirectories(conversationsDir))
        {
            var candidate = Path.Combine(monthDir, id.ToString());
            if (Directory.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private string GenerateMarkdown(Conversation conversation)
    {
        var sb = new StringBuilder();

        // YAML frontmatter
        sb.AppendLine("---");

        var frontmatter = new
        {
            id = conversation.Id,
            title = conversation.Title,
            created = conversation.CreatedAt.ToString("o"),
            updated = conversation.UpdatedAt.ToString("o"),
            model = conversation.Metadata.ModelName,
            provider = conversation.Metadata.Provider,
            parent_branch = conversation.ParentBranchId,
            branch_point = conversation.BranchPoint,
            project = conversation.ProjectId,
            system_prompt = conversation.SystemPrompt,
            template = conversation.TemplateName,
            tool_groups = conversation.ToolGroups,
            tool_groups_version = conversation.ToolGroupsVersion,
            tags = conversation.Metadata.Tags,
            total_prompt_tokens = conversation.Metadata.TotalPromptTokens,
            total_completion_tokens = conversation.Metadata.TotalCompletionTokens,
            total_cost = conversation.Metadata.TotalCost,
            parameters = new
            {
                temperature = conversation.Metadata.Parameters.Temperature,
                max_tokens = conversation.Metadata.Parameters.MaxTokens,
                top_p = conversation.Metadata.Parameters.TopP
            }
        };

        sb.AppendLine(_yamlSerializer.Serialize(frontmatter).TrimEnd());
        sb.AppendLine("---");
        sb.AppendLine();

        // Title
        sb.AppendLine($"# {conversation.Title}");
        sb.AppendLine();

        // Messages
        var conversationDirectory = Path.GetDirectoryName(conversation.FilePath)
                                    ?? GetConversationDirectory(conversation.Id);

        for (int i = 0; i < conversation.Messages.Count; i++)
        {
            var message = conversation.Messages[i];

            sb.AppendLine(MessageHeader.Format(i + 1, message));

            // A tool exchange carries its call's arguments as well as its
            // result, so the call can be rebuilt when the conversation is resent.
            var body = message.IsToolExchange
                ? ToolExchangeFormat.Write(message)
                : message.Content;

            sb.AppendLine(ConversationPaths.ReduceForStorage(body, conversationDirectory));
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private Conversation ParseMarkdown(string content, string filePath)
    {
        // Split on delimiter lines, not on the substring. A title containing
        // three hyphens - which every attachment-first conversation has, since
        // the title comes from "--- Attached image: ... ---" - used to tear the
        // frontmatter in half and make the conversation permanently unreadable.
        if (!MarkdownDocument.TrySplit(content, out var frontmatterYaml, out var body))
            throw new FormatException("Invalid markdown format: missing frontmatter");

        // Parse frontmatter
        var frontmatter = _yamlDeserializer.Deserialize<Dictionary<string, object>>(frontmatterYaml);

        var conversation = new Conversation
        {
            Id = Guid.Parse(frontmatter["id"].ToString()!),
            Title = frontmatter["title"].ToString()!,
            CreatedAt = DateTime.Parse(frontmatter["created"].ToString()!),
            UpdatedAt = DateTime.Parse(frontmatter["updated"].ToString()!),
            FilePath = filePath
        };

        // Parse metadata
        if (frontmatter.ContainsKey("model"))
            conversation.Metadata.ModelName = frontmatter["model"].ToString()!;

        if (frontmatter.ContainsKey("provider"))
            conversation.Metadata.Provider = frontmatter["provider"].ToString()!;

        if (frontmatter.ContainsKey("parent_branch") && frontmatter["parent_branch"] != null)
        {
            var parentBranchStr = frontmatter["parent_branch"].ToString();
            if (!string.IsNullOrEmpty(parentBranchStr))
                conversation.ParentBranchId = Guid.Parse(parentBranchStr);
        }

        if (frontmatter.ContainsKey("branch_point"))
            conversation.BranchPoint = Convert.ToInt32(frontmatter["branch_point"]);

        if (frontmatter.ContainsKey("system_prompt"))
            conversation.SystemPrompt = frontmatter["system_prompt"]?.ToString() ?? string.Empty;

        if (frontmatter.ContainsKey("template"))
            conversation.TemplateName = frontmatter["template"]?.ToString() ?? string.Empty;

        // Absent from anything saved before tools were chosen per conversation,
        // which leaves the list empty and gets the defaults - not no tools,
        // since an old conversation was saved with all of them.
        if (frontmatter.ContainsKey("tool_groups") && frontmatter["tool_groups"] is List<object> toolGroups)
        {
            conversation.ToolGroups = toolGroups
                .Select(g => g?.ToString() ?? string.Empty)
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .ToList();
        }

        // Absent - and so zero - in anything written before built-in groups
        // became versioned, which is what marks a selection as needing the
        // migration in ToolGroupMigration.
        if (frontmatter.ContainsKey("tool_groups_version"))
            conversation.ToolGroupsVersion = Convert.ToInt32(frontmatter["tool_groups_version"]);

        // Absent from anything saved before projects existed, so it is read only
        // when present and otherwise leaves the conversation unattached.
        if (frontmatter.ContainsKey("project"))
        {
            var raw = frontmatter["project"]?.ToString();
            if (!string.IsNullOrWhiteSpace(raw) && Guid.TryParse(raw, out var projectId))
                conversation.ProjectId = projectId;
        }

        if (frontmatter.ContainsKey("tags") && frontmatter["tags"] is List<object> tags)
            conversation.Metadata.Tags = tags.Select(t => t.ToString()!).ToList();

        // Absent from anything saved before token accounting existed, so both
        // are read only if present and otherwise stay at zero.
        if (frontmatter.ContainsKey("total_prompt_tokens"))
            conversation.Metadata.TotalPromptTokens = Convert.ToInt32(frontmatter["total_prompt_tokens"]);

        if (frontmatter.ContainsKey("total_completion_tokens"))
            conversation.Metadata.TotalCompletionTokens = Convert.ToInt32(frontmatter["total_completion_tokens"]);

        // Left null when absent or blank, so "no provider ever reported a cost"
        // stays distinguishable from "cost nothing".
        if (frontmatter.ContainsKey("total_cost"))
        {
            var raw = frontmatter["total_cost"]?.ToString();
            if (!string.IsNullOrWhiteSpace(raw) &&
                decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var cost))
            {
                conversation.Metadata.TotalCost = cost;
            }
        }

        // Parse parameters
        if (frontmatter.ContainsKey("parameters") && frontmatter["parameters"] is Dictionary<object, object> paramsDict)
        {
            if (paramsDict.ContainsKey("temperature"))
                conversation.Metadata.Parameters.Temperature = Convert.ToDouble(paramsDict["temperature"]);

            if (paramsDict.ContainsKey("max_tokens"))
                conversation.Metadata.Parameters.MaxTokens = Convert.ToInt32(paramsDict["max_tokens"]);

            if (paramsDict.ContainsKey("top_p"))
                conversation.Metadata.Parameters.TopP = Convert.ToDouble(paramsDict["top_p"]);
        }

        // Parse messages from markdown body
        var conversationDirectory = Path.GetDirectoryName(filePath)!;
        var messageBlocks = body.Split(new[] { "## Message " }, StringSplitOptions.RemoveEmptyEntries);

        for (int i = 0; i < messageBlocks.Length; i++)
        {
            var block = messageBlocks[i].Trim();
            if (string.IsNullOrWhiteSpace(block))
                continue;

            // Parse header: "1 (User) - 2026-08-30 10:30:15"
            var lines = block.Split('\n', 2);
            if (lines.Length < 2)
                continue;

            var header = lines[0];
            var messageContent = lines[1].Trim();

            if (!MessageHeader.TryParse(header, out var role, out var timestamp, out var facts))
                continue;

            var resolved = ConversationPaths.ResolveForDisplay(messageContent, conversationDirectory);
            var toolArguments = string.Empty;

            if (role == MessageRole.Tool)
                (toolArguments, resolved) = ToolExchangeFormat.Read(resolved);

            conversation.Messages.Add(new Message
            {
                Role = role,
                Content = resolved,
                ToolName = facts.ToolName,
                ToolCallId = facts.ToolCallId,
                ToolArguments = toolArguments,
                Timestamp = timestamp,
                Index = i,
                Provider = facts.Provider,
                ModelName = facts.ModelName,
                PromptTokens = facts.PromptTokens,
                CompletionTokens = facts.CompletionTokens,
                ReasoningTokens = facts.ReasoningTokens,
                Cost = facts.Cost,
                IsAutoContinue = facts.IsAutoContinue,
                IsCompacted = facts.IsCompacted,
                IsCompactionSummary = facts.IsCompactionSummary
            });
        }

        return conversation;
    }
}
