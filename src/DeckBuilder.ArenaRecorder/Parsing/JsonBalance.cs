namespace DeckBuilder.ArenaRecorder.Parsing;

/// <summary>
/// Follows JSON text fed piece by piece and tells when every object and array opened so far
/// has been closed, so a payload pretty-printed over many log lines can be collected whole.
/// It only counts brackets outside strings; it does not validate the JSON.
/// </summary>
public struct JsonBalance
{
    private int _depth;
    private bool _inString;
    private bool _escaped;
    private bool _started;

    /// <summary>The first value has been opened and closed again.</summary>
    public bool IsComplete { get; private set; }

    /// <summary>A closing bracket came without an opening one; the text is not JSON.</summary>
    public bool IsBroken { get; private set; }

    public void Feed(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            if (IsComplete || IsBroken) return;
            if (_inString)
            {
                if (_escaped) _escaped = false;
                else if (c == '\\') _escaped = true;
                else if (c == '"') _inString = false;
                continue;
            }
            switch (c)
            {
                case '"':
                    _inString = true;
                    break;
                case '{' or '[':
                    _depth++;
                    _started = true;
                    break;
                case '}' or ']':
                    _depth--;
                    if (_depth < 0) IsBroken = true;
                    else if (_depth == 0 && _started) IsComplete = true;
                    break;
            }
        }
    }
}
