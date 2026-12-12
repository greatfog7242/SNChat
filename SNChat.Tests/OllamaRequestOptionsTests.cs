using System.Text.Json;
using SNChat.LLM.Providers.Ollama;

namespace SNChat.Tests;

/// <summary>
/// The options sent with every Ollama request, and why each of them is pinned.
///
/// Ollama takes its settings from the Modelfile a model was built with and from
/// the options sent with each request, and the request wins - so this is the
/// only layer that decides them. Before they were pinned, Ollama's own log
/// recorded forty-six chat requests against forty-six model loads: it sizes the
/// context window to each prompt when not told otherwise, and a window is fixed
/// when the model loads, so every turn asked for a different one and paid a
/// reload for it.
/// </summary>
public class OllamaRequestOptionsTests
{
    private static string Serialize(OllamaChatRequest request) =>
        JsonSerializer.Serialize(request);

    [Fact]
    public void Keep_alive_goes_out_with_the_request()
    {
        // Sent per request because the request value beats the server's
        // OLLAMA_KEEP_ALIVE, which therefore has no effect here.
        Assert.Contains("\"keep_alive\":\"30m\"",
            Serialize(new OllamaChatRequest { KeepAlive = "30m" }));
    }

    [Fact]
    public void No_keep_alive_leaves_the_field_out_rather_than_sending_nothing()
    {
        // An empty string is not the same as absent: absent leaves Ollama's
        // five-minute default in place, which is a decision rather than a failure.
        Assert.DoesNotContain("keep_alive",
            Serialize(new OllamaChatRequest { KeepAlive = null }));
    }

    [Fact]
    public void Thinking_is_switched_off_by_sending_the_field_as_false()
    {
        Assert.Contains("\"think\":false",
            Serialize(new OllamaChatRequest { Think = false }));
    }

    [Fact]
    public void Allowing_thinking_omits_the_field_instead_of_sending_true()
    {
        // A model that cannot think rejects the field outright, and one left to
        // itself thinks anyway - so there is never a reason to send true.
        Assert.DoesNotContain("think",
            Serialize(new OllamaChatRequest { Think = null }));
    }

    [Fact]
    public void The_defaults_pin_a_window_and_keep_the_model_loaded()
    {
        var defaults = OllamaRuntimeOptions.Default;

        Assert.Equal(32768, defaults.ContextWindow);
        Assert.Equal("30m", defaults.KeepAlive);
        Assert.False(defaults.Thinking);
    }

    [Fact]
    public void An_answer_may_not_ask_for_more_than_the_window_has_left()
    {
        // num_predict and num_ctx are counted against the same window, so asking
        // for 32768 tokens of answer inside a 32768-token window guarantees
        // generation runs past the end of the context and has to shift it along.
        Assert.Equal(22768, OllamaProvider.CapAnswerToWindow(
            requested: 32768, window: 32768, promptEstimate: 10000));
    }

    [Fact]
    public void An_answer_that_already_fits_is_left_alone()
    {
        Assert.Equal(2048, OllamaProvider.CapAnswerToWindow(
            requested: 2048, window: 32768, promptEstimate: 10000));
    }

    [Fact]
    public void A_prompt_that_has_filled_the_window_still_gets_room_to_reply()
    {
        // The request is in trouble either way at this point - Ollama truncates
        // an over-long prompt silently - but a short answer is more use than a
        // long one spent shifting context to make room for itself.
        Assert.Equal(512, OllamaProvider.CapAnswerToWindow(
            requested: 32768, window: 8192, promptEstimate: 9000));
    }

    [Fact]
    public void An_unset_answer_length_stays_unset()
    {
        // Zero means nothing was configured, which leaves the length to Ollama.
        // Capping it would turn "you decide" into a limit nobody asked for.
        Assert.Null(OllamaProvider.CapAnswerToWindow(
            requested: 0, window: 32768, promptEstimate: 1000));
    }

    [Fact]
    public void Without_a_window_there_is_nothing_to_cap_against()
    {
        Assert.Equal(32768, OllamaProvider.CapAnswerToWindow(
            requested: 32768, window: 0, promptEstimate: 1000));
    }
}
