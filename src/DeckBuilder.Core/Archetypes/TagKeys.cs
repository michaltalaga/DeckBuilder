namespace DeckBuilder.Core.Archetypes;

/// <summary>Tag keys the engine itself refers to (role derivation, mana base). Archetype files may use any tag from tags.yaml.</summary>
public static class TagKeys
{
    public const string RemovalCreature = "removal-creature";
    public const string RemovalFlexible = "removal-flexible";
    public const string BoardWipe = "board-wipe";
    public const string Edict = "edict";
    public const string Burn = "burn";
    public const string Counterspell = "counterspell";
    public const string Bounce = "bounce";
    public const string Evasive = "evasive";
    public const string MassPump = "mass-pump";
    public const string EntersTapped = "enters-tapped";
    public const string DualLand = "dual-land";
    public const string CardDraw = "card-draw";

    public static readonly string[] EngineReferenced =
    [
        RemovalCreature, RemovalFlexible, BoardWipe, Edict, Burn, Counterspell, Bounce, Evasive, MassPump, EntersTapped, DualLand, CardDraw,
    ];
}
