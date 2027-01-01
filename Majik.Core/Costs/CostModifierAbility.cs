using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Costs;

/// <summary>Facts of this quote only. The spell is read as cast. Direct callers
/// without a GameContext read the position of the game the caster belongs to.</summary>
internal readonly record struct CostModifierContext(
    ICard Spell, Player Caster, ICard Source, Player? ActivePlayer, Layers.Timestamp CopyEffect = default, int X = 0,
    AlternativePriceKeyword? Price = null)
{
    public Player RequireActivePlayer() => ActivePlayer ?? Caster.Game?.Services.Effects.ActivePlayer
        ?? throw new InvalidOperationException($"Pricing {Spell.Name} under {Source.Name} requires the active player.");
}

/// <summary>CR 601.2f. A static ability on the current object. Never retains a game or a player.</summary>
public sealed class CostModifierAbility : IAbility
{
    internal CostModifierAbility(CostModifierDef definition) => Definition = definition;

    public CostModifierDef Definition { get; }

    internal Layers.Timestamp CopyEffect { get; set; }

    internal string? KeywordName => Definition.PrintedKeyword == CostKeyword.None ? null : Definition.PrintedKeyword.ToString();
}
