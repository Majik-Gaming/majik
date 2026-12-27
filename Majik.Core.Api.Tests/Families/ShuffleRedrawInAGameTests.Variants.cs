using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ShuffleRedrawInAGameTests
{
    [Theory]
    [InlineData("Shuffle your hand into your library, then draw that many cards.")]
    [InlineData("Shuffle your graveyard and hand into your library, then draw seven cards.")]
    [InlineData("Each opponent shuffles their graveyard into their library, then draws a card.")]
    [InlineData("Target player shuffles their graveyard into their library.")]
    public async Task SubjectsSourcesAndCountsAreReadAndPlayed(string words)
    {
        var host = new CardEntity { Name = "Wheel fixture", TypeLine = "Sorcery", OracleText = words };
        var reader = new InstructionSpellFamily();
        var reading = Assert.IsType<Majik.Core.CardText.LineReading>(reader.Read(host, words));
        Assert.Equal(words, reader.TryRender(reading));
        await ProofRunner.For(new InstructionSpellProof()).Baseline(reading);
    }

    [Fact]
    public async Task ThatManyCountsOnlyCardsThatReachedTheLibrary()
    {
        using var game = NewTable(2);
        Stock(game);
        var diverted = game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Place(game.Alice, "Mountain", ZoneType.Graveyard);
        var draws = game.Record<CardDrawnEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == diverted && move.ToZone == ZoneType.Library,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));

        var fixture = CardDefinition.Sorcery("Counted wheel fixture", "{U}")
            .Spell(static _ => { }, new EffectDef.ShuffleRedraw(null, ShuffleSources.HandAndGraveyard, null)).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, diverted.Zone);
        Assert.Equal(2, draws.Count);
        Assert.Same(game.Alice, Assert.Single(shuffles).Player);
    }
}
