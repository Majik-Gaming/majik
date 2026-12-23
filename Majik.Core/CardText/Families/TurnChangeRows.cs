using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>The one closed list of the power, toughness and keyword changes that end in cleanup and are proved
/// (CR 613.1f, 613.4c, 514.2). A frame family asks it whether an effect is one of them and adds no list of its own.
/// Anything not named here is refused.</summary>
internal static class TurnChangeRows
{
    /// <summary>The keywords whose granted marker is all the engine needs to honour them.</summary>
    internal static ImmutableArray<string> Keywords { get; } =
    [
        "Deathtouch", "Double strike", "Fear", "First strike", "Flying", "Haste", "Hexproof", "Indestructible", "Intimidate",
        "Lifelink", "Menace", "Reach", "Shroud", "Trample", "Vigilance",
    ];

    /// <summary>A fixed power and toughness change, a grant of <see cref="Keywords"/>, or the two in that order about the
    /// same object or group. Null for any other effect.</summary>
    internal static TurnChange? Of(EffectDef effect)
    {
        var pump = effect as EffectDef.ModifyPt;
        var grant = effect as EffectDef.GrantKeywords;
        if (effect is EffectDef.Sequence { Steps: [EffectDef.ModifyPt first, EffectDef.GrantKeywords second] })
            (pump, grant) = (first, second);
        if (pump is null && grant is null || pump is not null && grant is not null && pump.Who != grant.Who) return null;

        var (power, toughness) = (0, 0);
        if (pump is not null)
        {
            if (pump.Duration != DurationDef.UntilEndOfTurn || pump.Power is not QuantityDef.Fixed p
                || pump.Toughness is not QuantityDef.Fixed t || p.Value == 0 && t.Value == 0) return null;
            (power, toughness) = (p.Value, t.Value);
        }

        if (grant is not null && (grant.Duration != DurationDef.UntilEndOfTurn
            || !grant.Keywords.All(k => k.Value is null && Keywords.Contains(k.Name, StringComparer.Ordinal)))) return null;

        var who = pump?.Who ?? grant!.Who;
        return who is Affected.ThisObject or Affected.Each
            || who is Affected.Target { Slot: 0, Distributive: false, JoinedSource: null }
            ? new TurnChange(who, power, toughness, [.. grant?.Keywords.Select(k => k.Name) ?? []])
            : null;
    }
}

/// <summary>What an effect <see cref="TurnChangeRows"/> accepts does, and to what.</summary>
internal sealed record TurnChange(Affected Who, int Power, int Toughness, ImmutableArray<string> Keywords);
