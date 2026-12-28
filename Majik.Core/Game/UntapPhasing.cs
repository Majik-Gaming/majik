using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Game;

/// <summary>CR 502.1, 702.26a,n,p. Choose both directions on the pre-untap battlefield.</summary>
internal static class UntapPhasing
{
    internal const string Keyword = "Phasing";

    // Returns the number of retained entries examined.
    internal static int Apply(Player active, IReadOnlyList<Player> seats, IReadOnlySet<Guid>? departedReturnSeats,
        ContinuousEffectsService? effects)
    {
        var addedPhasing = CouldAddPhasing(effects);
        List<Permanent>? outgoing = null;
        List<Permanent>? incoming = null;
        var inspected = 0;

        for (var seat = 0; seat < seats.Count; seat++)
        {
            var player = seats[seat];
            var battlefield = player.Zones.Battlefield;
            var isActive = ReferenceEquals(player, active);
            if (!isActive && battlefield is Zone { MayHoldPhasedOutCards: false }) continue;

            // CR 702.26d,n: control may have changed while the root was away.
            var cards = battlefield.RetainedCardsView;
            inspected += cards.Count;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Permanent permanent) continue;
                if (permanent.Phasing is { } status)
                {
                    // CR 610.4a: when "phased out until" is represented, exclude it here.
                    if (status.IndirectRoot is null
                        && (status.ReturnControllerId == active.Id
                            || departedReturnSeats?.Contains(status.ReturnControllerId) == true))
                        (incoming ??= []).Add(permanent);
                }
                else if (isActive && permanent.IsPresentOnBattlefield
                    && (addedPhasing || permanent.MayHavePrintedKeyword(Keyword))
                    && LiveRead.HasSettledKeyword(permanent, Keyword))
                {
                    (outgoing ??= []).Add(permanent);
                }
            }
        }

        if (outgoing is not null || incoming is not null)
            PhaseGroups.Apply((IReadOnlyList<Permanent>?)outgoing ?? [], (IReadOnlyList<Permanent>?)incoming ?? []);
        // CR 702.145c,f. It may have become day or night meanwhile. The wrong face turns at once, not with the
        // next state-based actions: those come after the upkeep's abilities have triggered.
        if (incoming is not null && active.Game is { } game) Keywords.DayboundNightbound.Reconcile(game);
        return inspected;
    }

    internal static bool AnyBattlefieldMayHoldPhasedOutCards(IReadOnlyList<Player> seats)
    {
        for (var i = 0; i < seats.Count; i++)
            if (seats[i].Zones.Battlefield is not Zone { MayHoldPhasedOutCards: false }) return true;
        return false;
    }

    // Grants and copy overlays are in the layers. Read a layer result only
    // when that result could contain phasing.
    private static bool CouldAddPhasing(ContinuousEffectsService? effects)
    {
        if (effects is null) return false;
        var registered = effects.RegisteredEffects;
        for (var i = 0; i < registered.Count; i++)
        {
            var effect = registered[i];
            // The stored snapshot is enough to screen a copy, including a
            // flipped copy whose selected layer definition would be rebuilt.
            if (effect is DefinedEffect { Layer: Layer.Copy, Copy.ActiveValues.Spec: { } copy })
            {
                if (CouldCopyPhasing(copy)) return true;
                continue;
            }

            var definition = effect is IDefinedEffect defined ? defined.Def : effect.PaymentDefinition;
            if (definition is null) continue;
            foreach (var part in definition.Parts)
            {
                if (part is LayerPart.Copy { Spec: var spec } && CouldCopyPhasing(spec)) return true;
                if (part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant })
                    foreach (var ability in grant.Added)
                        if (ability is AbilityDef.Keyword { Name: var name }
                            && string.Equals(name, Keyword, StringComparison.OrdinalIgnoreCase))
                            return true;
            }
        }
        return false;
    }

    private static bool CouldCopyPhasing(CopySpec copy)
    {
        if (copy.Values.HasKeyword(Keyword)) return true;
        if (copy.Faces is not { IsFlip: true } faces) return false;
        foreach (var face in faces.Definition.Faces)
            foreach (var ability in face.Abilities)
                if (ability is PrintedTransformCreatureFaces.PrintedMarker { Printed.Name: var name }
                    && string.Equals(name, Keyword, StringComparison.OrdinalIgnoreCase))
                    return true;
        return false;
    }
}
