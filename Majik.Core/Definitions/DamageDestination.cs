using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public enum DamageDestinationKind { Self, Attached, You, Source, SourceController, RecipientController, Target, ChosenPermanent }

/// <summary>The other recipient of the same damage event (CR 614.9).</summary>
public sealed record DamageDestination(DamageDestinationKind Kind, int Slot = 0)
{
    internal object? Find(DamageIntent hit, in DamageMatchBindings bindings, object? bound) => Kind switch
    {
        DamageDestinationKind.You => bindings.You,
        DamageDestinationKind.Source => DamageMatch.SourceReference(hit) is { } source
            && (hit.SourceInfo?.Source ?? hit.Source) is Permanent dealer && dealer.Ref == source ? dealer : null,
        DamageDestinationKind.SourceController => hit.SourceController,
        DamageDestinationKind.RecipientController => hit.RecipientController,
        DamageDestinationKind.Attached => bindings.Anchor?.AttachedTo,
        DamageDestinationKind.Self => bindings.Anchor is { } anchor && anchor.Ref == bindings.Self ? anchor : null,
        DamageDestinationKind.Target or DamageDestinationKind.ChosenPermanent => bound,
        _ => null,
    };

    internal DamageIntent? Redirect(DamageIntent hit, in DamageMatchBindings bindings, TrackedObject? permanent, Player? player)
    {
        var target = Find(hit, bindings, permanent is { IsGone: false } ? permanent.Card : player);
        if (target is Player { IsInGame: true } or Permanent { IsPresentOnBattlefield: true }
            && DamageFunnel.IntentFor(target, hit.Amount, hit.Source, hit.IsCombatDamage, hit.SourceInfo) is { } redirected
            && (Kind != DamageDestinationKind.ChosenPermanent || redirected.TargetCreature is not null
                || redirected.TargetPlaneswalker is not null))
            return hit with
            {
                TargetPlayer = redirected.TargetPlayer,
                TargetCreature = redirected.TargetCreature,
                TargetPlaneswalker = redirected.TargetPlaneswalker,
                TargetBattle = redirected.TargetBattle,
            };
        return null;
    }

    internal string SourceIn() => $"new DamageDestination(DamageDestinationKind.{Kind}, {CardText.DefinitionLiterals.Number(Slot)})";
}
