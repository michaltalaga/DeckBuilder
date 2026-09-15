using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Archetypes;

/// <summary>Assigns archetype-independent roles to every card of an index.</summary>
public static class RoleDeriver
{
    public static void Apply(CardIndex index)
    {
        var removalTags = Resolve(index, TagKeys.RemovalCreature, TagKeys.RemovalFlexible, TagKeys.BoardWipe, TagKeys.Edict, TagKeys.Burn);
        var interactionTags = Resolve(index, TagKeys.Counterspell, TagKeys.Bounce);
        index.TryGetTagId(TagKeys.Evasive, out var evasive);
        index.TryGetTagId(TagKeys.MassPump, out var massPump);

        foreach (var card in index.Cards)
        {
            var roles = Role.None;
            if (card.IsLand) roles |= Role.Land;
            if (Colors.Count(card.Produced) >= 2) roles |= Role.ManaFixing;

            var isRemoval = HasAny(card, removalTags);
            if (isRemoval) roles |= Role.Removal;

            if (card.IsCreature && card.EffectiveMv <= 2) roles |= Role.CheapCreature;

            var finisher = (card.IsCreature && card.Power >= 4)
                || (card.IsCreature && card.EffectiveMv >= 5 && evasive >= 0 && card.HasTag(evasive))
                || (massPump >= 0 && card.HasTag(massPump));
            if (finisher) roles |= Role.Finisher;

            var spell = (card.Types & (CardType.Instant | CardType.Sorcery)) != 0;
            if (spell && card.EffectiveMv <= 2 && (isRemoval || HasAny(card, interactionTags))) roles |= Role.CheapInteraction;

            card.Roles = roles;
        }
    }

    private static int[] Resolve(CardIndex index, params string[] keys)
    {
        var ids = new List<int>();
        foreach (var key in keys)
            if (index.TryGetTagId(key, out var id)) ids.Add(id);
        return ids.ToArray();
    }

    private static bool HasAny(Card card, int[] tagIds)
    {
        foreach (var id in tagIds) if (card.HasTag(id)) return true;
        return false;
    }
}
