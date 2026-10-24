using System.Text.Json;
using DeckBuilder.Core.Llm;

namespace DeckBuilder.Api.Ai;

/// <summary>
/// The "LanguageModel" settings: the model that answers (<see cref="LanguageModelOptions"/>: provider, model, effort) and the
/// server's own rules for asking it, the same whichever provider answers.
/// </summary>
public sealed class AiOptions : LanguageModelOptions
{
    public const string Section = "LanguageModel";

    public bool Enabled { get; set; } = true;
    /// <summary>Questions asked at the same time; more wait their turn.</summary>
    public int MaxConcurrent { get; set; } = 2;
    /// <summary>Guides and reviews one user may have written per 24 hours (cached answers are free).</summary>
    public int DailyLimit { get; set; } = 30;
}

/// <summary>The language model the settings name (<see cref="LanguageModels"/>), asked a few questions at a time.</summary>
public sealed class AiModel : ILanguageModel
{
    private readonly ILanguageModel _model;
    private readonly bool _enabled;
    private readonly ILogger<AiModel> _logger;
    private readonly SemaphoreSlim _slots;

    public AiModel(Microsoft.Extensions.Options.IOptions<AiOptions> options, ILogger<AiModel> logger)
    {
        _model = LanguageModels.Create(options.Value);
        _enabled = options.Value.Enabled;
        _logger = logger;
        _slots = new SemaphoreSlim(Math.Max(1, options.Value.MaxConcurrent));
        if (_enabled && _model.Unavailable is { } why)
            _logger.LogWarning("Language model {Model}: {Reason}. Building decks and the guide are off", _model.Name, why);
    }

    public string Name => _model.Name;

    public string? Unavailable => _enabled ? _model.Unavailable : "the language model is turned off on this server";

    public async Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct)
    {
        if (Unavailable is { } why) throw new LanguageModelException(why, fatal: true);
        await _slots.WaitAsync(ct);
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var answer = await _model.AskAsync(system, schema, input, ct);
            _logger.LogInformation("{Model} answered in {Seconds:0.0} s", Name, watch.Elapsed.TotalSeconds);
            return answer;
        }
        finally
        {
            _slots.Release();
        }
    }
}
