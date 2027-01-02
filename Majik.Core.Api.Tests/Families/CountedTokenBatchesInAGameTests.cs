using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("how a batch answers responses, copies, doublers and departures, and when both bots use a card that makes one")]
public sealed class CountedTokenBatchesInAGameTests
{
    [Theory]
    [InlineData("Elven Ambush", 2, false)]
    [InlineData("Elven Ambush", 4, true)]
    [InlineData("Elvish Promenade", 2, false)]
    [InlineData("Elvish Promenade", 4, true)]
    public async Task ElvesCountAtResolutionAndEnterInOneBatch(string name, int seats, bool doubleTokens)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Llanowar Elves");
        game.Place(you, "Llanowar Elves");
        var removed = game.Place(you, "Llanowar Elves");
        game.Place(game.Bob, "Llanowar Elves");
        if (doubleTokens) await ScenarioKit.PutReplacement(game, you, "Parallel Lives");

        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, "3G");
        Assert.True(await game.CastAsync(you, spell),
            $"{CardImplementation.RefusalOf(spell)?.Reason} {string.Join(" ", game.Script(you).ActionsReversed)}");
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", removed);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, removed.Zone);
        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.Card is Permanent { IsToken: true }).ToArray();
        Assert.Equal(doubleTokens ? 4 : 2, entries.Length);
        Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        Assert.All(entries, move =>
        {
            var token = Assert.IsAssignableFrom<Permanent>(move.Card);
            Assert.Equal("Elf Warrior Token", token.Name);
            Assert.Same(you, token.Controller);
        });
    }

    [Fact]
    public async Task AReturnedProspectorIsAnotherCreatureToItsFirstTrigger()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");
        var source = await game.EnterAsync(you, "Great Desert Prospector");
        var first = source.Ref;
        game.CheckStateBasedActions();

        var moves = game.Record<CardMovedEvent>();
        await ScenarioKit.Cast(game, you, "Cloudshift", "W", source);
        await game.ResolveAsync();

        // CR 400.7 and 608.2h: the new trigger excludes the returned object. The first
        // trigger counts it, since the permanent that produced that trigger has left.
        Assert.NotEqual(first, source.Ref);
        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true }).ToArray();
        Assert.Collection(entries.GroupBy(move => move.Simultaneous),
            newer => Assert.Single(newer), older => Assert.Equal(2, older.Count()));
        Assert.All(entries, move =>
        {
            var token = Assert.IsAssignableFrom<Permanent>(move.ArrivedCard);
            Assert.Equal("Powerstone Token", token.Name);
            Assert.True(token.IsTapped);
            Assert.Same(you, token.Controller);
        });
    }

    [Theory]
    [InlineData(2, 0, null, 0)]
    [InlineData(4, 2, null, 0)]
    [InlineData(2, 2, 0, 2)]
    [InlineData(4, 2, 1, 1)]
    public async Task GatherTheWhiteLotusReplacesOneBatchAndStillScries(int seats, int plains, int? order, int foods)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        for (var i = 0; i < plains; i++) game.Place(you, "Plains");
        game.Place(game.Bob, "Plains");
        await ScenarioKit.PutReplacement(game, you, "Parallel Lives");
        await ScenarioKit.PutReplacement(game, you, order.HasValue ? "Peregrin Took" : "Doubling Season");
        if (order is int pick) game.Script(you).QueueReplacementOrder(pick);
        var moves = game.Record<CardMovedEvent>();
        var keywordActions = game.Record<KeywordActionEvent>();

        await ScenarioKit.Cast(game, you, "Gather the White Lotus", "4W");
        await game.ResolveAsync();

        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true }).ToArray();
        Assert.Equal(plains * (order.HasValue ? 2 : 4),
            entries.Count(move => move.ArrivedCard.Name == "Ally Token"));
        Assert.Equal(foods, entries.Count(move => move.ArrivedCard.Name == "Food Token"));
        if (plains == 0)
            Assert.Empty(game.Script(you).ReplacementOrdersAsked);
        else
            Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        var scry = Assert.Single(keywordActions, action => action.Action == KeywordActionFamilies.Scry);
        Assert.Equal(2, scry.Amount);
        Assert.Same(you, scry.Player);
    }

    [Theory]
    [InlineData(1, "Parallel Lives", 2)]
    [InlineData(0, "Token limit", 4)]
    public async Task ACountedBatchCanBeLimitedBeforeOrAfterDoubling(int order, string first, int expected)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Plains");
        game.Place(you, "Plains");
        game.Place(you, "Plains");
        await ScenarioKit.PutReplacement(game, you, "Parallel Lives");
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => ReferenceEquals(intent.Controller, you),
            (intent, _) => intent with { Count = Math.Min(intent.Count, 2) },
            tag: "Token limit"));
        game.Script(you).QueueReplacementOrder(order);
        var moves = game.Record<CardMovedEvent>();
        var actions = game.Record<KeywordActionEvent>();

        await ScenarioKit.Cast(game, you, "Gather the White Lotus", "4W");
        await game.ResolveAsync();

        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true }).ToArray();
        Assert.Contains(first, Assert.Single(game.Script(you).ReplacementOrdersAsked)[order]);
        Assert.Equal(expected, entries.Length);
        Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        Assert.All(entries, move => Assert.Equal("Ally Token", move.ArrivedCard.Name));
        Assert.Single(actions, action => action.Action == KeywordActionFamilies.Scry);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsPassWithNoElvesAndCastForTheirOwnElf(int seats, bool shipped)
    {
        foreach (var hasElf in new[] { false, true })
        {
            await PlayWithHiddenCards("Wrath of God", "Island", hasElf);
            await PlayWithHiddenCards("Island", "Wrath of God", hasElf);
        }

        async Task PlayWithHiddenCards(string inHand, string inLibrary, bool hasElf)
        {
            using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, seed: 661);
            var you = game.Alice;
            game.SetTurn(you);
            var spell = game.Place(you, "Elven Ambush", ZoneType.Hand);
            game.Place(game.Bob, "Llanowar Elves");
            game.Place(you, "Grizzly Bears");
            if (hasElf) game.Place(you, "Llanowar Elves");
            game.AddMana(you, "3G");
            game.Place(game.Bob, inHand, ZoneType.Hand);
            game.Place(game.Bob, inLibrary, ZoneType.Library);
            IPlayerAgent bot = shipped
                ? new BotPlayerAgent(you, new BotConfig("Burn", RandomSeed: 661, PrioritySearchEnabled: false))
                : new HeuristicBotAgent();

            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            if (!hasElf)
            {
                Assert.IsNotType<PriorityAction.CastSpell>(action);
                return;
            }
            var choice = Assert.IsType<PriorityAction.CastSpell>(action);
            Assert.Same(spell, choice.Card);
            Assert.True(await game.ActAsync(you, choice));
            await game.ResolveAsync();
            Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), token => token.IsToken);
        }
    }

    // CR 608.2h, 800.4a: an opponent who leaves while the spell waits is not counted as it resolves.
    [Fact]
    public async Task AnOpponentWhoLeftTheGameIsNotCounted()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, "Tyranid Invasion", "3G");
        using (game.Game.EnterScope()) game.Carol.LifeTotal = 1;
        await ScenarioKit.Cast(game, you, "Shock", "R", game.Carol);
        await game.ResolveAsync();

        Assert.True(game.Carol.HasLost);
        Assert.Equal(2, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
    }

    // CR 601.2a: a spell that counts the hand has left it.
    [Theory]
    [InlineData(0, false)]
    [InlineData(4, true)]
    public async Task BotsDoNotCountTheSpellInTheirHand(int others, bool casts)
    {
        foreach (var shipped in new[] { false, true })
        {
            using var game = new TestGame(seed: 7632);
            var you = game.Alice;
            game.SetTurn(you);
            var spell = game.Place(you, "Spontaneous Generation", ZoneType.Hand);
            for (var i = 0; i < others; i++) game.Place(you, "Shivan Dragon", ZoneType.Hand);
            game.AddMana(you, "3G");
            IPlayerAgent bot = shipped
                ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 7632, Strategy: "heuristic"))
                : new HeuristicBotAgent();

            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            Assert.Equal(casts, action is PriorityAction.CastSpell cast && cast.Card == spell);
        }
    }

    // No pool card prints more than one token for each object yet; the reader accepts the wording (CR 608.2h).
    [Theory]
    [InlineData("Create two 1/1 white Soldier creature tokens for each land you control.", 6)]
    [InlineData("For each land you control, create three Treasure tokens.", 9)]
    [InlineData("Domain — Create two 1/1 white Soldier creature tokens for each basic land type among lands you control.", 4)]
    public async Task APrintedNumberIsMadeForEachObjectInOneBatch(string words, int expected)
    {
        var result = DefinitionGenerator.Generate(new CardEntity
        {
            Name = "Counted batch fixture", Layout = "normal", TypeLine = "Sorcery", ManaCost = "{W}", OracleText = words,
            JoinedPool = "2026-12-07",
        });
        Assert.True(result.Card is not null, string.Join(", ", result.Refusals));
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        foreach (var land in new[] { "Plains", "Plains", "Island" }) game.Place(you, land);
        Card card;
        using (game.Game.EnterScope())
            card = game.Place(you, Assert.IsAssignableFrom<Card>(DefinitionBuild.Build(result.Card!.Definition, you)), ZoneType.Hand);
        game.AddMana(you, "W");
        Assert.True(await game.CastAsync(you, card));
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }).ToArray();
        Assert.Equal(expected, entries.Length);
        Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
    }

    [Theory]
    [InlineData("Krenko, Mob Boss", "", "", 1)]
    [InlineData("Charisma Bobblehead", "4", "", 1)]
    [InlineData("Morcant's Eyes", "4GG", "Llanowar Elves,Llanowar Elves,Llanowar Elves,Llanowar Elves,Llanowar Elves", 6)]
    [InlineData("Broodspinner", "4BG", "Ornithopter,Forest,Shock,Divination", 5)]
    public async Task BotsUseAnAbilityWhoseSourceIsPartOfItsCount(string name, string mana, string graveyard, int tokens)
    {
        foreach (var seats in new[] { 2, 4 })
            foreach (var shipped in new[] { false, true })
            {
                using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, seed: 7632);
                var you = game.Alice;
                game.SetTurn(you, StepStateType.PostCombatMain);
                var source = (Permanent)game.Place(you, name);
                source.ClearSummoningSickness();
                foreach (var card in graveyard.Split(',', StringSplitOptions.RemoveEmptyEntries)) game.Place(you, card, ZoneType.Graveyard);
                if (mana.Length > 0) game.AddMana(you, mana);
                IPlayerAgent bot = shipped
                    ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 7632, Strategy: "heuristic"))
                    : new HeuristicBotAgent();

                var choice = Assert.IsType<PriorityAction.ActivateAbility>(
                    await bot.ChoosePriorityActionAsync(game.Context(you)));
                Assert.Same(source, choice.Ability.Source);
                Assert.True(await game.ActAsync(you, choice));
                await game.ResolveAsync();
                Assert.Equal(tokens, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(token => token.IsToken));
            }
    }

    [Theory]
    [InlineData("Elven Ambush", true)]
    [InlineData("Elvish Promenade", false)]
    public async Task SeededFourBotGameCastsAndResolvesAnElfBatch(string name, bool shipped)
    {
        const int seed = 661;
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var you = game.Alice;
        for (var index = 0; index < game.Players.Count; index++)
        {
            var player = game.Players[index];
            game.SetAgent(player, shipped == (index % 2 == 0)
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + index, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            game.Place(player, "Grizzly Bears");
        }
        game.Place(you, "Llanowar Elves");
        for (var i = 0; i < 4; i++) game.Place(you, "Forest");
        var spell = game.Place(you, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<CardMovedEvent>();

        var result = await game.PlayOnAsync(you, turn: 1, lastTurn: 8).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Contains(casts, cast => cast.Spell.Card == spell);
        Assert.Contains(moves, move => move.ToZone == ZoneType.Battlefield
            && move.Card is Permanent { Name: "Elf Warrior Token", IsToken: true } && move.LkiController == you);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FlurryCountsAnUndeclaredAttackerAndProducesBlockers(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var defender = game.Alice;
        var attacker = game.Bob;
        game.SetTurn(attacker, StepStateType.DeclareAttackers);
        var declared = (Permanent)game.Place(attacker, "Grizzly Bears");
        var combat = LiveAttack.Declare(attacker, defender, declared);
        var inserted = (Permanent)game.Place(attacker, "Grizzly Bears");
        inserted.MarkAsToken();
        combat.PutAttacking(inserted, AttackTarget.Player(defender));
        game.Place(attacker, "Hill Giant");
        game.Place(defender, "Grizzly Bears");

        await ScenarioKit.Cast(game, defender, "Flurry of Wings", "GWU");
        await game.ResolveAsync();

        var blockers = defender.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(2, blockers.Length);
        Assert.All(blockers, token => Assert.True(CombatAbilities.HasFlying(token)));
        LiveAttack.Block(blockers[0], inserted);
        Assert.True(inserted.IsBlocked());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConvergeCountsTheActualPaymentButNoPaymentForTheCopy(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, "Unified Front", "WUBC");
        await ScenarioKit.Cast(game, game.Bob, "Twincast", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(3, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
        Assert.DoesNotContain(game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
    }

    [Fact]
    public async Task RetargetedCopyCountsItsControllersCreaturesAfterReturningTheNewTarget()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var copier = game.Bob;
        game.SetTurn(you);
        game.Place(you, "Llanowar Elves");
        game.Place(you, "Llanowar Elves");
        game.Place(copier, "Llanowar Elves");
        var copyTarget = game.Place(copier, "Llanowar Elves");
        var originalTarget = game.Place(game.Carol, "Grizzly Bears");

        var count = new QuantityDef.InView(Quantity.Count(
            Selector.Permanents(ObjectFilter.YouControl & ObjectFilter.Is(CardType.Creature))));
        var steps = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.ReturnToOwnersHand(new Affected.Target(0)),
            new EffectDef.CreateCreatureTokens(count, 1, 1, ManaColor.Green, Seq.Of(CardSubtype.Warrior), default)));
        var definition = CardDefinition.Instant("Return and count fixture", "{G}")
            .Spell(targets => targets.Target(TargetSpec.Creature()), steps).Build();
        var spell = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);

        game.AddMana(you, "G");
        Assert.True(await game.CastAsync(you, spell, originalTarget));
        await ScenarioKit.Cast(game, copier, "Twincast", "UU", game.Services.Stack.Top!);
        game.Script(copier).QueueTargets([copyTarget]);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, copyTarget.Zone);
        Assert.Equal(ZoneType.Hand, originalTarget.Zone);
        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true });
        Assert.Collection(entries.GroupBy(move => move.Simultaneous),
            copy =>
            {
                Assert.Same(copier, Assert.IsAssignableFrom<Permanent>(Assert.Single(copy).ArrivedCard).Controller);
            },
            original =>
            {
                Assert.NotNull(original.Key);
                Assert.Equal(2, original.Count());
                Assert.All(original, move => Assert.Same(you, Assert.IsAssignableFrom<Permanent>(move.ArrivedCard).Controller));
            });
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 3)]
    public async Task BrasssBountyCountsOnlyControlledLandsInOneBatch(int seats, int lands)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        for (var i = 0; i < lands; i++)
            ScenarioKit.Steal(game, game.Bob, you, "Forest");
        game.Place(you, "Grizzly Bears");
        foreach (var foe in game.Players.Where(seat => seat != you))
            game.Place(foe, "Forest");

        var moves = game.Record<CardMovedEvent>();
        var spell = await ScenarioKit.Cast(game, you, "Brass's Bounty", "6R");
        Assert.Equal("{6}{R}", spell.ManaCost);
        Assert.True(spell.HasType(CardType.Sorcery));
        Assert.Same(you, spell.Owner);
        await game.ResolveAsync();

        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.Card is Permanent { IsToken: true }).ToArray();
        Assert.Equal(lands, entries.Length);
        if (lands > 0) Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        Assert.All(entries, move =>
        {
            var token = Assert.IsAssignableFrom<Permanent>(move.Card);
            Assert.Equal("Treasure Token", token.Name);
            Assert.Same(you, token.Controller);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task CountsEachCardOnceEvenWithBothSpellTypes(int cards)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var both = CardDefinition.Sorcery("Fixture both spell types", "").WithType(CardType.Instant).Build();
        for (var i = 0; i < cards; i++)
            game.Place(you, DefinitionBuild.Build(both, you), ZoneType.Graveyard);
        game.Place(game.Bob, "Shock", ZoneType.Graveyard);
        game.Place(you, "Island", ZoneType.Graveyard);

        await ScenarioKit.Cast(game, you, "Rise from the Tides", "5U");
        await game.ResolveAsync();

        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(cards, tokens.Length);
        Assert.All(tokens, token => Assert.True(token.IsTapped));
    }
}
