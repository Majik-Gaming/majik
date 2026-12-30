using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.CardText;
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
    public sealed record AllOf(DamagedPlayers Group) : GraveyardCards
    {
        public DamagedPlayers Group { get; } = Group is DamagedPlayers.Each or DamagedPlayers.Opponents
            ? Group
            : throw new ArgumentOutOfRangeException(nameof(Group), Group, "All graveyards, or each opponent's.");
    }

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
    public sealed record ExileFromGraveyards(GraveyardCards What) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Removal;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            What is GraveyardCards.Target && targets is [var target] ? "exile " + target.Description : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) => What switch
        {
            GraveyardCards.Target target =>
                $"new EffectDef.ExileFromGraveyards(new GraveyardCards.Target({DefinitionLiterals.Number(target.Slot)}))",
            GraveyardCards.AllOf group =>
                $"new EffectDef.ExileFromGraveyards(new GraveyardCards.AllOf(DamagedPlayers.{group.Group}))",
            GraveyardCards.ChosenBy chosen =>
                $"new EffectDef.ExileFromGraveyards(new GraveyardCards.ChosenBy({DefinitionLiterals.Number(chosen.PlayerSlot)}))",
            _ => null,
        };

        internal override async ValueTask Resolve(EffectContext context)
        {
            switch (What)
            {
                case GraveyardCards.Target target:
                    if (context.Target(target.Slot) is Card { Zone: ZoneType.Graveyard } card)
                        await ExileCards([card], context).ConfigureAwait(false);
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

        private static List<Card> CardsIn(IEnumerable<Player> players)
        {
            var cards = new List<Card>();
            foreach (var player in players)
            {
                var graveyard = player.Zones.Graveyard.CardsView;
                for (var i = 0; i < graveyard.Count; i++)
                    if (graveyard[i] is Card card) cards.Add(card);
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
