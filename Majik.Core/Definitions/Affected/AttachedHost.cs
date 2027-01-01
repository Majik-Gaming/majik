using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

/// <summary>Which word an attachment's text uses for the permanent it is attached to: an Aura's "enchanted creature"
/// (CR 303.4), an Equipment's "equipped creature" (CR 301.5). The referent is the host even if the source changes subtype (CR 301.5f, 303.4m).</summary>
public enum Attachment
{
    Enchanted,
    Equipped,
}

public abstract partial record Affected
{
    /// <summary>"Enchanted creature", "equipped creature": the permanent the source is attached to as the effect resolves
    /// (CR 303.4, 301.5), and no other. The source's last-known information tells what it was attached to once it has left
    /// (CR 608.2h); a host that has left the battlefield is not affected (CR 608.2b, 400.7).</summary>
    public sealed record AttachedHost(Attachment Attachment) : Affected
    {
        /// <summary>The printed noun is "permanent" ("enchanted permanent"), not "creature". The host is the same.</summary>
        public bool AnyPermanent { get; init; }

        // CR 303.4m names the attached object. CR 301.5f specifies an attached creature.
        internal override bool OnlyWhileACreature => Attachment == Definitions.Attachment.Equipped;

        internal override TriggerOffer DeclarationOffers => TriggerOffer.Host;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new Affected.AttachedHost(Attachment.{Attachment})"
                + (AnyPermanent ? " { AnyPermanent = true }" : "");

        internal override IEnumerable<Cards.Permanent> Foreseen(Abilities.ActivatedAbility activation, Game.GameContext game) =>
            Of(activation) is { } permanent ? [permanent] : [];

        internal override Cards.Permanent? FromSource(Cards.ICard source) => Of(source);

        internal override string DelayedWords(IRenderer renderer, string? earlierWord) =>
            earlierWord ?? base.DelayedWords(renderer, earlierWord);

        internal static Cards.Permanent? Of(Cards.ICard source) =>
            source is Cards.Permanent { IsPresentOnBattlefield: true, AttachedTo.IsPresentOnBattlefield: true } attachment
                ? attachment.AttachedTo : null;

        internal static Cards.Permanent? Of(Abilities.ActivatedAbility ability) => ability.Source is Cards.Card source
            ? ability.SourceObject is { } reference && reference != source.Ref
                ? Cards.ObjectViews.Of(source, reference).Status.CurrentHost : Of(source)
            : null;

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.SourceView.Status.CurrentHost is { } host ? [host] : [];
    }
}
