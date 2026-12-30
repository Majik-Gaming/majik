using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>Which recipient a damage-doubling replacement covers (CR 120.1).</summary>
public enum DoubledDamageRecipient { Any, Opponent, OpponentOrTheirPermanent, You, ThisPermanent, Player }

/// <summary>CR 614.1a and 608.2h. Doubles damage selected by the source's current or last-known
/// characteristics and controller, with a separate recipient and combat restriction.</summary>
public sealed record DamageDoubledDef(ObjectFilter Sources, DoubledDamageRecipient Recipients, bool CombatOnly = false, bool SelfOnly = false) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        if (!Supports(Sources) || !Enum.IsDefined(Recipients))
            throw new NotSupportedException("Unsupported source or recipient for a damage multiplier.");
        var source = (Permanent)context.Card;
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new DamageDoubleReplacement(intent =>
            source.IsPresentOnBattlefield && source.HasAttachedAbility(ability) && source.Controller is { } you
            && (!CombatOnly || intent.IsCombatDamage)
            && (!SelfOnly || ReferenceEquals(intent.Source, source)
                && (intent.SourceInfo?.Object is not { } id || id == source.Ref))
            && Matches(Sources, intent, you) && Receives(intent, source, you), source, NeedsCreature(Sources)));
    }

    internal static bool Supports(ObjectFilter filter) => filter switch
    {
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasColor
            or ObjectFilter.ControlledByYou => true,
        ObjectFilter.And(var left, var right) => Supports(left) && Supports(right),
        ObjectFilter.Or(var left, var right) => Supports(left) && Supports(right),
        _ => false,
    };

    private static bool NeedsCreature(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature } => true,
        ObjectFilter.And(var left, var right) => NeedsCreature(left) || NeedsCreature(right),
        _ => false,
    };

    private static bool Matches(ObjectFilter filter, DamageIntent intent, Player you)
    {
        var qualities = (object?)intent.SourceInfo ?? intent.Source;
        return filter switch
        {
            ObjectFilter.AnyObject => true,
            ObjectFilter.ControlledByYou => ReferenceEquals(intent.SourceController, you),
            ObjectFilter.HasCardType { Type: CardType.Creature } => intent.SourceIsCreature,
            // CR 109.2, 112.1. "An instant or sorcery spell" is one on the stack, not the card in another zone.
            ObjectFilter.HasCardType { Type: CardType.Instant or CardType.Sorcery } when !intent.SourceIsSpell => false,
            ObjectFilter.HasCardType type => ProtectionQuality.Characteristics.Types(qualities).Contains(type.Type),
            ObjectFilter.HasCardSubtype subtype => ProtectionQuality.Characteristics.Subtypes(qualities).Contains(subtype.Subtype),
            ObjectFilter.HasColor color => ProtectionQuality.Characteristics.Colors(qualities).Contains(color.Color),
            ObjectFilter.And(var a, var b) => Matches(a, intent, you) && Matches(b, intent, you),
            ObjectFilter.Or(var a, var b) => Matches(a, intent, you) || Matches(b, intent, you),
            _ => throw new NotSupportedException($"Unsupported damage source filter: {filter}."),
        };
    }

    private bool Receives(DamageIntent intent, Permanent source, Player you) => Recipients switch
    {
        DoubledDamageRecipient.Any => true,
        DoubledDamageRecipient.Opponent => ObjectFilter.MatchesController(ObjectFilter.AnOpponentControls, you, intent.TargetPlayer),
        DoubledDamageRecipient.OpponentOrTheirPermanent =>
            ObjectFilter.MatchesController(ObjectFilter.AnOpponentControls, you, intent.RecipientController),
        DoubledDamageRecipient.You => ReferenceEquals(intent.TargetPlayer, you),
        DoubledDamageRecipient.ThisPermanent => ReferenceEquals(intent.TargetPermanent, source),
        DoubledDamageRecipient.Player => intent.TargetPlayer is not null,
        _ => false,
    };
}
