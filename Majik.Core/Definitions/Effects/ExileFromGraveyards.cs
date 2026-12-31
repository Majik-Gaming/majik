using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>Which cards <see cref="EffectDef.ExileFromGraveyards"/> exiles.</summary>
public abstract record GraveyardCards : IDefinitionData
{
    private GraveyardCards() { }

    /// <summary>The target card in slot <paramref name="Slot"/>; with "up to one" and none chosen, no card (CR 115.1, 608.2b).</summary>
    public sealed record Target(int Slot) : GraveyardCards;

    /// <summary>Every card in the graveyards of the group: each player's, or each opponent's (CR 102.2, 109.5).</summary>
    public sealed record AllOf(DamagedPlayers Group, bool ExplicitCards = false) : GraveyardCards
    {
        public DamagedPlayers Group { get; } = Group is DamagedPlayers.Each or DamagedPlayers.Opponents
            ? Group
            : throw new ArgumentOutOfRangeException(nameof(Group), Group, "All graveyards, or each opponent's.");
    }

    /// <summary>All the cards in the graveyards of the players still legal in a target slot (CR 608.2b, 608.2h).</summary>
    public sealed record TargetPlayers(int Slot) : GraveyardCards;

    /// <summary>A card of the target player's graveyard, chosen by that player as the instruction resolves
    /// (CR 608.2d). With no card nothing happens; with one there is nothing to ask.</summary>
    public sealed record ChosenBy(int PlayerSlot) : GraveyardCards;
}

public abstract partial record EffectDef
{
    /// <summary>"Exile target card from a graveyard", "exile all graveyards", "target player exiles a card from their
    /// graveyard" (CR 400.7, 404.2, 701.13a). Every card leaves in one event, so what watches the graveyard sees them
    /// leave together (CR 603.2c) and a replacement applies to each (CR 614.1). A card that left its graveyard and came
    /// back is another object and is left alone.</summary>
    public sealed record ExileFromGraveyards(GraveyardCards What, EffectDef? Then = null) : EffectDef
    {
        public EffectDef? Then { get; } = Then is null || What is GraveyardCards.TargetPlayers
            ? Then : throw new ArgumentException("A counted follow-up needs a targeted graveyard.", nameof(Then));

        internal override BotIntent Intent => BotIntent.Removal | (Then?.Intent ?? BotIntent.None);
        internal override TriggerOffer EventAmountNeeds => Then?.EventAmountNeeds ?? TriggerOffer.None;
        internal override IEnumerable<LinkDef> Links => Then?.Links ?? [];
        internal override string? SelfWords => Then?.SelfWords;
        internal override bool ReadsAnnouncedX => Then?.ReadsAnnouncedX == true;
        internal override bool ReadsCastSpellPower => Then?.ReadsCastSpellPower == true;
        internal override bool ContainsModalChoice => Then?.ContainsModalChoice == true;
        internal override bool HasChapterGame => GraveyardExileCountFamily.Reads(this);
        internal override bool ExilesGraveyardTarget(int slot) => What is GraveyardCards.Target target && target.Slot == slot;
        public override bool DrawsAnnouncedX() => Then?.DrawsAnnouncedX() == true;
        public override bool TakesLife() => Then?.TakesLife() == true;
        public override int LifeChange(LibraryTakeProbe probe, Player player) => Then?.LifeChange(Supposing(probe), player) ?? 0;
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Then?.CardsTakenFromLibrary(Supposing(probe), player) ?? 0;

