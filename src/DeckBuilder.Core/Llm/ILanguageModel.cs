using System.Text.Json;

namespace DeckBuilder.Core.Llm;

/// <summary>
/// A language model that answers one structured question: a system prompt, a JSON Schema for the answer and the input text in, the
/// answer as JSON that follows the schema out. The deck designer, the API and the CLI ask through this; only the providers
/// (<see cref="LanguageModels"/>) know which model or tool answers.
/// </summary>
public interface ILanguageModel
{
    /// <summary>Provider, model and effort ("claude-code/opus/xhigh"), part of every cache key: another one writes another answer.</summary>
    string Name { get; }

    /// <summary>Why no question can be asked (the CLI is not installed, there is no API key); null when questions can be asked.</summary>
    string? Unavailable { get; }

    bool Available => Unavailable is null;

    /// <summary>The answer to one question: a JSON object that follows <paramref name="schema"/>.</summary>
    /// <exception cref="LanguageModelException">No answer came; a <see cref="LanguageModelException.Fatal"/> one stops the whole run.</exception>
    Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct);
}

/// <summary>A question the model did not answer. <see cref="Fatal"/> failures (not set up, not signed in, a bad key, no credit) stop the whole run.</summary>
public sealed class LanguageModelException(string message, bool fatal) : Exception(message)
{
    public bool Fatal { get; } = fatal;
}
