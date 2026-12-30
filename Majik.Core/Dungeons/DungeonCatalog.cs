using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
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
[CastsWhileResolving]
internal static class DungeonCatalog
{
    // Lost Mine of Phandelver (tafr 21).
    internal static DungeonDefinition LostMine { get; } = new("Lost Mine of Phandelver", IsUndercity: false, Rooms:
    [
        Room("Cave Entrance", DungeonReward.Library, 2, "Scry 1.", [1, 2], context => ScryAction.RunAsync(context.Controller, 1, context)),
        Room("Goblin Lair", DungeonReward.Immediate, 3, "Create a 1/1 red Goblin creature token.", [3, 4],
            context => TokenFactory.CreateOnBattlefieldAsync(
                new TokenFactory.TokenSpec(1, 1,
                    Subtypes: [CardSubtype.Goblin], Colors: [ManaColor.Red]),
                context.Controller, context)),
        Room("Mine Tunnels", DungeonReward.Immediate, 4, "Create a Treasure token.", [4, 5], CreateATreasure),
        Room("Storeroom", DungeonReward.Immediate, 3, "Put a +1/+1 counter on target creature.", [6],
            context => PutCounters(context, 1),
            TargetRequest.For(TargetSpec.Creature(), BotIntent.Buff) with { DungeonPolarity = TargetPolarity.Beneficial }),
        Room("Dark Pool", DungeonReward.Life, 2, "Each opponent loses 1 life and you gain 1 life.", [6], DrainEachOpponent),
        Room("Fungi Cavern", DungeonReward.Immediate, 3, "Target creature gets -4/-0 until your next turn.", [6], WeakenTarget,
            TargetRequest.For(TargetSpec.Creature(), BotIntent.CombatTrick) with { DungeonPolarity = TargetPolarity.Harmful }),
        Room("Temple of Dumathoin", DungeonReward.Draw, 1, "Draw a card.", [], context => DrawAsync(context, 1)),
    ]);

    // Dungeon of the Mad Mage (tafr 20).
    internal static DungeonDefinition MadMage { get; } = new("Dungeon of the Mad Mage", IsUndercity: false, Rooms:
    [
        Room("Yawning Portal", DungeonReward.Life, 1, "You gain 1 life.", [1], GainOneLife),
        Room("Dungeon Level", DungeonReward.Library, 2, "Scry 1.", [2, 3], context => ScryAction.RunAsync(context.Controller, 1, context)),
        Room("Goblin Bazaar", DungeonReward.Immediate, 4, "Create a Treasure token.", [4], CreateATreasure),
        Room("Twisted Caverns", DungeonReward.Immediate, 3, "Target creature can't attack until your next turn.", [4], StopTargetAttacking,
            TargetRequest.For(TargetSpec.Creature(), BotIntent.CombatTrick) with { DungeonPolarity = TargetPolarity.Harmful }),
        Room("Lost Level", DungeonReward.Library, 3, "Scry 2.", [5, 6], context => ScryAction.RunAsync(context.Controller, 2, context)),
        Room("Runestone Caverns", DungeonReward.Library, 5, "Exile the top two cards of your library. You may play them.", [7],
            ExileTopTwoToPlayAsync),
        Room("Muiral's Graveyard", DungeonReward.Immediate, 4, "Create two 1/1 black Skeleton creature tokens.", [7],
            context => TokenFactory.CreateOnBattlefieldAsync(
                new TokenFactory.TokenSpec(1, 1,
                    Subtypes: [CardSubtype.Skeleton], Colors: [ManaColor.Black]),
                context.Controller, 2, context)),
        Room("Deep Mines", DungeonReward.Library, 4, "Scry 3.", [8], context => ScryAction.RunAsync(context.Controller, 3, context)),
        Room("Mad Wizard's Lair", DungeonReward.Draw, 3,
            "Draw three cards and reveal them. You may cast one of them without paying its mana cost.",
            [], MadWizardsLairAsync),
    ]);

