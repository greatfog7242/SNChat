using System.Text.Json;
using System.Text.Json.Serialization;

namespace SNChat.LLM.Providers.Ollama;

// Ollama Chat Request
public class OllamaChatRequest
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("messages")]
    public List<OllamaMessage> Messages { get; set; } = new();

    [JsonPropertyName("stream")]
    public bool Stream { get; set; } = true;

    [JsonPropertyName("options")]
    public OllamaOptions? Options { get; set; }

    /// <summary>
    /// How long Ollama holds the model in memory after answering. Sent per
    /// request because the request value beats the server's OLLAMA_KEEP_ALIVE,
    /// and because the default of five minutes is shorter than the pause between
    /// two questions - which cost a full reload of the weights each time.
    /// </summary>
    [JsonPropertyName("keep_alive")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KeepAlive { get; set; }

    /// <summary>
    /// Whether a thinking-capable model should reason before answering.
    ///
    /// Omitted rather than sent as true when thinking is wanted, because a model
    /// that cannot think rejects the field outright and the default is to think
    /// anyway. So this is only ever false, or absent.
    /// </summary>
    [JsonPropertyName("think")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Think { get; set; }

    [JsonPropertyName("tools")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OllamaTool>? Tools { get; set; }
}

public class OllamaMessage
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// Reasoning emitted by thinking-capable models, which Ollama returns
    /// separately from the answer. A model can spend a long stretch filling only
    /// this field while content stays empty; without reading it there is nothing
    /// to show for that time and a working model is indistinguishable from a
    /// hung one. Never persisted into the conversation - it is progress, not
    /// part of the reply.
    /// </summary>
    [JsonPropertyName("thinking")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Thinking { get; set; }

    [JsonPropertyName("tool_calls")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OllamaToolCall>? ToolCalls { get; set; }

    /// <summary>Set on role="tool" messages to tie a result to its call.</summary>
    [JsonPropertyName("tool_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolName { get; set; }

    /// <summary>
    /// Base64-encoded images for vision-capable models. Ollama takes these on the
    /// message rather than inline in the content.
    /// </summary>
    [JsonPropertyName("images")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Images { get; set; }
}

// Tool definitions sent to Ollama (OpenAI-compatible shape).
public class OllamaTool
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "function";

    [JsonPropertyName("function")]
    public OllamaFunction Function { get; set; } = new();
}

public class OllamaFunction
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("parameters")]
    public object Parameters { get; set; } = new();
}

public class OllamaToolCall
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("function")]
    public OllamaToolCallFunction Function { get; set; } = new();
}

public class OllamaToolCallFunction
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Ollama returns this as a JSON object, unlike OpenAI which sends a
    /// JSON-encoded string, so it is captured as a raw element and unpacked.
    /// </summary>
    [JsonPropertyName("arguments")]
    public JsonElement Arguments { get; set; }
}

public class OllamaOptions
{
    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("num_predict")]
    public int? NumPredict { get; set; }

    /// <summary>
    /// How much context to serve the model with. Omitted when unset, which
    /// leaves Ollama to size it - so this is null rather than 0, because 0 is a
    /// value Ollama would try to honour.
    /// </summary>
    [JsonPropertyName("num_ctx")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NumCtx { get; set; }

    [JsonPropertyName("top_p")]
    public double? TopP { get; set; }

    [JsonPropertyName("frequency_penalty")]
    public double? FrequencyPenalty { get; set; }

    [JsonPropertyName("presence_penalty")]
    public double? PresencePenalty { get; set; }

    [JsonPropertyName("stop")]
    public List<string>? Stop { get; set; }
}

// Ollama Chat Response (Streaming)
public class OllamaChatResponse
{
    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("created_at")]
    public DateTime? CreatedAt { get; set; }

    [JsonPropertyName("message")]
    public OllamaMessage? Message { get; set; }

    [JsonPropertyName("done")]
    public bool Done { get; set; }

    [JsonPropertyName("total_duration")]
    public long? TotalDuration { get; set; }

    /// <summary>
    /// Nanoseconds spent getting the model into memory. Read because it is the
    /// one number that separates the three completely different answers to "why
    /// did that take twenty seconds": anything above about a second means the
    /// model was not resident and the weights were read off disk again. With
    /// num_ctx pinned that should be zero on all but the first call of a session.
    /// </summary>
    [JsonPropertyName("load_duration")]
    public long? LoadDuration { get; set; }

    [JsonPropertyName("prompt_eval_count")]
    public int? PromptEvalCount { get; set; }

    /// <summary>Nanoseconds spent reading the prompt, which gives its rate.</summary>
    [JsonPropertyName("prompt_eval_duration")]
    public long? PromptEvalDuration { get; set; }

    [JsonPropertyName("eval_count")]
    public int? EvalCount { get; set; }

    /// <summary>Nanoseconds spent writing the answer, which gives its rate.</summary>
    [JsonPropertyName("eval_duration")]
    public long? EvalDuration { get; set; }
}

// Ollama Models List Response
public class OllamaModelsResponse
{
    [JsonPropertyName("models")]
    public List<OllamaModelInfo> Models { get; set; } = new();
}

public class OllamaModelInfo
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("details")]
    public OllamaModelDetails? Details { get; set; }
}

public class OllamaModelDetails
{
    [JsonPropertyName("parameter_size")]
    public string? ParameterSize { get; set; }

    [JsonPropertyName("quantization_level")]
    public string? QuantizationLevel { get; set; }
}

/// <summary>
/// What /api/show reports about one model. Only the context length is read; the
/// rest of the response is large and of no use here.
/// </summary>
public class OllamaShowResponse
{
    /// <summary>
    /// Architecture-specific facts, keyed like "qwen35.context_length" or
    /// "llama.context_length". The prefix varies per model family, which is why
    /// this is read as a loose dictionary rather than typed fields.
    /// </summary>
    [JsonPropertyName("model_info")]
    public Dictionary<string, JsonElement>? ModelInfo { get; set; }

    /// <summary>
    /// The model's context length, or 0 when the response does not carry one.
    /// Found by suffix so that a family this was never tested against still works.
    /// </summary>
    public long ContextLength
    {
        get
        {
            if (ModelInfo == null)
                return 0;

            foreach (var (key, value) in ModelInfo)
            {
                if (!key.EndsWith(".context_length", StringComparison.Ordinal))
                    continue;

                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var length))
                    return length;
            }

            return 0;
        }
    }
}
