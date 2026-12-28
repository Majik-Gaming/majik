using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class DiscardReflexiveInAGameTests
{
    private const string Seven = "Seven of Nine, Tertiary Adjunct";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADiscardMakesASeparateTargetedAbility(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ["Island"]));
        var source = Install(game);
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        var discarded = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueFromHand(discarded);

        ability.TargetRequests.Should().BeEmpty();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        discards.Should().BeEmpty();
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        game.Leave(source, ZoneType.Exile);
        var target = (Permanent)game.Place(game.Players[^1], "Sol Ring");
        game.Script(game.Alice).QueueTargets([target]);

        await ResolveActivation(game);
        discards.Should().ContainSingle().Which.Card.Should().BeSameAs(discarded);
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        await CounterAbilityGame.PutPending(game, game.Alice);
        game.Services.Stack.GetAll().Should().ContainSingle();
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle();
        target.Counters.Count(CounterType.Charge).Should().Be(0);

        await game.ResolveAsync();

        target.Counters.Count(CounterType.Charge).Should().Be(2);
    }

    [Theory]
    [InlineData("land")]
    [InlineData("hidden")]
    [InlineData("prevented")]
    [InlineData("exiled")]
    [InlineData("no target")]
    [InlineData("blink")]
    [InlineData("countered")]
    public async Task TheDiscardAndTheTriggerHaveIndependentRules(string caseName)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var source = Install(game);
        var card = game.Place(game.Alice, caseName == "land" ? "Wastes" : "Shock", ZoneType.Hand);
        var target = caseName == "no target" ? null : (Permanent)game.Place(game.Bob, "Sol Ring");
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        if (caseName is "hidden" or "prevented" or "exiled")
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => intent.FromZone == ZoneType.Hand && intent.Card == card,
                (intent, _) => caseName == "prevented" ? null : intent with
                {
                    ToZone = caseName == "hidden" ? ZoneType.Library : ZoneType.Exile,
                }, oneShot: true));
        game.Script(game.Alice).QueueFromHand(card);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await ResolveActivation(game);

        var fired = caseName is not ("land" or "hidden" or "prevented");
        game.Services.Triggers.PendingCount.Should().Be(fired ? 1 : 0);
        if (fired) game.Script(game.Alice).QueueTargets(target is null ? [] : [target]);
        await CounterAbilityGame.PutPending(game, game.Alice);
        if (caseName == "no target")
            game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().BeEmpty();
        game.Services.Stack.Count.Should().Be(fired ? 1 : 0);
        if (caseName == "blink")
        {
            game.Leave(target!, ZoneType.Exile);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(target!, ZoneType.Exile, ZoneType.Battlefield, controller: game.Bob);
        }
        if (caseName == "countered")
            await ScenarioKit.Cast(game, game.Bob, "Stifle", "U", game.Services.Stack.Top!);
        await game.ResolveAsync();

        if (target is not null) target.Counters.Count(CounterType.Charge).Should().Be(caseName == "exiled" ? 2 : 0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheBotsTradeAnExcessSpellOnlyForUsefulCounters(bool clientBot, bool usefulTarget)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var source = Install(game);
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Island");
        var spell = game.Place(game.Alice, "Colossal Dreadmaw", ZoneType.Hand);
        var target = (Permanent)game.Place(game.Alice, usefulTarget ? "Adaptive Training Post" : "Sol Ring");
        target.Counters.Add(CounterType.Charge, 1);
        var rival = (Permanent)game.Place(game.Bob, "Adaptive Training Post");
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        var discards = game.Record<DiscardedEvent>();
        IPlayerAgent bot = clientBot ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();

        (discards.Single().Card == spell).Should().Be(usefulTarget);
        target.Counters.Count(CounterType.Charge).Should().Be(usefulTarget ? 3 : 1);
        rival.Counters.Count(CounterType.Charge).Should().Be(0);
    }

    [Theory, SecondEffectCase]
    [InlineData(4)]
    public async Task AGraveyardReplacementStillLetsSevenOfNineTrigger(int seats)
    {
        using var seatFloor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, Seven);
        source.ClearSummoningSickness();
        var card = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var target = (Permanent)game.Place(game.Carol, "Sol Ring");
        await ScenarioKit.PutReplacement(game, game.Bob, "Rest in Peace");
        game.Script(game.Alice).QueueFromHand(card);
        game.Script(game.Alice).QueueTargets([target]);

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        target.Counters.Count(CounterType.Charge).Should().Be(2);
    }

    private static async Task ResolveActivation(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }

    private static Permanent Install(TestGame game)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Seven)!;
        var family = new ActivatedLootFamily();
        var line = PrintedLines.Of(card).Single(printed => printed.Number == 1);
        var reading = family.Read(card, line.RecordText);
        reading.Should().NotBeNull();
        var definition = CardDefinition.Enchantment("Reflexive loot fixture", "{0}")
            .WithAbility(family.Define(reading!)!.Value.Single());
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
    }
}
