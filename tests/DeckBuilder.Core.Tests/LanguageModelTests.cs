using System.Net;
using System.Text;
using System.Text.Json;
using DeckBuilder.Core.Llm;

namespace DeckBuilder.Core.Tests;

public class LanguageModelsTests
{
    [Fact]
    public void TheSettingsPickTheProvider()
    {
        Assert.IsType<ClaudeCodeModel>(LanguageModels.Create(new LanguageModelOptions()));
        Assert.IsType<AnthropicApiModel>(LanguageModels.Create(new LanguageModelOptions { Provider = "Anthropic", ApiKey = "test-key" }));
        var unknown = LanguageModels.Create(new LanguageModelOptions { Provider = "gpt" });
        Assert.Equal("unknown language model provider 'gpt': claude-code or anthropic", unknown.Unavailable);
        Assert.False(unknown.Available);
    }

    [Fact]
    public void ModelsThinkAtXhighUnlessToldOtherwise()
    {
        Assert.Equal("xhigh", new LanguageModelOptions().Effort);
        Assert.Equal("anthropic/claude-opus-5-5/xhigh", new AnthropicApiModel(new LanguageModelOptions { ApiKey = "test-key" }).Name);
        Assert.Equal("anthropic/claude-sonnet-5-5/high", new AnthropicApiModel(new LanguageModelOptions { Model = "claude-sonnet-5-5", Effort = "high", ApiKey = "test-key" }).Name);
    }
}

public class ClaudeCodeModelTests
{
    [Fact]
    public void ReadsTheStructuredAnswer()
    {
        var answer = ClaudeCodeModel.Parse("""{"type":"result","is_error":false,"result":"","structured_output":{"cards":[]}}""", "");
        Assert.Equal(JsonValueKind.Array, answer.GetProperty("cards").ValueKind);
    }

    [Fact]
    public void FallsBackToJsonInTheResultText()
    {
        var answer = ClaudeCodeModel.Parse("""{"type":"result","is_error":false,"result":"```json\n{\"cards\":[{\"name\":\"Opt\"}]}\n```"}""", "");
        Assert.Equal("Opt", answer.GetProperty("cards")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void SignInAndUsageErrorsAreFatal()
    {
        var auth = Assert.Throws<LanguageModelException>(() => ClaudeCodeModel.Parse("""{"is_error":true,"result":"Failed to authenticate: OAuth session expired and could not be refreshed"}""", ""));
        Assert.True(auth.Fatal);
        var other = Assert.Throws<LanguageModelException>(() => ClaudeCodeModel.Parse("""{"is_error":true,"result":"Overloaded"}""", ""));
        Assert.False(other.Fatal);
        Assert.False(Assert.Throws<LanguageModelException>(() => ClaudeCodeModel.Parse("not json", "boom")).Fatal);
    }

    [Fact]
    public async Task WithoutTheCliNothingIsAsked()
    {
        ILanguageModel model = new ClaudeCodeModel(new LanguageModelOptions { Command = Path.Combine(Path.GetTempPath(), "no-such-folder", "claude") });
        Assert.False(model.Available);
        Assert.Contains("was not found", model.Unavailable);
        Assert.True((await Assert.ThrowsAsync<LanguageModelException>(() => model.AskAsync("system", "{}", "input", CancellationToken.None))).Fatal);
        Assert.Equal("claude-code/opus/xhigh", model.Name);
    }
}

public class AnthropicApiModelTests
{
    private const string Schema = """{"type":"object","properties":{"cards":{"type":"array","items":{"type":"string","enum":["c1","c2"]}}},"required":["cards"],"additionalProperties":false}""";

    private static AnthropicApiModel Model(FakeAnthropicApi api) => new(new LanguageModelOptions { Provider = "anthropic", ApiKey = "test-key" }, new HttpClient(api));

    [Fact]
    public async Task AsksForAnAnswerThatFollowsTheSchemaAtTheEffortSet()
    {
        var api = new FakeAnthropicApi(_ => FakeAnthropicApi.Stream(["""{"cards":""", """["c1","c2"]}"""]));

        var answer = await Model(api).AskAsync("the system prompt", Schema, "the cards", CancellationToken.None);

        Assert.Equal(["c1", "c2"], answer.GetProperty("cards").EnumerateArray().Select(c => c.GetString()));
        var request = Assert.Single(api.Requests);
        Assert.EndsWith("/v1/messages", request.Path);
        Assert.Equal("Bearer test-key", request.Headers["authorization"]);
        Assert.Contains("server-side-fallback-2026-07-01", request.Headers["anthropic-beta"]);
        var body = request.Body;
        Assert.Equal("claude-opus-5-5", body.GetProperty("model").GetString());
        Assert.True(body.GetProperty("stream").GetBoolean());
        Assert.Equal(AnthropicApiModel.MaxTokens, body.GetProperty("max_tokens").GetInt32());
        Assert.Equal("the system prompt", FakeAnthropicApi.Text(body.GetProperty("system")));
        var message = Assert.Single(body.GetProperty("messages").EnumerateArray());
        Assert.Equal("user", message.GetProperty("role").GetString());
        Assert.Equal("the cards", FakeAnthropicApi.Text(message.GetProperty("content")));
        Assert.Equal("adaptive", body.GetProperty("thinking").GetProperty("type").GetString());
        var output = body.GetProperty("output_config");
        Assert.Equal("xhigh", output.GetProperty("effort").GetString());
        Assert.Equal("json_schema", output.GetProperty("format").GetProperty("type").GetString());
        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(Schema).RootElement, output.GetProperty("format").GetProperty("schema")));
        Assert.Equal("default", body.GetProperty("fallbacks").GetString());
    }