    // Tomb of Annihilation (tafr 22).
    internal static DungeonDefinition Tomb { get; } = new("Tomb of Annihilation", IsUndercity: false, Rooms:
    [
        Room("Trapped Entry", DungeonReward.SymmetricLoss, 1, "Each player loses 1 life.", [1, 2], EachPlayerLosesOneLife),
        Room("Veils of Fear", DungeonReward.SymmetricLoss, 1, "Each player loses 2 life unless they discard a card.", [3], VeilsOfFearAsync),
        Room("Oubliette", DungeonReward.Sacrifice, 0, "Discard a card and sacrifice a creature, an artifact, and a land.", [4],
            OublietteAsync),
        Room("Sandfall Cell", DungeonReward.SymmetricLoss, 1,
            "Each player loses 2 life unless they sacrifice a creature, artifact, or land of their choice.",
            [4], SandfallCellAsync),
        Room("Cradle of the Death God", DungeonReward.Immediate, 7,
            "Create The Atropal, a legendary 4/4 black God Horror creature token with deathtouch.", [],
            context => TokenFactory.CreateOnBattlefieldAsync(
                new TokenFactory.TokenSpec(4, 4,
                    Subtypes: [CardSubtype.God, CardSubtype.Horror], Keywords: ["Deathtouch"],
                    Colors: [ManaColor.Black], Supertypes: [CardSupertype.Legendary], Named: "The Atropal"),
                context.Controller, context)),
    ]);

    // Undercity (tclb 20) — only "venture into Undercity" puts it into the game (CR 701.49d). The rooms are
    // listed downwards, and a room's exits are in the order of its arrows.
    internal static DungeonDefinition Undercity { get; } = new("Undercity", IsUndercity: true, Rooms:
    [
        Room("Secret Entrance", DungeonReward.Library, 3,
            "Search your library for a basic land card, reveal it, put it into your hand, then shuffle.",
            [1, 2], SearchForABasicLandAsync),
        Room("Forge", DungeonReward.Immediate, 5, "Put two +1/+1 counters on target creature.", [3, 4], context => PutCounters(context, 2),
            TargetRequest.For(TargetSpec.Creature(), BotIntent.Buff) with { DungeonPolarity = TargetPolarity.Beneficial }),
        Room("Lost Well", DungeonReward.Library, 3, "Scry 2.", [4, 5], context => ScryAction.RunAsync(context.Controller, 2, context)),
        Room("Trap!", DungeonReward.Immediate, 5, "Target player loses 5 life.", [6], LoseFiveLife,
            TargetRequest.For(TargetSpec.Player(), BotIntent.Burn) with { DungeonPolarity = TargetPolarity.Harmful }),
        Room("Arena", DungeonReward.Immediate, 3, "Goad target creature.", [6, 7],
            context => new GoadEffect(DurationDef.UntilYourNextTurn).ExecuteAsync(context),
            TargetRequest.For(TargetSpec.Creature(), BotIntent.CombatTrick) with { DungeonPolarity = TargetPolarity.Harmful }),
        Room("Stash", DungeonReward.Immediate, 4, "Create a Treasure token.", [7], CreateATreasure),
        Room("Archives", DungeonReward.Draw, 1, "Draw a card.", [8], context => DrawAsync(context, 1)),
        Room("Catacombs", DungeonReward.Immediate, 7, "Create a 4/1 black Skeleton creature token with menace.", [8],
            context => TokenFactory.CreateOnBattlefieldAsync(
                new TokenFactory.TokenSpec(4, 1,
                    Subtypes: [CardSubtype.Skeleton], Keywords: ["Menace"], Colors: [ManaColor.Black]),
                context.Controller, context)),
        Room("Throne of the Dead Three", DungeonReward.Library, 8,
            "Reveal the top ten cards of your library. Put a creature card from among them onto the "
            + "battlefield with three +1/+1 counters on it. It gains hexproof until your next turn. Then shuffle.",
            [], ThroneAsync),
    ]);

    /// <summary>The dungeons every player owns, in the order they are offered.</summary>
    internal static IReadOnlyList<DungeonDefinition> All { get; } = [LostMine, MadMage, Tomb, Undercity];

