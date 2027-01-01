using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>"This creature": the source, only while it is the same object on the
    /// battlefield (CR 400.7). Last-known information is for reading, never for being
    /// affected.</summary>
    public sealed record ThisObject(string? PrintedReference = null) : Affected
    {
        internal override Cards.Permanent? FromSource(Cards.ICard source) => source as Cards.Permanent;

        internal override Referent AsAntecedent => Referent.Source;

        internal override TriggerOffer DeclarationOffers => TriggerOffer.SourcePermanent
            | (PrintedReference == "it" ? TriggerOffer.It : TriggerOffer.None);

        /// <summary>The same source object with the standard creature reference for rendered labels (CR 201.5).</summary>
        internal static ThisObject ThisCreature { get; } = new("This creature");

        internal override bool OnlyWhileACreature => false;

        internal override string? SelfWords => PrintedReference;

        internal override string? AskedAbout(IReadOnlyList<Targeting.TargetSpec> targets) => "this permanent";

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new Affected.ThisObject({writer.Self(PrintedReference)})";

        internal override IEnumerable<Cards.Permanent> Foreseen(Abilities.ActivatedAbility activation, Game.GameContext game) =>
            activation.Source is Cards.Permanent source ? [source] : [];

        internal override (Card? Card, ObjectRef? Object) NamedObject(EffectContext context) =>
            context.Source is { } source ? (source, source.ObjectMeant(context.Resolution.SourceObject)) : default;

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Source is { IsPresentOnBattlefield: true } source && !context.SourceHasLeft
                ? [source]
                : [];
    }

    /// <summary>The permanent named by this trigger, provided it is still the same object (CR 400.7).</summary>
    internal sealed record TriggeringPermanent(string? PrintedReference = null) : Affected
    {
        internal override Referent AsAntecedent => Referent.TriggeringPermanent;

        internal override TriggerOffer DeclarationOffers => TriggerOffer.Object;
        internal override string InstructionWords(IRenderer renderer) => PrintedReference ?? base.InstructionWords(renderer);

        internal override bool OnlyWhileACreature => false;

        internal override string? SourceIn(DefinitionSourceWriter writer) => PrintedReference is null
            ? "new Affected.TriggeringPermanent()"
            : $"new Affected.TriggeringPermanent({DefinitionLiterals.Literal(PrintedReference)})";

        internal override string? AskedAbout(IReadOnlyList<Targeting.TargetSpec> targets) => "that creature";

        internal override object? CombatForecastObject(Permanent? subject, object? side, Player? namedPlayer) => subject;

        internal override (Card? Card, ObjectRef? Object) NamedObject(EffectContext context) =>
            context.Resolution.TriggeringObject is { } triggering
                ? (triggering.Card, triggering.Object) : default;

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Resolution.TriggeringObject is { Card: Cards.Permanent { IsPresentOnBattlefield: true } permanent } named
                && permanent.Ref == named.Object
                ? [permanent]
                : [];
    }
}
