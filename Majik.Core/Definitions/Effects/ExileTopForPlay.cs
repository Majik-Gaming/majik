using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>How the permission sentence of <see cref="EffectDef.ExileTopForPlay"/> is printed: "it"/"them" for "that
/// card"/"those cards", and the duration on the other side of its usual place. Rendering only: it never changes what
/// the instruction does.</summary>
internal readonly record struct ExileWording(bool Pronoun, bool DurationElsewhere,
    bool SeparateChoice = false, bool CardsExiledThisWay = false);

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
        internal override BotIntent Intent => BotIntent.CardAdvantage;
        internal override bool HasInstructionValue => Count is QuantityDef.Fixed;
        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Players.Agents.BotPolicies.TopSelection.Gain(game, this);
        internal override int AttackInstructionValue(in AttackInstructionWorth worth)
        {
            if (Count is not QuantityDef.Fixed count) return 0;
            var cards = Math.Clamp(count.Value, 0, worth.Controller.Zones.Library.Count);
            if (ChooseOne) cards = Math.Min(cards, 1);
            return cards == 0 ? 0 : worth.ForController(cards
                * (Expiry == ExilePlayExpiry.EndOfYourNextTurn
                    || TreasureExileActivationPolicy.HasManaLeftAfterAttack(worth.Controller, worth.Attacker)
                    ? CreatureSacrificeActivationPolicy.PointsPerCard - 1 : 1));
        }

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

        public override bool DrawsAnnouncedX() => ReadsAnnouncedX;

        /// <summary>No draw, and at most what the library holds, like a mill (CR 401.3, 704.5b).</summary>
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            probe.DrawsOnly || !ReferenceEquals(player, probe.Controller) ? 0
                : Math.Clamp(Count is QuantityDef.Fixed count ? count.Value : Count.Evaluate(probe.Context()), 0, player.Zones.Library.Count);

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
            if (Words is { SeparateChoice: true } or { CardsExiledThisWay: true })
                initializers.Add($"Words = new({Literal(Words.Pronoun)}, {Literal(Words.DurationElsewhere)}, "
                    + $"{Literal(Words.SeparateChoice)}, {Literal(Words.CardsExiledThisWay)})");
            else if (Words is { Pronoun: true, DurationElsewhere: false }) initializers.Add("SaysPlayIt = true");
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
            if (!controller.IsInGame) return;
            var count = Math.Max(0, Count.Evaluate(context));
            var prefix = LibrarySelection.Prefix(controller, count).OfType<Card>()
                .ToDictionary(card => card.Ref);
            if (prefix.Count == 0 && StillExiled is null) return;

            var proposed = prefix.Select(entry => new Services.ZoneMove(entry.Value, ZoneType.Exile)
                { ExpectedObject = entry.Key }).ToArray();
            var moved = await zones.MoveCardsReportingAsync(proposed, resolution).ConfigureAwait(false);
            var exiled = new Dictionary<ICard, ObjectRef>(ReferenceEqualityComparer.Instance);
            foreach (var move in moved)
                if (move is { From: ZoneType.Library, To: ZoneType.Exile, Result: { } result }
                    && prefix.TryGetValue(move.Original, out var card)
                    && PermitPlay.CanGrant(card, result, controller))
                    exiled.Add(card, result);

            if (ChooseOne && exiled.Count > 0)
            {
                var decisions = resolution.DecisionsOf(controller);
                if (decisions is not null && !decisions.IsSeated(controller)) return;
                var options = exiled.Keys.ToArray();
                var question = Expiry switch
                {
                    ExilePlayExpiry.EndOfTurn => "Choose a card you may play this turn",
                    ExilePlayExpiry.EndOfYourNextTurn => "Choose a card you may play until the end of your next turn",
                    ExilePlayExpiry.UntilYourNextEndStep => "Choose a card you may play until your next end step",
                    _ => throw new InvalidOperationException($"No choice wording for {Expiry}."),
                };
                var choice = decisions is null ? options[0]
                    : await decisions.Ask(Offer(options), resolution.Ct).ConfigureAwait(false);
                resolution.Ct.ThrowIfCancellationRequested();
                if (choice is Card card && exiled.TryGetValue(card, out var reference))
                    PermitPlay.Grant(card, reference, controller, Expiry, resolution);

                ChooseOne<ICard> Offer(ICard[] offered)
                {
                    var playable = resolution.Game is { } game
                        ? offered.Where(option => CastJudge.CanPlayFromTimedExile(game, controller, option, Expiry)).ToArray()
                        : [];
                    var distribution = new LibraryDistributionPick(false, playable)
                    {
                        ToTimedExile = true,
                        PlayedNextTurn = resolution.Game is { } now
                            && Players.Agents.BotPolicies.TopSelection.ReachesNextTurn(now, controller, Expiry),
                    };
                    return new(controller, new DecisionContext(DecisionReason.FromRevealed, question)
                    {
                        Intent = BotIntent.CardAdvantage,
                        View = resolution.Game?.ForLibraryDistribution(distribution),
                    }, offered, Optional: false)
                    {
                        Shown = offered,
                        RebuildAfterDeparture = _ =>
                        {
                            if (!controller.IsInGame || decisions?.IsSeated(controller) == false) return null;
                            var remaining = offered.Where(option => PermitPlay.CanGrant((Card)option, exiled[option], controller))
                                .ToArray();
                            return remaining.Length > 0 ? Offer(remaining) : null;
                        },
                    };
                }
            }
            else if (!ChooseOne)
            {
                foreach (var (card, reference) in exiled)
                    PermitPlay.Grant((Card)card, reference, controller, Expiry, resolution);
            }

            // The delayed ability counts only the committed exile incarnations (CR 400.7, 603.7c).
            if (StillExiled is StillExiledDef.DamageEachOpponent follow)
                YourNextEndStep.DamageForStillExiled(context, exiled.Keys.Cast<Card>().Where(card => PermitPlay.CanGrant(card, exiled[card], controller)),
                    follow.PerCard);
        }
    }
}
