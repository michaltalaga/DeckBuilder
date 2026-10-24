using System.Net;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace DeckBuilder.Core.Llm;

/// <summary>
/// Claude through the Anthropic API (the Messages API) with an API key: adaptive thinking at the effort set, structured outputs that
/// hold the answer to the schema, and the answer streamed, which keeps a long answer clear of HTTP timeouts. A question the model's
/// safety classifiers decline goes to the model Anthropic recommends for it (server-side fallback).
/// </summary>
public sealed class AnthropicApiModel : ILanguageModel
{
    public const string Provider = "anthropic";
    public const string DefaultModel = "claude-opus-5-5";

    /// <summary>Room for thinking at a high effort and for the longest answer (a deck with a reason for every card).</summary>
    public const int MaxTokens = 64_000;

    private const string FallbackBeta = "server-side-fallback-2026-07-01";

    private readonly AnthropicClient? _client;
    private readonly string _model;
    private readonly string _effort;
    private readonly TimeSpan _timeout;

    /// <param name="http">The HTTP client requests go through; null: the SDK's own.</param>
    public AnthropicApiModel(LanguageModelOptions options, HttpClient? http = null)
    {
        _model = options.Model is { Length: > 0 } model ? model : DefaultModel;
        _effort = options.Effort;
        _timeout = options.Timeout;
        var key = options.ApiKey is { Length: > 0 } configured ? configured : Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) return;
        _client = http is null
            ? new AnthropicClient { ApiKey = key, Timeout = _timeout }
            : new AnthropicClient { ApiKey = key, Timeout = _timeout, HttpClient = http };
    }

    public string Name => $"{Provider}/{_model}/{_effort}";

    public string? Unavailable => _client is null ? "no Anthropic API key: set the ApiKey setting or the ANTHROPIC_API_KEY environment variable" : null;

    public async Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct)
    {
        if (_client is null) throw new LanguageModelException(Unavailable!, fatal: true);
        var parameters = new MessageCreateParams
        {
            Model = _model,
            MaxTokens = MaxTokens,
            System = system,
            Messages = [new BetaUserMessageParam { Content = input }],
            Thinking = new BetaThinkingConfigAdaptive(),
            OutputConfig = new BetaOutputConfig { Effort = _effort, Format = new BetaJsonOutputFormat { Schema = SchemaOf(schema) } },
            Fallbacks = new Default(),
            Betas = [FallbackBeta],
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);
        BetaMessage message;
        try
        {
            message = await _client.Beta.Messages.CreateStreaming(parameters, timeout.Token).Aggregate();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new LanguageModelException($"no answer within {_timeout.TotalMinutes:0} minutes", fatal: false);
        }
        catch (AnthropicUnauthorizedException e)
        {
            throw Failed(e, fatal: true); // the key is wrong
        }
        catch (AnthropicForbiddenException e)
        {
            throw Failed(e, fatal: true); // the key may not do this
        }
        catch (AnthropicNotFoundException e)
        {
            throw Failed(e, fatal: true); // no such model for this key
        }
        catch (AnthropicApiException e)
        {
            throw Failed(e, fatal: e.StatusCode == HttpStatusCode.PaymentRequired); // no credit; else this question only (the SDK retried 429s and 5xx)
        }
        catch (AnthropicException e)
        {
            throw new LanguageModelException("the Anthropic API could not be reached: " + e.Message, fatal: false);
        }
        return Read(message);
    }

    /// <summary>The answer in a message: its text, JSON that follows the schema, unless the model stopped short of it.</summary>
    private static JsonElement Read(BetaMessage message)
    {
        var stop = message.StopReason?.Raw();
        if (stop == "refusal")
            throw new LanguageModelException("the model declined to answer" + (message.StopDetails?.Explanation is { Length: > 0 } why ? ": " + why : ""), fatal: false);
        if (stop == "max_tokens") throw new LanguageModelException($"the answer did not fit in {MaxTokens} tokens", fatal: false);
        if (stop == "model_context_window_exceeded") throw new LanguageModelException("the question is longer than the model can read", fatal: false);
        // After a fallback mid-answer the next model goes on with the text, so the text blocks together are the answer.
        var text = string.Concat(message.Content.Select(block => block.TryPickText(out var t) ? t.Text : ""));
        try
        {
            using var answer = JsonDocument.Parse(text);
            if (answer.RootElement.ValueKind == JsonValueKind.Object) return answer.RootElement.Clone();
        }
        catch (JsonException)
        {
        }
        throw new LanguageModelException("the answer is not JSON: " + (text.Length > 300 ? text[..300] : text), fatal: false);
    }

    private static Dictionary<string, JsonElement> SchemaOf(string schema)
    {
        using var doc = JsonDocument.Parse(schema);
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    /// <summary>The API's own message for an error ({"error":{"message":…}}), with its status code.</summary>
    private static LanguageModelException Failed(AnthropicApiException e, bool fatal)
    {
        var message = e.Message;
        try
        {
            using var body = JsonDocument.Parse(e.ResponseBody ?? "");
            if (body.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("message", out var text) && text.GetString() is { Length: > 0 } m)
                message = m;
        }
        catch (JsonException)
        {
        }
        return new LanguageModelException($"the Anthropic API answered {(int)e.StatusCode}: {message}", fatal);
    }
}