    private static DungeonRoomDefinition Room(
        string name, DungeonReward reward, int value, string text, int[] leadsTo, Func<ResolutionContext, ValueTask> resolve,
        params TargetRequest[] targets) =>
        new(name, text, leadsTo, targets, resolve) { Reward = reward, RewardValue = value };

    private static async ValueTask SearchForABasicLandAsync(ResolutionContext context) =>
        await LibrarySearch.RevealToHandAndShuffleAsync(context, context.Controller,
            card => CurrentCharacteristics.HasType(card, CardType.Land) && CurrentCharacteristics.HasSupertype(card, CardSupertype.Basic),
            "basic land card", "Undercity: Secret Entrance", "search:Undercity").ConfigureAwait(false);

    private static Permanent? TargetCreature(ResolutionContext context) =>
        context.ChosenTargets is [[Permanent { IsPresentOnBattlefield: true } creature, ..], ..] ? creature : null;

    private static ValueTask PutCounters(ResolutionContext context, int count)
    {
        if (TargetCreature(context) is { } creature)
            CountersService.Add(creature, CounterType.PlusOnePlusOne, count,
                ResolvingGame.Replacements(context, null), ResolvingGame.EventBus(context, null));
        return ValueTask.CompletedTask;
    }

    private static ValueTask CreateATreasure(ResolutionContext context) =>
        new CreatePredefinedTokenEffect(PredefinedToken.Treasure, count: 1).ExecuteAsync(context);

    private static async ValueTask DrawAsync(ResolutionContext context, int count) =>
        await Fx.DrawCardsAsync(context.Controller, count, context).ConfigureAwait(false);

    private static ValueTask GainOneLife(ResolutionContext context)
    {
        Fx.GainLife(context.Controller, 1);
        return ValueTask.CompletedTask;
    }

    private static ValueTask DrainEachOpponent(ResolutionContext context)
    {
        using var change = Fx.ChangeTogether(context);
        foreach (var opponent in EachPlayer.OpponentsOf(context, context.Controller)) Fx.LoseLife(opponent, 1);
        Fx.GainLife(context.Controller, 1);
        return ValueTask.CompletedTask;
    }

    private static ValueTask WeakenTarget(ResolutionContext context)
    {
        if (TargetCreature(context) is { } creature && ResolvingGame.Effects(context, null) is { } effects)
            effects.Register(PtEffects.PumpUntilNextTurnOf(creature, -4, 0, context.Controller));
        return ValueTask.CompletedTask;
    }

    private static ValueTask StopTargetAttacking(ResolutionContext context)
    {
        if (TargetCreature(context) is { } creature && ResolvingGame.Effects(context, null) is { } effects)
            effects.Register(RuleEffects.CantUntilNextTurnOf(
                CombatRestriction.CannotAttack, creature, context.Controller));
        return ValueTask.CompletedTask;
    }

    // "You may play them" has no time limit: the permission lasts as long as the card stays in exile
    // (CR 611.2a, 400.7).
    private static async ValueTask ExileTopTwoToPlayAsync(ResolutionContext context)
    {
        var you = context.Controller;
        var top = you.Zones.Library.GetCards().Take(2).ToList();
        if (top.Count == 0) return;
        await Fx.MoveToExileAsync(top, context).ConfigureAwait(false);
        foreach (var card in top.OfType<Card>())
            if (card.Zone == ZoneType.Exile)
                ExilePlayPermission.Grant(card, you, PermittedCastPrice.ItsManaCost);
    }

    // CR 608.2g — the cast is made while the room ability resolves, or not at all.
    private static async ValueTask MadWizardsLairAsync(ResolutionContext context)
    {
        var you = context.Controller;
        var drawn = (await Fx.DrawCardsAsync(you, 3, context).ConfigureAwait(false))
            .Where(c => c.Zone == ZoneType.Hand).ToList();
        if (drawn.Count == 0) return;

        using var showing = HandReveals.RevealToAll(drawn);
        if (ResolvingGame.EventBus(context, null) is { } bus)
            foreach (var card in drawn)
                bus.Publish(new CardRevealedEvent(card, you, ZoneType.Hand, "Dungeon of the Mad Mage"));

        await FreeCast.MayCastOneAsync(context, you, drawn,
            "Mad Wizard's Lair: cast one of them without paying its mana cost").ConfigureAwait(false);
    }

