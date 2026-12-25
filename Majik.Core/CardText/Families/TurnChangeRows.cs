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
            if (pump.Duration != DurationDef.UntilEndOfTurn || Number(pump.Power) is not { } p
                || Number(pump.Toughness) is not { } t || p == 0 && t == 0) return null;
            (power, toughness) = (p, t);
        }

        if (grant is not null && (grant.Duration != DurationDef.UntilEndOfTurn
            || !grant.Keywords.All(k => k.Value is null && Keywords.Contains(k.Name, StringComparer.Ordinal)))) return null;

        var who = pump?.Who ?? grant!.Who;
        return who is Affected.ThisObject or Affected.Each or Affected.TriggeringPermanent
            || who is Affected.Target { Slot: 0, Distributive: false, JoinedSource: null }
            ? new TurnChange(who, power, toughness, [.. grant?.Keywords.Select(k => k.Name) ?? []])
            : null;
    }

    // "-0" is printed beside a negative number ("-3/-0") and reads as a negated zero, which is zero.
    private static int? Number(QuantityDef quantity) => quantity switch
    {
        QuantityDef.Fixed fixedNumber => fixedNumber.Value,
        QuantityDef.Negated { Inner: QuantityDef.Fixed { Value: 0 } } => 0,
        _ => null,
    };

    /// <summary>What "you may" asks before an effect of this list (CR 603.5); null for any other effect.</summary>
    internal static string? Question(EffectDef effect, IReadOnlyList<Targeting.TargetSpec> targets)
    {
        if (Of(effect) is not { } change) return null;
        var who = change.Who.AskedAbout(targets);
        if (who is null) return null;
        var pt = change.Power == 0 && change.Toughness == 0 ? null : $"{change.Power:+0;-0;+0}/{change.Toughness:+0;-0;+0}";
        var keywords = change.Keywords.Length == 0 ? null : string.Join(" and ", change.Keywords).ToLowerInvariant();
        return $"give {who} " + string.Join(" and ", new[] { pt, keywords }.Where(part => part is not null));
    }
}

/// <summary>What an effect <see cref="TurnChangeRows"/> accepts does, and to what.</summary>
internal sealed record TurnChange(Affected Who, int Power, int Toughness, ImmutableArray<string> Keywords);
