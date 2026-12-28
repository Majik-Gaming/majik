using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PairedDrawInAGameTests
{
    [Fact]
    public async Task AModalSpellUsesTheSamePairedDrawAndTarget()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var mode = DrawMode(game);
        var selected = Assert.IsType<EffectDef.Modal>(mode.Frame.Effect).Modes[1];
        Assert.Equal(TargetSpec.Opponent(), Assert.Single(selected.Targets));
        Assert.Equal(new EffectDef.PlayersDraw(new Drawers.YouAnd(new Drawers.Target(0)), QuantityDef.Of(2)),
            selected.Effect);

        var opponent = game.Players[^1];
        foreach (var player in game.Players) Stock(game, player, 3);
        game.AddMana(game.Alice, "U");
        game.Script(game.Alice).QueueMode(1);
        var drawn = game.Record<CardDrawnEvent>();

        Assert.True(await game.CastAsync(game.Alice, mode.Spell, opponent));
        await game.ResolveAsync();

        Assert.Equal([game.Alice, game.Alice, opponent, opponent], drawn.Select(draw => draw.Player));
    }

    [Fact]
    public void ACarrierCanAllocateTheOpponentsSlotAfterAnEarlierTarget()
    {
        const string words = "You and target opponent each draw two cards";
        var saga = EmbeddedCardRepository.Shared.GetByName("Unification")!;
        var grammar = Grammar.Engine.Start(saga);
        Assert.Equal(0, grammar.DeclareTarget(TargetSpec.Player()));
        var parsed = Assert.IsType<EffectDef.PlayersDraw>(PairedDrawPhrase.Read(new Phrase(words, saga), grammar));

        Assert.Equal(new Drawers.YouAnd(new Drawers.Target(1)), parsed.Who);
        Assert.Equal(TargetSpec.Opponent(), grammar.Targets[1]);
        Assert.Equal("you and target opponent each draw two cards", PairedDrawPhrase.Render(parsed, slot: 1));
        Assert.Null(PairedDrawPhrase.Render(parsed, slot: 0));
        Assert.Null(PairedDrawPhrase.Read(new Phrase(words + ", then discard a card", saga), grammar));
        Assert.Equal(2, grammar.Targets.Count);
    }

    private static (SpellDef Frame, ICard Spell) DrawMode(TestGame game)
    {
        var card = new CardEntity
        {
            Name = "Draw Mode Fixture",
            TypeLine = "Instant",
            ManaCost = "{U}",
            Layout = "normal",
            OracleText = "Choose one —\n• Creatures you control gain indestructible until end of turn.\n• You and target opponent each draw two cards.",
        };
        var family = new ModalSpellFamily();
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == 1);
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        var frame = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        var definition = CardDefinition.Instant(card.Name, "{U}").WithSpell(frame).Build();
        return (frame, game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand));
    }
}
