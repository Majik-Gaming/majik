using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Create a token that's a copy of ..." as a spell instruction, in real games (CR 707.2, 707.9, 608.2b, 704.5j,
/// 614.16): what the token takes from the original, what it does as it enters, and what an illegal or gone target makes.</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("flashback, the legend rule and concession of a token copy, judged by the rules and not by each card's line game")]
public sealed class TokenCopySpellInAGameTests
{
    private static TestGame Game(int seats = 2)
    {
        TestSeat? Seat(int number) => seats >= number ? new TestSeat() : null;
        return new(new TestSeat(Deck: ScenarioKit.Library), Seat(2), Seat(3), dave: Seat(4));
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name, ZoneType.Battlefield);
        card.ClearSummoningSickness();
        return card;
    }

    private static Permanent[] Tokens(Player player) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.IsToken)];

    private static string Braces(string mana) => string.Concat(mana.Select(c => $"{{{c}}}"));

    private static (int Power, int Toughness) Size(TestGame game, Permanent permanent)
    {
        var values = (CreatureCharacteristics)game.Services.Effects.Compute(permanent);
        return (values.Power, values.Toughness);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CountersAndAurasAreNotCopied(int seats)
    {
        using var game = Game(seats);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        bears.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var aura = Put(game, game.Alice, "Unholy Strength");
        aura.AttachTo(bears);

        await ScenarioKit.Cast(game, game.Alice, "Self-Reflection", "4UU", bears);
        await game.ResolveAsync();

        var token = Tokens(game.Alice).Should().ContainSingle().Which;
        Size(game, token).Should().Be((2, 2));
        token.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.AttachedTo == token).Should().BeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfACopy_KeepsTheException_AndATokenMayBeCopied(int seats)
    {
        using var game = Game(seats);
        var bears = Put(game, game.Alice, "Grizzly Bears");

        await ScenarioKit.Cast(game, game.Alice, "Irenicus's Vile Duplication", "3U", bears);
        await game.ResolveAsync();
        var first = Tokens(game.Alice).Should().ContainSingle().Which;
        first.HasEffectiveKeyword("Flying").Should().BeTrue();

        await ScenarioKit.Cast(game, game.Alice, "Cackling Counterpart", "1UU", first);
        await game.ResolveAsync();

        Tokens(game.Alice).Should().HaveCount(2)
            .And.OnlyContain(t => t.HasEffectiveKeyword("Flying") && t.Name == "Grizzly Bears");
        bears.HasEffectiveKeyword("Flying").Should().BeFalse("the original is not changed");
    }

    [Theory]
    [InlineData("Cackling Counterpart", "1UU", 1)]
    [InlineData("Multiversal Recruitment", "3U", 2)]
    [InlineData("Irenicus's Vile Duplication", "3U", 2)]
    public async Task TheLegendRuleAppliesUnlessTheCopySaysItIsNotLegendary(string spell, string mana, int stay)
    {
        using var game = Game();
        var isamaru = Put(game, game.Alice, "Isamaru, Hound of Konda");

        await ScenarioKit.Cast(game, game.Alice, spell, mana, isamaru);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == "Isamaru, Hound of Konda").Should().HaveCount(stay);
    }

    [Fact]
    public async Task ACopyOfTheNotLegendaryToken_IsNotLegendaryEither()
    {
        using var game = Game();
        var isamaru = Put(game, game.Alice, "Isamaru, Hound of Konda");
        await ScenarioKit.Cast(game, game.Alice, "Multiversal Recruitment", "3U", isamaru);
        await game.ResolveAsync();

        await ScenarioKit.Cast(game, game.Alice, "Cackling Counterpart", "1UU", Tokens(game.Alice).Single());
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == "Isamaru, Hound of Konda").Should().HaveCount(3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheTokensOwnEnterAbility_Triggers(int seats)
    {
        using var game = Game(seats);
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        var drawn = game.Alice.Zones.Hand.GetCards().Count();

        await ScenarioKit.Cast(game, game.Alice, "Self-Reflection", "4UU", visionary);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Count().Should().Be(drawn + 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATargetThatLeft_MakesNoToken(int seats)
    {
        using var game = Game(seats);
        var bears = Put(game, game.Alice, "Grizzly Bears");

        var spell = await ScenarioKit.Cast(game, game.Alice, "Cackling Counterpart", "1UU", bears);
        ScenarioKit.Leave(game, bears);
        await game.ResolveAsync();

        Tokens(game.Alice).Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Cackling Counterpart", "5UU", "1UU", 2)]
    [InlineData("Cackling Counterpart", "5UU", "1UU", 4)]
    [InlineData("Self-Reflection", "3U", "4UU", 2)]
    [InlineData("Self-Reflection", "3U", "4UU", 4)]
    [InlineData("Multiversal Recruitment", "5UU", "3U", 2)]
    [InlineData("Multiversal Recruitment", "5UU", "3U", 4)]
    public async Task Flashback_MakesAnotherToken_AndExilesTheCard(string spell, string flashback, string printed, int seats)
    {
        using var game = Game(seats);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var card = await ScenarioKit.Cast(game, game.Alice, spell, printed, bears);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);

        game.AddMana(game.Alice, flashback);
        game.Script(game.Alice).QueueTargets([bears]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse(Braces(flashback))))))
            .Should().BeTrue($"{spell} is cast with flashback");
        await game.ResolveAsync();

        Tokens(game.Alice).Should().HaveCount(2);
        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ATokenDoubler_DoublesTheCopies(int doublers)
    {
        using var game = Game();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        for (var i = 0; i < doublers; i++) await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");

        await ScenarioKit.Cast(game, game.Alice, "Cackling Counterpart", "1UU", bears);
        await game.ResolveAsync();

        Tokens(game.Alice).Should().HaveCount(1 << doublers);
    }

    [Fact]
    public async Task TwoDifferentTokenReplacements_AskTheControllerForTheirOrder()
    {
        using var game = Game();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) => intent with { Count = intent.Count * 2 }));
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) => intent with { Count = intent.Count + 1 }));
        game.Script(game.Alice).QueueReplacementOrder(1);

        await ScenarioKit.Cast(game, game.Alice, "Cackling Counterpart", "1UU", bears);
        await game.ResolveAsync();

        game.Script(game.Alice).ReplacementOrdersAsked.Should().ContainSingle().Which.Should().HaveCount(2);
        Tokens(game.Alice).Should().HaveCount(3, "she chose doubling first, then one more (CR 616.1)");
    }

    // CR 616.1: a bot answers the same question.
    [Fact]
    public async Task ABot_ChoosesTheOrderOfTwoTokenReplacements()
    {
        using var game = Game();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) => intent with { Count = intent.Count * 2 }));
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) => intent with { Count = intent.Count + 1 }));
        await ScenarioKit.Cast(game, game.Alice, "Cackling Counterpart", "1UU", bears);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false)));

        await game.ResolveAsync();

        Tokens(game.Alice).Should().HaveCount(4, "it takes the first offered, one more and then double");
    }

    // CR 800.4a: the tokens of a player who leaves go with them, and their spell on the stack makes none.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheCasterConcedes_NoTokenIsLeft(bool resolvedFirst)
    {
        using var game = Game(4);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Cackling Counterpart", "1UU", bears);
        if (resolvedFirst)
        {
            await game.ResolveAsync();
            Tokens(game.Alice).Should().ContainSingle();
        }

        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();

        game.Players.SelectMany(Tokens).Should().BeEmpty();
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // A copy of the game with the spell on the stack resolves it as the game does.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkedGameWithTheSpellOnTheStack_MakesTheSameToken(int seats)
    {
        using var game = Game(seats);
        var isamaru = Put(game, game.Alice, "Isamaru, Hound of Konda");
        await ScenarioKit.Cast(game, game.Alice, "Irenicus's Vile Duplication", "3U", isamaru);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        await game.ResolveAsync();

        foreach (var player in new[] { fork.State.PlayerFor(game.Alice), game.Alice })
        {
            var token = Tokens(player).Should().ContainSingle().Which;
            token.Name.Should().Be("Isamaru, Hound of Konda");
            token.HasEffectiveKeyword("Flying").Should().BeTrue();
            player.Zones.Battlefield.GetCards().Where(c => c.Name == token.Name).Should().HaveCount(2);
        }
    }
}
