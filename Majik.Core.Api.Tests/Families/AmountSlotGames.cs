using FluentAssertions;
using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AmountSlotGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CountsWhenItResolvesAndKeepsTheBonus(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        using var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
        game.SetTurn(game.Alice);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var first = game.Place(game.Alice, "Hill Giant");
        var second = game.Place(game.Alice, "Hill Giant");
        var spell = GeneratedSpell(game, "Might of the Masses");
        await Cast(game, spell, "{G}", target);
        await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Unsummon", ZoneType.Hand), "{U}", first);
        await game.ResolveAsync();

        (target.GetEffectivePower(), target.GetEffectiveToughness()).Should().Be((4, 4));

        await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Unsummon", ZoneType.Hand), "{U}", second);
        await game.ResolveAsync();

        (target.GetEffectivePower(), target.GetEffectiveToughness()).Should().Be((4, 4));
        await game.RunTurnAsync(game.Alice);
        (target.GetEffectivePower(), target.GetEffectiveToughness()).Should().Be((2, 2));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 3)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    [InlineData(4, 3)]
    public async Task WarpedPhysiqueCountsItsCastersHandAndAppliesOppositeSigns(int seats, int cards)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        using var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
        game.SetTurn(game.Alice);
        var target = (Permanent)game.Place(game.Bob, "Gigantosaurus");
        for (var i = 0; i < cards; i++) game.Place(game.Alice, "Island", ZoneType.Hand);
        var spell = GeneratedSpell(game, "Warped Physique");
        var position = game.Context(game.Alice);
        var definition = position.SpellDefinitions!(spell, game.Alice);
        _ = TurnChangePolicy.HoldsSpell(definition, spell, game.Alice, position, out var empty);
        Assert.Equal(cards == 0, empty);

        await Cast(game, spell, "{U}{B}", target);
        await game.ResolveAsync();
        game.Place(game.Alice, "Forest", ZoneType.Hand);

        Assert.Equal((10 + cards, 10 - cards), (target.GetEffectivePower(), target.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 0)]
    [InlineData(4, 2)]
    [InlineData(4, 100)]
    public async Task MutilateFixesTheCreaturesAndTheSwampCountAtResolution(int seats, int count)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        using var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
        game.SetTurn(game.Alice);
        var body = CardDefinition.Creature("Witness", "", 103, 103).Build();
        var before = (Permanent)game.Place(game.Bob, DefinitionBuild.Build(body, game.Bob));
        var spell = GeneratedSpell(game, "Mutilate");
        await Cast(game, spell, "{B}{B}{C}{C}");
        var swamps = Enumerable.Range(0, count).Select(_ => game.Place(game.Alice, "Swamp")).ToArray();
        await game.ResolveAsync();
        if (swamps.FirstOrDefault() is { } swamp) game.Leave(swamp, ZoneType.Graveyard);
        var late = (Permanent)game.Place(game.Bob, "Hill Giant");

        Assert.Equal((103 - count, 103 - count), (before.GetEffectivePower(), before.GetEffectiveToughness()));
        Assert.Equal((3, 3), (late.GetEffectivePower(), late.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData("{G}", "Target creature gets +X/+X until end of turn, where X is the number of creatures you control.", true)]
    [InlineData("{X}{G}", "Target creature gets +X/+X until end of turn, where X is the number of creatures you control.", false)]
    [InlineData("{G}", "Target creature gets +X/+X until end of turn, where X is the number of creatures you control and draw a card.", false)]
    [InlineData("{G}", "X target creatures get +1/+1 until end of turn, where X is the number of creatures you control.", false)]
    public void TheLocalAmountOnlyBindsThePrintedAxes(string cost, string text, bool reads)
    {
        var row = new CardEntity { Name = "Witness", Layout = "normal", TypeLine = "Instant", ManaCost = cost, OracleText = text };
        Assert.Equal(reads, DefinitionGenerator.Generate(row).Card is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsKeepAZeroCountedSpellAndUseItWhenItKills(bool client)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var spell = GeneratedSpell(game, "Nightmarish End");
        var target = game.Place(game.Bob, "Savannah Lions");
        foreach (var land in new[] { "Swamp", "Island", "Island" }) game.Place(game.Alice, land);
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        var choice = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(spell, choice.Card);
        await Cast(game, spell, "", target);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    private static async Task Cast(TestGame game, ICard spell, string mana, params object[] targets)
    {
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        var cast = await game.CastAsync(game.Alice, spell, targets);
        Assert.True(cast, string.Join(" ", game.Script(game.Alice).ActionsReversed));
    }

    private static ICard GeneratedSpell(TestGame game, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var read = DefinitionGenerator.Generate(row);
        read.Card.Should().NotBeNull(string.Join("; ", read.Refusals));
        return game.Place(game.Alice, DefinitionBuild.Build(read.Card!.Definition, game.Alice), ZoneType.Hand);
    }
}