    [Theory]
    [InlineData("refusal", "", "the model declined to answer")]
    [InlineData("max_tokens", """{"cards":["c1",""", "the answer did not fit")]
    [InlineData("end_turn", "The deck: c1 and c2.", "the answer is not JSON")]
    public async Task AnAnswerThatStopsShortIsNone(string stopReason, string text, string why)
    {
        var api = new FakeAnthropicApi(_ => FakeAnthropicApi.Stream(text.Length > 0 ? [text] : [], stopReason));
        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Model(api).AskAsync("system", Schema, "input", CancellationToken.None));
        Assert.StartsWith(why, e.Message);
        Assert.False(e.Fatal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "authentication_error", true)]
    [InlineData(HttpStatusCode.NotFound, "not_found_error", true)]
    [InlineData(HttpStatusCode.BadRequest, "invalid_request_error", false)]
    public async Task ErrorsSayWhatTheApiSaid(HttpStatusCode status, string type, bool fatal)
    {
        var api = new FakeAnthropicApi(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent($$"""{"type":"error","error":{"type":"{{type}}","message":"the API's own words"},"request_id":"req_test"}""", Encoding.UTF8, "application/json"),
        });
        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Model(api).AskAsync("system", Schema, "input", CancellationToken.None));
        Assert.Equal($"the Anthropic API answered {(int)status}: the API's own words", e.Message);
        Assert.Equal(fatal, e.Fatal);
        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task TheKeyComesFromTheSettingsOrTheEnvironment()
    {
        Assert.Null(new AnthropicApiModel(new LanguageModelOptions { ApiKey = "test-key" }).Unavailable);
        var model = new AnthropicApiModel(new LanguageModelOptions());
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
        {
            Assert.Null(model.Unavailable);
            return;
        }
        Assert.Contains("ANTHROPIC_API_KEY", model.Unavailable);
        Assert.True((await Assert.ThrowsAsync<LanguageModelException>(() => model.AskAsync("system", Schema, "input", CancellationToken.None))).Fatal);
    }

    [AnthropicKeyFact]
    public async Task AnswersForRealWithAKey()
    {
        var model = new AnthropicApiModel(new LanguageModelOptions { Effort = "low" });
        var answer = await model.AskAsync(
            "You answer questions about Magic: The Gathering cards.",
            """{"type":"object","properties":{"land":{"type":"boolean"}},"required":["land"],"additionalProperties":false}""",
            "Is Island a land card?",
            CancellationToken.None);
        Assert.True(answer.GetProperty("land").GetBoolean());
    }
}

/// <summary>A test that calls the Anthropic API for real (a few tokens at low effort): skipped unless ANTHROPIC_API_KEY is set.</summary>
public sealed class AnthropicKeyFactAttribute : FactAttribute
{
    public AnthropicKeyFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY"))) Skip = "ANTHROPIC_API_KEY is not set.";
    }
}

/// <summary>The Anthropic API as the tests play it: every request recorded, every answer from a function of the request.</summary>
public sealed class FakeAnthropicApi(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public sealed record Request(string Path, IReadOnlyDictionary<string, string> Headers, JsonElement Body);

    public List<Request> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(ct);
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value));
        Requests.Add(new Request(request.RequestUri!.AbsolutePath, headers, JsonDocument.Parse(body).RootElement.Clone()));
        return answer(request);
    }

    /// <summary>A streamed message as server-sent events: a thinking block, the text in the pieces given, then the stop reason.</summary>
    public static HttpResponseMessage Stream(IReadOnlyList<string> text, string stopReason = "end_turn")
    {
        var events = new StringBuilder();
        void Event(string type, string data) => events.Append("event: ").Append(type).Append("\ndata: ").Append(data).Append("\n\n");
        Event("message_start", """{"type":"message_start","message":{"id":"msg_test","type":"message","role":"assistant","model":"claude-opus-5-5","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":20,"output_tokens":1}}}""");
        Event("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":"","signature":""}}""");
        Event("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"sig"}}""");
        Event("content_block_stop", """{"type":"content_block_stop","index":0}""");
        if (text.Count > 0)
        {
            Event("content_block_start", """{"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}""");
            foreach (var piece in text)
                Event("content_block_delta", $$$"""{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":{{{JsonSerializer.Serialize(piece)}}}}}""");
            Event("content_block_stop", """{"type":"content_block_stop","index":1}""");
        }
        Event("message_delta", $$$"""{"type":"message_delta","delta":{"stop_reason":"{{{stopReason}}}","stop_sequence":null},"usage":{"output_tokens":30}}""");
        Event("message_stop", """{"type":"message_stop"}""");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(events.ToString(), Encoding.UTF8, "text/event-stream") };
    }

    /// <summary>The text of a system prompt or message content, sent as a string or as text blocks.</summary>
    public static string Text(JsonElement content)
        => content.ValueKind == JsonValueKind.String
            ? content.GetString() ?? ""
            : string.Concat(content.EnumerateArray().Select(b => b.TryGetProperty("text", out var t) ? t.GetString() : ""));
}