    private static ValueTask EachPlayerLosesOneLife(ResolutionContext context)
    {
        using var change = Fx.ChangeTogether(context);
        foreach (var player in EachPlayer.Of(context)) Fx.LoseLife(player, 1);
        return ValueTask.CompletedTask;
    }

    // CR 101.4, 118.12a — every player chooses in APNAP order whether to discard, the chosen cards
    // are discarded together, and then each player who did not loses the life.
    private static async ValueTask VeilsOfFearAsync(ResolutionContext context)
    {
        var discarded = await DiscardChoice.EachAsync(context, EachPlayer.Of(context),
            new DiscardRule(1) { UpTo = true, Prompt = "Veils of Fear: discard a card, or lose 2 life" })
            .ConfigureAwait(false);
        LoseTwoLifeExcept(context, discarded.Select(d => d.Player).ToList());
    }

    private static async ValueTask SandfallCellAsync(ResolutionContext context)
    {
        var chosen = await EachPlayer.ChooseAsync<ICard?>(context, EachPlayer.Of(context),
            (player, _) => SacrificeChoice.Decision(context, player,
                permanent => SacrificeChoice.IsCreature(permanent) || IsArtifact(permanent) || IsLand(permanent),
                "Sandfall Cell: sacrifice a creature, artifact, or land, or lose 2 life", optional: true))
            .ConfigureAwait(false);
        var sacrificed = await EachPlayer.SacrificeAsync(context, chosen).ConfigureAwait(false);
        LoseTwoLifeExcept(context, sacrificed.Select(s => s.Player).ToList());
    }

    private static void LoseTwoLifeExcept(ResolutionContext context, IReadOnlyList<Player> paid)
    {
        using var change = Fx.ChangeTogether(context);
        foreach (var player in EachPlayer.Of(context))
            if (!paid.Contains(player)) Fx.LoseLife(player, 2);
    }

    // CR 608.2c, 609.3 — the discard, then the three sacrifices, as much of each as can be done.
    private static async ValueTask OublietteAsync(ResolutionContext context)
    {
        await DiscardChoice.DiscardAsync(context, context.Controller, 1).ConfigureAwait(false);
        var chosen = await SacrificeChoice.ChooseOneOfEachAsync(context, context.Controller,
        [
            (SacrificeChoice.IsCreature, "Oubliette: sacrifice a creature"),
            (IsArtifact, "Oubliette: sacrifice an artifact"),
            (IsLand, "Oubliette: sacrifice a land"),
        ]).ConfigureAwait(false);
        await Fx.MoveToGraveyardAsync([.. chosen], ZoneMoveReason.Sacrifice, context).ConfigureAwait(false);
    }

    private static bool IsArtifact(Permanent permanent) => CurrentCharacteristics.HasType(permanent, CardType.Artifact);

    private static bool IsLand(Permanent permanent) => CurrentCharacteristics.HasType(permanent, CardType.Land);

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
                context, you, revealed, revealed.Where(c => CurrentCharacteristics.HasType(c, CardType.Creature)).ToList(),
                optional: false, "Throne of the Dead Three: put a creature card onto the battlefield")
                .ConfigureAwait(false);
            if (picked is not null && (ResolvingGame.Zones(context, null) ?? ZoneServiceRegistry.Get(you)) is { } zones)
            {
                await zones.MoveCardAsync(picked, ZoneType.Library, ZoneType.Battlefield, context, you,
                    entersWith: (CounterType.PlusOnePlusOne, 3)).ConfigureAwait(false);
                if (picked is Permanent { IsPresentOnBattlefield: true } creature
                    && ResolvingGame.Effects(context, null) is { } effects)
                    effects.Register(AbilityEffects.GrantUntilNextTurnOf(creature, you, "Hexproof"));
            }
        }

        LibraryShuffle.ShuffleLibrary(you, "Undercity");
    }
}
