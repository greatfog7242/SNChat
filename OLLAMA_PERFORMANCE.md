# Ollama, and why it was slow

Investigation of 2026-12-12. Every reply from a local model took the better part
of twenty seconds, including replies to "hello". The model was not the problem
and neither was the card: generation measured **143 tokens a second** on a 3090,
and reading the prompt measured **6,540 a second**. The problem was that SNChat
made Ollama load the model again before almost every answer.

Not to be confused with `OLLAMA_PORT_EXHAUSTION.md`, which is a different
failure with a different cause — that one was an unrelated program eating the
Windows ephemeral port range, and needed no change here.

## What was happening

Ollama's own log, over one session:

```
46 POST "/api/chat"
46 msg="starting llama-server"
```

Forty-six requests, forty-six model loads. Fifteen of them said why outright:

```
msg="reloading model" reason="runner options changed" runner.num_ctx=5234
```

The context window is fixed when a model is **loaded**, not when it is asked a
question. SNChat sent no `num_ctx`, so Ollama sized the window to each request's
prompt — and since every turn's prompt is a slightly different length, every turn
asked for a window the resident runner did not have. The derived sizes over that
session, in order of value:

```
4137, 4196, 4614, 4836, 4847, 4897, 4911,
5225, 5234, 5302, 5377, 5412, 18995, 19038, 20135
```

Fifteen loads, fifteen values, not one repeat. On Windows with CUDA, Ollama
disables `mmap` (`reason=windows_cuda`), so each of those is a full read of the
weights — 8 GiB for an 8B model at q4, 17.6 GiB for a 27B.

Each reload also throws away the prompt cache, which is the second cost and the
less obvious one. Every request began from:

```
srv update: - cache state: 0 prompts, 0.000 MiB
slot operator(): task 0 | cached n_tokens = 0
```

The tool definitions, the system prompt and the whole conversation so far are an
identical prefix from one turn to the next, and llama.cpp will match a prefix for
free. None of that was ever reused.

A typical turn, taken apart:

| | |
|---|---|
| loading the model | **~4.5 s** |
| reading the prompt, 2,946 tokens | 0.49 s |
| writing the answer, 1,692 tokens | 12.0 s |
| | **17.1 s** |

Two other things showed up while looking:

- **`num_predict` was 32768 against a window of about five thousand.** The two
  are counted against the same window, so generation ran off the end of the
  context and had to keep shifting it along. One logged reply took its full
  32,768-token allowance over **fifty-two minutes**. Another request ended
  `stop processing: n_tokens = 5631, truncated = 1` — the prompt was silently cut.
- **Thinking was left on.** Reasoning is generated at the same speed as an answer
  and counted against the same window, and SNChat keeps none of it: the
  deliberation is shown as a progress line while it arrives and then discarded.

## What the app now sends

Ollama takes its settings from two places — the Modelfile a model was built with,
and the options sent with each request — and **the request wins**. A Modelfile
that sets any of these is silently overridden, so this is the only layer that
decides them. Likewise the server-wide `OLLAMA_KEEP_ALIVE` now has no effect
here.

| Option | Value | Why |
|---|---|---|
| `num_ctx` | 32768 | One figure for every request. This is the fix. |
| `keep_alive` | `30m` | Ollama's default of 5 minutes is less than the pause between two questions. |
| `think` | `false` | Generated at answer speed, counted against the window, and discarded. |
| `num_predict` | capped | Never more than the window has left after the prompt. |

All four are in Settings → API Keys, under Ollama, and all four are read per
request — changing one applies to the next answer rather than after a relaunch.

`num_ctx` is 32768 because that is what fits beside a 27B model at q4 on a 24 GB
card. It is one number for every feature on purpose: **a window too large for
your card does not fail, it quietly moves layers onto the CPU and runs several
times slower**, which is the least debuggable outcome available. If your card
cannot hold the window, run a smaller model rather than a smaller window — a
window that cannot hold the question produces an answer about the first part of
it, which is indistinguishable from a complete answer unless something tells you.
SNChat now tells you:

> A request estimated 41200 tokens of context against a window of 32768. The end
> of it will not be read.

`think: false` is refused by older Ollama builds and by models with no reasoning
to suppress. SNChat discovers that by being refused once, remembers it against
that model, and sends the request again without the field.

### Measured after the change

Two calls with the pinned options, the second with a prompt seventy-seven times
longer than the first — the change that used to force a reload:

```
call 1:  load_duration 3.37 s     (cold load)      prompt_eval_count 11
call 2:  load_duration 0.002 s    (still resident) prompt_eval_count 849
```

## The tool definitions, which were most of the prompt

With the filesystem, search, Windows and browser MCP servers all connected,
SNChat used to send all 61 tool definitions with every request, which the app's
own log measures at 13,000–27,000 prompt tokens for a one-line question:

```
Sending request to Ollama: 1 messages, 61 tool(s)
Response complete. Tokens: 26939 in, 1804 out
```

Those were also the requests where Ollama's derived window jumped to the 19–20k
bucket, and they took 23–33 s rather than 12–17. Pinning `num_ctx` made that
prefix cacheable between turns, but it did not make it smaller: a new
conversation still opened having spent most of the window advertising tools the
question might have nothing to do with.

