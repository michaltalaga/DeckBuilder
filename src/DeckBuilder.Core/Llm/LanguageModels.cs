using System.Text.Json;

namespace DeckBuilder.Core.Llm;

/// <summary>Which language model answers and how hard it thinks: the API's "LanguageModel" settings and the CLI's options.</summary>
public class LanguageModelOptions
{
    /// <summary>
    /// Who answers (<see cref="LanguageModels.Providers"/>): claude-code, the Claude Code CLI on this machine on the subscription it is
    /// signed in with; or anthropic, the Anthropic API with an API key.
    /// </summary>
    public string Provider { get; set; } = ClaudeCodeModel.Provider;

    /// <summary>The provider's model; empty: its default (<see cref="ClaudeCodeModel.DefaultModel"/>, <see cref="AnthropicApiModel.DefaultModel"/>).</summary>
    public string Model { get; set; } = "";

    /// <summary>How hard the model thinks before it answers: low, medium, high, xhigh or max.</summary>
    public string Effort { get; set; } = "xhigh";

    /// <summary>The longest one answer may take: at xhigh a deck takes minutes.</summary>
    public int TimeoutSeconds { get; set; } = 1200;

    /// <summary>claude-code: the claude executable, a name on PATH or a full path (e.g. the CLI bundled with the Claude desktop app).</summary>
    public string Command { get; set; } = "claude";

    /// <summary>anthropic: the API key; empty: the ANTHROPIC_API_KEY environment variable.</summary>
    public string ApiKey { get; set; } = "";

    internal TimeSpan Timeout => TimeSpan.FromSeconds(Math.Max(30, TimeoutSeconds));
}

/// <summary>
/// The language models the app can ask, by provider. Another provider is one class that implements <see cref="ILanguageModel"/> from
/// <see cref="LanguageModelOptions"/>, and its line here.
/// </summary>
public static class LanguageModels
{
    private static readonly Dictionary<string, Func<LanguageModelOptions, ILanguageModel>> ByProvider = new(StringComparer.OrdinalIgnoreCase)
    {
        [ClaudeCodeModel.Provider] = options => new ClaudeCodeModel(options),
        [AnthropicApiModel.Provider] = options => new AnthropicApiModel(options),
    };

    public static IReadOnlyCollection<string> Providers => ByProvider.Keys;

    /// <summary>The model the options name; for an unknown provider, one that is unavailable and says why.</summary>
    public static ILanguageModel Create(LanguageModelOptions options)
        => ByProvider.TryGetValue(options.Provider, out var create) ? create(options) : new UnknownProvider(options.Provider);

    private sealed class UnknownProvider(string provider) : ILanguageModel
    {
        public string Name => provider;

        public string? Unavailable => $"unknown language model provider '{provider}': {string.Join(" or ", Providers)}";

        public Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct)
            => throw new LanguageModelException(Unavailable!, fatal: true);
    }
}
