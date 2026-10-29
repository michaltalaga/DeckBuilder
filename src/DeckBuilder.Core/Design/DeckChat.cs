namespace DeckBuilder.Core.Design;

/// <summary>
/// A message of a conversation about a deck: the player's (<see cref="Player"/>), or Claude's with the changes it proposed in it and
/// whether the player made each.
/// </summary>
public sealed record ChatTurn(bool Player, string Text, IReadOnlyList<ProposedChange> Proposed);

/// <summary>
/// A change Claude proposed earlier, in a conversation or a round of suggestions, by card name: copies brought in, copies taken out,
/// whether the player made it, and the player's comment on it (empty: none).
/// </summary>
public sealed record ProposedChange(string Card, int Copies, IReadOnlyList<(string Card, int Copies)> Out, bool Made, string Comment = "");

/// <summary>
/// Claude's reply in a conversation about a deck: its text, cards named as [[Card Name]], and the changes it proposes, every one checked
/// as Suggest's are. None of them is made: the player makes each one.
/// </summary>
public sealed class ChatReply
{
    public required string Text { get; init; }
    public required IReadOnlyList<DeckChange> Changes { get; init; }
    /// <summary>Slots the deck had free.</summary>
    public required int Free { get; init; }
    /// <summary>Changes that could not be made, with why, in English.</summary>
    public required IReadOnlyList<string> Dropped { get; init; }
    public required int Calls { get; init; }
}
