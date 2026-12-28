using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AnnouncedTokenSpellFramesInAGameTests
{
    private const string Creation = "Create X 1/1 white Soldier creature tokens.";

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    [InlineData(true, 2)]
    public async Task AModeUsesTheSameBatchAndTheSameAnnouncedX(bool client, int x)
    {
        const string text = "Choose one —\n• " + Creation + "\n• You gain 1 life.";
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var card = Place(game, new ModalSpellFamily(), text);
        var you = game.Alice;
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        game.SetAgent(you, agent);
        game.SetTurn(you);
        game.AddMana(you, x == 0 ? "W" : "2W");
        var life = you.LifeTotal;
        Assert.True(await game.CastAsync(you, card));
        await game.ResolveAsync();
        Assert.Equal(x, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
        Assert.Equal(life + (x == 0 ? 1 : 0), you.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheKickedSpellUsesOneXAfterReservingItsKicker(bool client)
    {
        const string text = "Draw a card. If this spell was kicked, create X 1/1 white Soldier creature tokens instead.";
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var card = Place(game, new InstructionSpellFamily(), text, kicked: true);
        var you = game.Alice;
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        game.SetAgent(you, agent);
        var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card));
        game.SetTurn(you);
        game.AddMana(you, "1W");
        Assert.False(CastJudge.WorthKicking(game.Context(you), card, [kicker]));
        game.AddMana(you, "2");
        var ctx = game.Context(you);
        Assert.True(CastJudge.WorthKicking(ctx, card, [kicker]));
        var definition = ctx.SpellDefinitions!(card, you)!.AsAnnounced([kicker]);
        Assert.Equal(2, AnnouncedTokenPolicy.ChooseX(ctx, card, definition, additional: [kicker]));
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])));
        await game.ResolveAsync();
        Assert.Equal(2, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
    }

    private static Card Place(TestGame game, WholeLineFamily reader, string text, bool kicked = false)
    {
        var row = new CardEntity { Name = "Token spell fixture", TypeLine = "Instant", ManaCost = "{X}{W}", OracleText = text };
        var line = Assert.Single(PrintedLines.Of(row), line => line.Number > 0);
        var reading = reader.Read(row, line);
        Assert.NotNull(reading);
        var spell = reader.DefineSpell(reading);
        Assert.NotNull(spell);
        var builder = CardDefinition.Instant(row.Name, row.ManaCost!).WithSpell(spell);
        if (kicked) builder.WithAbility(new KickerDef("{1}"));
        return game.Place(game.Alice, Assert.IsAssignableFrom<Card>(DefinitionBuild.Build(builder.Build(), game.Alice)), ZoneType.Hand);
    }
}
