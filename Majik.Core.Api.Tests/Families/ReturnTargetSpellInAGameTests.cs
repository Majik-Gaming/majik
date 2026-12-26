using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Exercises the ordered stack interaction with fixed cards; the instruction proof sweeps the partition.")]
[WholeCards.OwnCardRows("Which spell on the stack each bot names for a copy or a return.")]
public sealed class ReturnTargetSpellInAGameTests
{
    internal const string Reversal = "Narset's Reversal";
    internal const string Reprieve = "Reprieve";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReversalCopiesBeforeReturningTheExactSpell(int seats)
    {
        using var game = WithCard(seats, Reversal);
        game.SetTurn(game.Bob);
        game.Place(game.Alice, "Murmuring Mystic");
        game.Script(game.Bob).QueueX(3);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Blaze", ZoneType.Hand), "3R", game.Alice);
        var interveningCaster = seats == 4 ? game.Carol : game.Bob;
        var unrelated = await CannotBeCounteredGames.Cast(game, interveningCaster,
            game.Place(interveningCaster, "Opt", ZoneType.Hand), "U");
        var copied = game.Record<SpellCopiedEvent>();
        var countered = game.Record<SpellCounteredEvent>();
        var order = new List<string>();
        game.Services.EventBus.Subscribe<SpellCopiedEvent>(_ => order.Add("copy"));
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (ReferenceEquals(move.Card, original.Card) && move.ToZone == ZoneType.Hand) order.Add("return");
        });
        var newTarget = seats == 4 ? game.Carol : game.Bob;
        await ScenarioKit.Cast(game, game.Alice, Reversal, "UU", original);
        game.Script(game.Alice).QueueTargets([newTarget]);

        await game.ResolveAsync();

        var copy = copied.Should().ContainSingle().Which.Spell.Should().BeOfType<Spell>().Subject;
        copy.ChosenX.Should().Be(3);
        copy.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(newTarget);
        copy.Controller.Should().BeSameAs(game.Alice);
        order.Should().Equal("copy", "return");
        game.Bob.Zones.Hand.GetCards().Should().Contain(original.Card);
        original.Card.Zone.Should().Be(ZoneType.Hand);
        unrelated.Card.Zone.Should().Be(ZoneType.Graveyard);
        countered.Should().BeEmpty();
        newTarget.LifeTotal.Should().Be(17);
        game.Alice.LifeTotal.Should().Be(20);
        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(card => card.Name == "Bird Illusion Token");
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ReprieveDrawsOnlyWhenTheTargetIsStillOnTheStack(int seats, bool counterFirst)
    {
        using var game = WithCard(seats, Reprieve);
        game.SetTurn(game.Bob);
        game.Place(game.Alice, "Murmuring Mystic");
        game.Script(game.Bob).QueueX(3);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        var draws = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, game.Alice, Reprieve, "1W", original);
        if (counterFirst) await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);

        await game.ResolveAsync();

        original.Card.Zone.Should().Be(counterFirst ? ZoneType.Graveyard : ZoneType.Hand);
        draws.Count(draw => draw.Player == game.Alice).Should().Be(counterFirst ? 0 : 1);
        game.Alice.LifeTotal.Should().Be(20);
        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(card => card.Name == "Bird Illusion Token");
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AnUncounterableSpellReturnsEvenWhenItCannotBeCopied(int seats, bool uncopiable)
    {
        using var game = WithCard(seats, Reversal);
        game.SetTurn(game.Bob);
        var builder = CardDefinition.Instant("Protected Fixture", "{U}").WithKeyword(KeywordMarkers.Uncounterable)
            .WithSpell(new SpellDef(default, new EffectDef.Draw(new QuantityDef.Fixed(1))));
        if (uncopiable) builder.WithKeyword(KeywordMarkers.Uncopiable);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, DefinitionBuild.Build(builder.Build(), game.Bob), ZoneType.Hand), "U");
        original.CannotBeCountered.Should().BeTrue();
        var copied = game.Record<SpellCopiedEvent>();
        var countered = game.Record<SpellCounteredEvent>();
        await ScenarioKit.Cast(game, game.Alice, Reversal, "UU", original);

        await game.ResolveAsync();

        original.Card.Zone.Should().Be(ZoneType.Hand);
        countered.Should().BeEmpty();
        copied.Should().HaveCount(uncopiable ? 0 : 1);
        game.Alice.Zones.Hand.Count.Should().Be(uncopiable ? 0 : 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReturnGoesToTheOwnerAndTheCopyRetainsKicker(int seats)
    {
        using var game = WithCard(seats, Reversal);
        game.SetTurn(game.Bob);
        var owner = seats == 4 ? game.Carol : game.Alice;
        var burst = game.Place(owner, "Burst Lightning", ZoneType.Exile);
        ExilePlayPermission.Grant(burst, game.Bob, PermittedCastPrice.ItsManaCost);
        var price = PlayPermissions.Casts(game.Bob, game.Players, game.Bob, 1).Single(way => way.Card == burst).Cost;
        game.AddMana(game.Bob, "4R");
        game.Script(game.Bob).QueueTargets([game.Alice]);
        (await game.ActAsync(game.Bob, new PriorityAction.CastSpell(burst, [], AlternativeCost: price,
            AdditionalCosts: [new KickerAdditionalCost(burst, ManaCost.Parse("4"))]))).Should().BeTrue();
        var original = (Spell)game.Services.Stack.Top!;
        var copied = game.Record<SpellCopiedEvent>();
        await ScenarioKit.Cast(game, game.Alice, Reversal, "UU", original);
        game.Script(game.Alice).QueueTargets([]);

        await game.ResolveAsync();

        ((Spell)copied.Should().ContainSingle().Which.Spell).TimesKicked.Should().Be(1);
        game.Alice.LifeTotal.Should().Be(16);
        owner.Zones.Hand.GetCards().Should().Contain(burst);
        game.Bob.Zones.Hand.GetCards().Should().NotContain(burst);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyUsesTheOriginalsModesAndItsTargetsAtResolution(int seats)
    {
        using var game = WithCard(seats, Reversal);
        game.SetTurn(game.Bob);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var redirected = game.Place(game.Alice, "Hill Giant");
        game.Script(game.Bob).QueueMode(0);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Abrade", ZoneType.Hand), "1R", bears);
        await ScenarioKit.Cast(game, game.Alice, Reversal, "UU", original);
        await ScenarioKit.Cast(game, game.Bob, "Shunt", "1RR", original);
        game.Script(game.Bob).QueueTargets([redirected]);
        game.Script(game.Alice).QueueTargets([]);
        var copied = game.Record<SpellCopiedEvent>();

        await game.ResolveAsync();

        var copy = (Spell)copied.Should().ContainSingle().Which.Spell;
        copy.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(redirected);
        bears.Zone.Should().Be(ZoneType.Battlefield);
        redirected.Zone.Should().Be(ZoneType.Graveyard);
        original.Card.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FlashbackReplacesTheReturnWithExile(int seats)
    {
        using var game = WithCard(seats, Reversal);
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Geistflame", ZoneType.Graveyard);
        for (var land = 0; land < 4; land++) game.Place(game.Bob, "Mountain");
        game.Script(game.Bob).QueueTargets([game.Alice]);
        var flashback = OfferedPriorityActions.For(game.Context(game.Bob), game.Services.Effects)
            .OfType<PriorityAction.CastSpell>().Single(way => way.Card == card);
        (await game.ActAsync(game.Bob, flashback)).Should().BeTrue();
        var original = (Spell)game.Services.Stack.Top!;
        await ScenarioKit.Cast(game, game.Alice, Reversal, "UU", original);
        game.Script(game.Alice).QueueTargets([game.Bob]);

        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        game.Bob.Zones.Hand.GetCards().Should().NotContain(card);
        game.Bob.LifeTotal.Should().Be(19);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheTargetCopyCeasesToExistAndTheNewCopyKeepsTheRedirect(int seats)
    {
        using var game = WithCard(seats, Reversal);
        game.SetTurn(game.Bob);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        await ScenarioKit.Cast(game, game.Bob, "Twincast", "UU", original);
        game.Script(game.Bob).QueueTargets([game.Bob]);
        using var scope = game.Game.EnterScope();
        var stack = game.Services.Stack;
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Bob));
        var first = (Spell)stack.Top!;
        await ScenarioKit.Cast(game, game.Alice, Reversal, "UU", first);
        game.Script(game.Alice).QueueTargets([]);

        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Alice));

        var next = (Spell)stack.Top!;
        stack.GetAll().Should().Equal(original, next);
        next.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(game.Bob);
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(18);
        game.Alice.LifeTotal.Should().Be(18);
    }

    [Theory]
    [InlineData(2, false, "heuristic")]
    [InlineData(4, true, "heuristic")]
    [InlineData(2, true, "mcts")]
    [InlineData(4, false, "heuristic")]
    public async Task TheBotReturnsAValuableOwnSpellOrAnOpposingThreat(int seats, bool own, string engine)
    {
        using var game = WithCard(seats, Reversal);
        game.SetTurn(game.Bob);
        var caster = own ? game.Alice : game.Bob;
        var victim = own ? game.Bob : game.Alice;
        var bear = game.Place(victim, "Grizzly Bears");
        var original = await CannotBeCounteredGames.Cast(game, caster,
            game.Place(caster, "Murder", ZoneType.Hand), "1BB", bear);
        if (!own)
        {
            game.Place(game.Bob, "Hill Giant");
            await ScenarioKit.Cast(game, game.Bob, "Dark Ritual", "B");
        }
        game.Place(game.Alice, Reversal, ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1, engine));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        original.Card.Zone.Should().Be(ZoneType.Hand);
        bear.Zone.Should().Be(own ? ZoneType.Graveyard : ZoneType.Battlefield);
        if (!own) game.Bob.Zones.Graveyard.GetCards().Should().Contain(card => card.Name == "Hill Giant");
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ACopiedReversalReturnsTheSpellAndTheOtherFindsNoTarget(int seats, bool returnTheReversal)
    {
        using var game = WithCard(seats, Reversal);
        game.SetTurn(game.Bob);
        foreach (var player in game.Players) game.Script(player).OtherTargets = _ => [];
        var shock = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var reversal = await CannotBeCounteredGames.Cast(game, game.Alice,
            game.Place(game.Alice, Reversal, ZoneType.Hand), "UU", shock);
        await ScenarioKit.Cast(game, game.Players[^1], returnTheReversal ? Reversal : "Twincast", "UU", reversal);

        await game.ResolveAsync();

        // One copy of Shock: the copied Reversal made it, and the first is in a hand or resolves with no target (CR 608.2b).
        game.Alice.LifeTotal.Should().Be(18);
        shock.Card.Zone.Should().Be(ZoneType.Hand);
        reversal.Card.Zone.Should().Be(returnTheReversal ? ZoneType.Hand : ZoneType.Graveyard);
    }

    // CR 400.7, 707.10: the copy is its own spell, whatever becomes of the card it was copied from.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheReturnedCardIsCastAgainWhileTheCopyWaits(int seats)
    {
        using var game = WithCard(seats, Reversal);
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Shock", ZoneType.Hand);
        var original = await CannotBeCounteredGames.Cast(game, game.Bob, card, "R", game.Alice);
        await ScenarioKit.Cast(game, game.Alice, Reversal, "UU", original);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        await CannotBeCounteredGames.Cast(game, game.Bob, card, "R", game.Alice);
        game.Services.Stack.Count.Should().Be(2);

        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(18);
        game.Bob.LifeTotal.Should().Be(18);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyThatShufflesItselfAwayLeavesTheReturnedCardInHand(int seats)
    {
        using var game = WithCard(seats, Reversal);
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Green Sun's Zenith", ZoneType.Hand);
        var original = await ScenarioKit.CastForX(game, game.Bob, card, 1, "1G");
        await ScenarioKit.Cast(game, game.Alice, Reversal, "UU", original);

        await game.ResolveAsync();

        game.Bob.Zones.Hand.GetCards().Should().Equal(card);
        game.Bob.Zones.Library.Count.Should().Be(10);
        game.Alice.Zones.Library.Count.Should().Be(10);
    }

    // The prompt holds the pool and no selector; the policy must still know the instruction and rank the spells.
    [Theory]
    [InlineData("Twincast", "UU", "heuristic", 2)]
    [InlineData("Twincast", "UU", "mcts", 4)]
    [InlineData(Reversal, "UU", "heuristic", 4)]
    [InlineData(Reversal, "UU", "mcts", 2)]
    [InlineData(Reprieve, "1W", "heuristic", 2)]
    [InlineData(Reprieve, "1W", "mcts", 4)]
    public async Task TheBotNamesTheSpellWorthMostWhereverItIsOnTheStack(string name, string mana, string engine, int seats)
    {
        using var game = WithCard(seats, name);
        game.SetTurn(game.Bob);
        var below = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Dark Ritual", ZoneType.Hand), "B");
        var large = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Jace's Ingenuity", ZoneType.Hand), "3UU");
        var above = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Dark Ritual", ZoneType.Hand), "B");
        game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        var copied = game.Record<SpellCopiedEvent>();
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1, engine));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        copied.Select(copy => ((Spell)copy.Spell).Card.Name).Should().Equal(name == Reprieve ? [] : [large.Card.Name]);
        large.Card.Zone.Should().Be(name == "Twincast" ? ZoneType.Graveyard : ZoneType.Hand);
        below.Card.Zone.Should().Be(ZoneType.Graveyard);
        above.Card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStackWithThePendingReturnSurvivesTwoForks(int seats)
    {
        using var live = WithCard(seats, Reversal);
        live.SetTurn(live.Bob);
        var original = await CannotBeCounteredGames.Cast(live, live.Bob,
            live.Place(live.Bob, "Shock", ZoneType.Hand), "R", live.Alice);
        await ScenarioKit.Cast(live, live.Bob, "Dark Ritual", "B");
        await ScenarioKit.Cast(live, live.Alice, Reversal, "UU", original);

        var fork = Fork(live.Game);
        foreach (var simulation in new[] { Fork(fork.Game), fork })
        {
            using var run = simulation.Driver.Open();
            await simulation.Driver.PriorityRoundAsync();
            simulation.Game.Players[1].Zones.Hand.GetCards().Should().ContainSingle(card => card.Name == "Shock");
            simulation.Game.Players[0].LifeTotal.Should().Be(18);
        }
        original.Card.Zone.Should().Be(ZoneType.Stack);
        live.Alice.LifeTotal.Should().Be(20);

        static SandboxGame Fork(Majik.Core.Game.Game from) => SandboxGame.From(from.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true, OtherTargets = _ => [] }, from.Services.Stack,
            from.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    internal static TestGame WithCard(int seats, string name)
    {
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!,
            typeof(ReturnTargetSpellInAGameTests));
        generated.Card.Should().NotBeNull("{0} needs a writable definition: {1}", name, string.Join(", ", generated.Refusals));
        var definitions = new Dictionary<string, CardDefinition> { [name] = generated.Card!.Definition };
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null, definitions: definitions);
    }
}