        private static LibraryTakeProbe Supposing(LibraryTakeProbe probe) => probe.Targeted is [{ IsInGame: true } target, ..]
            ? probe with
            {
                ExiledGraveyardTypes = target.Zones.Graveyard.CardsView.Where(card => card is not Permanent { IsToken: true })
                    .Select(card => CardTypeRules.Mask(CurrentCharacteristics.Types(card))).ToArray(),
            }
            : probe;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) =>
            view.GraveyardExile(What) + (Then?.ModeWorth(view) ?? 0);

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            What is GraveyardCards.Target && targets is [var target] ? "exile " + target.Description : null;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var selector = What switch
            {
                GraveyardCards.Target target =>
                    $"new GraveyardCards.Target({DefinitionLiterals.Number(target.Slot)})",
                GraveyardCards.AllOf group => $"new GraveyardCards.AllOf(DamagedPlayers.{group.Group}"
                    + (group.ExplicitCards ? ", ExplicitCards: true)" : ")"),
                GraveyardCards.TargetPlayers players =>
                    $"new GraveyardCards.TargetPlayers({DefinitionLiterals.Number(players.Slot)})",
                GraveyardCards.ChosenBy chosen =>
                    $"new GraveyardCards.ChosenBy({DefinitionLiterals.Number(chosen.PlayerSlot)})",
                _ => null,
            };
            if (selector is null) return null;
            return Then is null ? $"new EffectDef.ExileFromGraveyards({selector})"
                : Then.SourceIn(writer) is { } then ? $"new EffectDef.ExileFromGraveyards({selector}, {then})" : null;
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            switch (What)
            {
                case GraveyardCards.Target target:
                    await ExileCards(context.Targets(target.Slot).OfType<Card>().Where(IsGraveyardCard).ToArray(), context)
                        .ConfigureAwait(false);
                    break;
                case GraveyardCards.TargetPlayers players:
                    await ExilePlayers(players, context).ConfigureAwait(false);
                    break;
                case GraveyardCards.AllOf group:
                    await ExileCards(CardsIn(Graveyards(group.Group, context)), context).ConfigureAwait(false);
                    break;
                case GraveyardCards.ChosenBy chosen:
                    if (context.Target(chosen.PlayerSlot) is Player { IsInGame: true } player)
                        await ExileChosen(player, context).ConfigureAwait(false);
                    break;
            }
        }

        private async ValueTask ExilePlayers(GraveyardCards.TargetPlayers players, EffectContext context)
        {
            var cards = CardsIn(context.Targets(players.Slot).OfType<Player>());
            if (Then is null)
            {
                await ExileCards(cards, context).ConfigureAwait(false);
                return;
            }

            // CR 608.2h, 614.6: read the former card types and count only moves that reached exile.
            var types = cards.ToDictionary(card => card.Ref, card => CardTypeRules.Mask(CurrentCharacteristics.Types(card)));
            var committed = await ExileCards(cards, context).ConfigureAwait(false);
            var exiled = new uint[committed.Count];
            var count = 0;
            foreach (var move in committed)
                if (move is { From: ZoneType.Graveyard, To: ZoneType.Exile } && types.TryGetValue(move.Original, out var mask))
                    exiled[count++] = mask;
            await Then.Resolve(context.WithExiledGraveyard(exiled.AsMemory(0, count))).ConfigureAwait(false);
        }

        private static async ValueTask ExileChosen(Player player, EffectContext context)
        {
            var cards = player.Zones.Graveyard.GetCards().ToList();
            if (cards.Count == 0) return;
            var resolution = context.Resolution;
            // CR 608.2d: the target player picks which of their own cards they exile.
            var card = cards.Count > 1 && resolution.Decisions.IsSeated(player)
                ? await resolution.Decisions.FromPileAsync(
                    player, cards, "card in your graveyard to exile", BotIntent.None, resolution.Ct).ConfigureAwait(false)
                : cards[0];
            // The chooser may have left the game while asked (CR 800.4a).
            if (card is Card { Zone: ZoneType.Graveyard } chosen)
                await ExileCards([chosen], context).ConfigureAwait(false);
        }

        // Every player of the game this resolves in; with no game, the controller (shape-only paths).
        private static IEnumerable<Player> Graveyards(DamagedPlayers group, EffectContext context)
        {
            var you = context.Controller;
            IReadOnlyList<Player> players = context.Resolution.Game?.AllPlayers ?? [you];
            return group == DamagedPlayers.Each
                ? ApnapOrdering.PlayersThisTurn(players)
                : ContextOpponents.Of(ApnapOrdering.PlayersThisTurn(players).ToArray(), you);
        }

        private static bool IsGraveyardCard(Card card) =>
            card is { Zone: ZoneType.Graveyard, HasLeftTheGame: false } and not Permanent { IsToken: true };

        private static List<Card> CardsIn(IEnumerable<Player> players)
        {
            var cards = new List<Card>();
            foreach (var player in players)
            {
                if (!player.IsInGame) continue;
                var graveyard = player.Zones.Graveyard.CardsView;
                for (var i = 0; i < graveyard.Count; i++)
                    if (graveyard[i] is Card card && IsGraveyardCard(card)) cards.Add(card);
            }
            return cards;
        }
    }

    /// <summary>The one move from graveyards to exile: all of <paramref name="cards"/> in one event, each only as the
    /// object named (CR 400.7).</summary>
    internal static ValueTask<IReadOnlyList<CommittedZoneMove>> ExileCards(IReadOnlyList<Card> cards, EffectContext context)
    {
        if (cards.Count == 0) return ValueTask.FromResult<IReadOnlyList<CommittedZoneMove>>([]);
        var moves = new ZoneMove[cards.Count];
        for (var i = 0; i < cards.Count; i++)
            moves[i] = new ZoneMove(cards[i], ZoneType.Exile) { ExpectedObject = cards[i].Ref };
        var zones = ResolvingGame.Zones(context.Resolution, null) ?? context.Controller.Game?.Services.Zones
            ?? Game.GameBuilder.BuildDetached().Services.Zones;
        return zones.MoveCardsReportingAsync(moves, context.Resolution);
    }
}
