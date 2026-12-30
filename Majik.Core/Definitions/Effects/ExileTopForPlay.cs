using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Keywords;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>How the permission sentence of <see cref="EffectDef.ExileTopForPlay"/> is printed: "it"/"them" for "that
/// card"/"those cards", and the duration on the other side of its usual place. Rendering only: it never changes what
/// the instruction does.</summary>
internal readonly record struct ExileWording(bool Pronoun, bool DurationElsewhere);

/// <summary>What happens later to "those cards that are still exiled" (CR 603.7, 603.7c). A closed set: a new act on the
/// cards is a new leaf, tracked by the same delayed ability.</summary>
internal abstract record StillExiledDef
{
    private StillExiledDef() { }

    /// <summary>"At the beginning of your next end step, [the source] deals N damage to each opponent for each of those
    /// cards that are still exiled."</summary>
    public sealed record DamageEachOpponent(int PerCard) : StillExiledDef;
}

public abstract partial record EffectDef
{
    /// <summary>Rules 406, 611.2a. Exile the top cards of your library and let you play them for the given duration.
    /// The number is read once, before anything moves (CR 608.2h), and one below zero is zero (CR 107.1b).</summary>
    public sealed record ExileTopForPlay(QuantityDef Count) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer;

        public ExileTopForPlay(int count) : this(new QuantityDef.Fixed(count)) { }

        public ExilePlayExpiry Expiry { get; init; } = ExilePlayExpiry.EndOfTurn;

        /// <summary>Choose just one of the cards that the instruction exiled (CR 608.2d).</summary>
        public bool ChooseOne { get; init; }

        internal ExileWording Words { get; init; }

        /// <summary>The follow-up about the cards this exiled that are still exiled at your next end step; null for none.</summary>
        internal StillExiledDef? StillExiled { get; init; }

        internal bool SaysPlayIt
        {
            get => Words.Pronoun;
            init => Words = Words with { Pronoun = value };
        }

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var count = Count is QuantityDef.Fixed { Value: var n }
                ? n > 0 ? DefinitionLiterals.Number(n) : null
                : Count.SourceIn(writer);
            if (count is null) return null;
            var initializers = new List<string>();
            var expiry = Expiry switch
            {
                ExilePlayExpiry.EndOfTurn => null,
                ExilePlayExpiry.EndOfYourNextTurn => nameof(ExilePlayExpiry.EndOfYourNextTurn),
                ExilePlayExpiry.UntilYourNextEndStep => nameof(ExilePlayExpiry.UntilYourNextEndStep),
                _ => throw new InvalidOperationException($"No spelling for {Expiry}."),
            };
            if (ChooseOne) initializers.Add("ChooseOne = true");
            if (expiry is not null) initializers.Add($"Expiry = ExilePlayExpiry.{expiry}");
            if (Words is { Pronoun: true, DurationElsewhere: false }) initializers.Add("SaysPlayIt = true");
            else if (Words != default)
                initializers.Add($"Words = new({Literal(Words.Pronoun)}, {Literal(Words.DurationElsewhere)})");
            if (StillExiled is StillExiledDef.DamageEachOpponent damage)
                initializers.Add($"StillExiled = new StillExiledDef.DamageEachOpponent({DefinitionLiterals.Number(damage.PerCard)})");
            var source = $"new EffectDef.ExileTopForPlay({count})";
            if (initializers.Count > 0) source += " { " + string.Join(", ", initializers) + " }";
            return expiry is null ? source : writer.Using("Majik.Core.Keywords", source);
        }

        private static string Literal(bool value) => value ? "true" : "false";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var controller = context.Controller;
            var resolution = context.Resolution;
            var zones = ResolvingGame.Zones(resolution, null) ?? controller.Game?.Services.Zones
                ?? throw new InvalidOperationException("Exile needs the resolving game's zones.");
            var count = Math.Max(0, Count.Evaluate(context));
            var cards = controller.Zones.Library.GetCards().Take(count).OfType<Card>().ToArray();
            var proposed = cards.Select(card => new Services.ZoneMove(card, ZoneType.Exile)).ToArray();
            if (ChooseOne)
            {
                var moves = await zones.MoveCardsReportingAsync(proposed, resolution).ConfigureAwait(false);
                var exiled = moves.Where(move => move is { From: ZoneType.Library, To: ZoneType.Exile, Result: not null })
                    .ToDictionary(move => move.Original.CardId, move => move.Result!.Value);
                var offered = cards.Where(card => exiled.TryGetValue(card.InstanceId, out var reference)
                    && card.Ref == reference && card.Zone == ZoneType.Exile && !card.IsExiledFaceDown).ToArray();
                if (offered.Length == 0 || controller.HasLost) return;
                var chosen = resolution.Decisions.IsSeated(controller)
                    ? await resolution.Decisions.FromLookedAtAsync(controller, resolution.Game, offered, offered,
                        "card to play this turn", resolution.Ct, mayDecline: false).ConfigureAwait(false)
                    : offered[0];
                if (chosen is Card selected && exiled.TryGetValue(selected.InstanceId, out var picked))
                    PermitPlay.Grant(selected, picked, controller, Expiry, resolution);
                return;
            }

            await zones.MoveCardsToAsync(proposed, resolution).ConfigureAwait(false);
            foreach (var card in cards)
            {
                if (card.Zone != ZoneType.Exile) continue;
                ExilePlayPermission.GrantUntil(card, controller, PermittedCastPrice.ItsManaCost,
                    Expiry, ResolvingGame.EventBus(resolution, null));
            }

            if (StillExiled is StillExiledDef.DamageEachOpponent follow)
                YourNextEndStep.DamageForStillExiled(context, cards.Where(card => card.Zone == ZoneType.Exile), follow.PerCard);
        }
    }
}
