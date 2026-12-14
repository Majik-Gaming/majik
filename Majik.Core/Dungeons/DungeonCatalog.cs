using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Dungeons;

/// <summary>
/// The dungeon cards a player has outside the game (CR 309.2). No format puts them in a deck, so
/// the card pool does not hold them: each is defined here, as data. A room's effect is shared by
/// every game and copy of a game, so it reads only the resolution context.
/// </summary>
internal static class DungeonCatalog
{
    // Undercity — only "venture into Undercity" puts it into the game (CR 701.49d). The rooms are
    // listed downwards, and a room's exits are in the order of its arrows.
    internal static DungeonDefinition Undercity { get; } = new("Undercity", IsUndercity: true, Rooms:
    [
        Room("Secret Entrance",
            "Search your library for a basic land card, reveal it, put it into your hand, then shuffle.",
            [1, 2], SearchForABasicLandAsync),
        Room("Forge", "Put two +1/+1 counters on target creature.", [3, 4], PutTwoCounters,
            TargetRequest.For(TargetSpec.Creature(), BotIntent.Buff)),
        Room("Lost Well", "Scry 2.", [4, 5], context => ScryAction.RunAsync(context.Controller, 2, context)),
        Room("Trap!", "Target player loses 5 life.", [6], LoseFiveLife,
            TargetRequest.For(TargetSpec.Player(), BotIntent.Burn)),
        Room("Arena", "Goad target creature.", [6, 7],
            context => new GoadEffect(DurationDef.UntilYourNextTurn).ExecuteAsync(context),
            TargetRequest.For(TargetSpec.Creature(), BotIntent.CombatTrick)),
        Room("Stash", "Create a Treasure token.", [7],
            context => new CreatePredefinedTokenEffect(PredefinedToken.Treasure, count: 1).ExecuteAsync(context)),
        Room("Archives", "Draw a card.", [8], async context =>
            await Fx.DrawCardsAsync(context.Controller, 1, context).ConfigureAwait(false)),
        Room("Catacombs", "Create a 4/1 black Skeleton creature token with menace.", [8],
            context => TokenFactory.CreateOnBattlefieldAsync(
                new TokenFactory.TokenSpec("Skeleton", 4, 1,
                    Subtypes: [CardSubtype.Skeleton], Keywords: ["Menace"], Colors: [ManaColor.Black]),
                context.Controller, context)),
        Room("Throne of the Dead Three",
            "Reveal the top ten cards of your library. Put a creature card from among them onto the "
            + "battlefield with three +1/+1 counters on it. It gains hexproof until your next turn. Then shuffle.",
            [], ThroneAsync),
    ]);

    /// <summary>The dungeons every player owns, in the order they are offered.</summary>
    internal static IReadOnlyList<DungeonDefinition> All { get; } = [Undercity];

    private static DungeonRoomDefinition Room(
        string name, string text, int[] leadsTo, Func<ResolutionContext, ValueTask> resolve,
        params TargetRequest[] targets) =>
        new(name, text, leadsTo, targets, resolve);

    private static ValueTask SearchForABasicLandAsync(ResolutionContext context) =>
        LibrarySearch.RevealToHandAndShuffleAsync(context, context.Controller,
            card => CurrentTypes.HasType(card, CardType.Land) && card.HasSupertype(CardSupertype.Basic),
            "basic land card", "Undercity: Secret Entrance", "search:Undercity");

    private static ValueTask PutTwoCounters(ResolutionContext context)
    {
        if (context.ChosenTargets is [[Permanent { Zone: ZoneType.Battlefield } creature, ..], ..])
            CountersService.Add(creature, CounterType.PlusOnePlusOne, 2,
                ResolvingGame.Replacements(context, null), ResolvingGame.EventBus(context, null));
        return ValueTask.CompletedTask;
    }

    private static ValueTask LoseFiveLife(ResolutionContext context)
    {
        if (context.ChosenTargets is [[Player player, ..], ..]) Fx.LoseLife(player, 5);
        return ValueTask.CompletedTask;
    }

    // CR 701.20a, 609.3 — a creature card is put onto the battlefield if one is among them; with
    // none, the rest of the instruction still happens.
    private static async ValueTask ThroneAsync(ResolutionContext context)
    {
        var you = context.Controller;
        var revealed = you.Zones.Library.GetCards().Take(10).ToList();
        if (revealed.Count > 0)
        {
            using var showing = HiddenZoneReveals.Show(revealed, ZoneType.Library);
            if (ResolvingGame.EventBus(context, null) is { } bus)
                foreach (var card in revealed)
                    bus.Publish(new CardRevealedEvent(card, you, ZoneType.Library, "Undercity"));

            var picked = await RevealAndChoose.ChooseAmongRevealedAsync(
                context, you, revealed, revealed.Where(c => CurrentTypes.HasType(c, CardType.Creature)).ToList(),
                optional: false, "Throne of the Dead Three: put a creature card onto the battlefield")
                .ConfigureAwait(false);
            if (picked is not null && (ResolvingGame.Zones(context, null) ?? ZoneServiceRegistry.Get(you)) is { } zones)
            {
                await zones.MoveCardAsync(picked, ZoneType.Library, ZoneType.Battlefield, context, you,
                    entersWith: (CounterType.PlusOnePlusOne, 3)).ConfigureAwait(false);
                if (picked is Permanent { Zone: ZoneType.Battlefield } creature
                    && ResolvingGame.Effects(context, null) is { } effects)
                    effects.Register(AbilityEffects.GrantUntilNextTurnOf(creature, you, "Hexproof"));
            }
        }

        LibraryShuffle.ShuffleLibrary(you, "Undercity");
    }
}