So tools are now chosen per conversation. They are grouped — the built-in ones
by what they do, an MCP server's by the server's own name — and the Tools button
in the toolbar says what the current selection costs and opens a list to change
it. Each group states its own price, because that is what the choice turns on:

```
Image search      1 tool · 120 tokens
Build and Git     7 tools · 1.4k tokens
Chrome DevTools   19 tools · 7.8k tokens
```

A new conversation starts with the built-in groups only. An MCP server's
definitions are opted into, per conversation, or named in
`Tools.DefaultToolGroups` to be on from the start. The choice is saved with the
conversation for the same reason the system prompt is: reopening one should not
quietly change what the model can do.

Two things this also fixed. The context meter and the auto-compaction check
disagreed — the gauge counted tool definitions and the thing acting on it did
not. And compaction will no longer fire on a conversation too short to compact:
it only removes messages, so when the window is full of tool definitions rather
than history there is nothing for it to free, and it would have run every turn
achieving nothing.

## Still worth doing

**Server settings this layer cannot reach.** None are currently set, and
`OLLAMA_FLASH_ATTENTION` being off roughly doubles the KV cache:

```
setx OLLAMA_FLASH_ATTENTION 1
setx OLLAMA_KV_CACHE_TYPE q8_0
setx OLLAMA_NUM_PARALLEL 1
setx OLLAMA_MAX_LOADED_MODELS 1
```

`OLLAMA_NUM_PARALLEL` matters most of the four. Ollama allocates the context
window **once per parallel slot**, so four slots against a 32768-token window is
128k of KV cache rather than 32k — enough on a 24 GB card to push the model's own
layers onto the CPU, with no error anywhere to explain it. SNChat never issues
two chat requests at once except when a subagent is running, so the extra slots
buy nothing.

On Windows these are **user environment variables**, and Ollama reads them once
at startup: set them, then quit Ollama completely from the system tray rather
than closing a terminal. A half-restarted Ollama keeping its old settings is a
confusing hour.

## Checking that it is working

**`ollama ps`** shows what is resident and whether it is wholly on the GPU.
Anything less than `100% GPU` is the slow path, and is almost always either a
model too large for the card or `OLLAMA_NUM_PARALLEL` multiplying the window.

**SNChat's own log**, in `%APPDATA%\SNChat\logs`, now reports what every call
cost:

```
Ollama gemma4:latest answered in 12.5s: 0.0s loading, 2946 prompt token(s)
read at 6069/s, 1692 written at 141/s. num_ctx 32768, num_predict 29822,
thinking off, 0 character(s) of deliberation.
```

Read it in this order:

- **`loading`** above about a second means the model was not resident. With the
  window pinned this should be zero on everything but the first call of a
  session. A figure that keeps reappearing means something else on the machine is
  competing for the GPU, or that `keep_alive` is being cut short by a server
  restart.
- **the two rates** say which half of the turn the time went on. Prompt
  processing runs at hundreds or thousands of tokens a second and generation at
  tens, so a slow turn with a small prompt is a long answer and nothing else.
- **`deliberation`** should be zero unless thinking was asked for. Anything else
  means `think: false` was refused — the refusal is logged just above it — or
  that the model writes its reasoning into the answer regardless.

| What you see | Usually |
|---|---|
| First call slow, rest fast | Normal. The model is being loaded. |
| Every call slow, `loading` near zero | Model split across CPU and GPU. Check `ollama ps`, then `OLLAMA_NUM_PARALLEL`. |
| Every call slow, `loading` high | The model is being evicted between calls — something else is using the GPU, or `num_ctx` is back to 0. |
| A warning about estimated tokens | The question is genuinely too big. Compact the conversation or turn off some tools. |
| Long waits, `deliberation` large | A thinking model that would not take `think: false`. Use one that reasons less. |

## One thing that was not Ollama at all

The window also redrew the reply on **every token**. Assigning `Message.Content`
raises a change notification, and the message card binds it to a
`MarkdownViewer` that re-parses the whole answer and rebuilds its entire document
each time — so at 143 tokens a second the app spent longer re-rendering a reply
than the model spent writing it, and got slower the longer the reply ran. The
answer is now accumulated in a `StringBuilder` and shown ten times a second.

## Where this is implemented

- `SNChat.LLM/Providers/Ollama/OllamaProvider.cs` — `OllamaRuntimeOptions`, the
  fixed options, `CapAnswerToWindow`, the truncation warning, the thinking
  fallback and the per-call log line.
- `SNChat.Core/Models/AppSettings.cs` — `ProviderSettings`, where the defaults
  and the reasoning behind each of them live.
- `SNChat.App/ViewModels/ChatViewModel.cs` — `RenderIntervalMs` and the
  streaming redraw, the tool-group selection, and the compaction guard.
- `SNChat.Core/Tools/ToolGroups.cs` and `ToolRegistry.cs` — the groups and what
  each costs.
- `SNChat.Tests/OllamaRequestOptionsTests.cs` — what goes over the wire.
- `SNChat.Tests/ToolGroupTests.cs` — what a request carries and what it costs.
