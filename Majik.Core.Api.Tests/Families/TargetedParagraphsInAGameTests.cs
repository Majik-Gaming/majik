using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Two paragraphs that each declare a target, on one spell (<see cref="SpellParagraphs"/>): the targets are chosen
/// as it is cast (CR 601.2c), the paragraphs are followed in printed order (CR 608.2c), and a target that became illegal is
/// left out while the rest is done (CR 608.2b). No card of the pool is composed this way yet, so the card is a fixture built
/// by the generator from its printed text.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TargetedParagraphsInAGameTests
{
    private const string Twice = "Destroy target creature.\nExile target nonland permanent.\nDraw a card.";

    private sealed record Cast(TestGame Game, Card Spell, Permanent First, Permanent Second, List<CardDrawnEvent> Drawn);

    private static async Task<Cast> CastAt(int seats, bool same = false)
    {
        var row = new CardEntity { Name = "Zz Fixture Spell", TypeLine = "Instant", OracleText = Twice, ManaCost = "{B}", Layout = "normal" };
        var generated = DefinitionGenerator.Generate(row);
        generated.Refusals.Should().BeEmpty();
        var definition = generated.Card!.Definition;
        var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: seats > 2 ? new() : null);
        var spell = (Card)DefinitionBuild.Build(definition, game.Alice);
        game.Place(game.Alice, spell, ZoneType.Hand);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = same ? first : (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var drawn = game.Record<CardDrawnEvent>();
        game.AddMana(game.Alice, "B");
        (await game.CastAsync(game.Alice, spell, first, second)).Should().BeTrue();
        return new(game, spell, first, second, drawn);
    }

    private static void Leave(Cast cast, Permanent permanent)
    {
        using (cast.Game.Game.EnterScope())
            cast.Game.Services.Zones.MoveCard(permanent, ZoneType.Battlefield, ZoneType.Hand, permanent.Owner!);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task EachParagraphActsOnItsOwnTarget(int seats)
    {
        var cast = await CastAt(seats);
        using var game = cast.Game;

        await game.ResolveAsync();

        cast.First.Zone.Should().Be(ZoneType.Graveyard);
        cast.Second.Zone.Should().Be(ZoneType.Exile);
        cast.Drawn.Should().ContainSingle();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnIllegalTargetIsLeftOut_AndTheRestIsDone(bool first)
    {
        var cast = await CastAt(2);
        using var game = cast.Game;
        Leave(cast, first ? cast.First : cast.Second);

        await game.ResolveAsync();

        (first ? cast.First : cast.Second).Zone.Should().Be(ZoneType.Hand);
        (first ? cast.Second : cast.First).Zone.Should().Be(first ? ZoneType.Exile : ZoneType.Graveyard);
        cast.Drawn.Should().ContainSingle();
    }

    [Fact]
    public async Task WithEveryTargetIllegal_NothingIsDone()
    {
        var cast = await CastAt(2);
        using var game = cast.Game;
        Leave(cast, cast.First);
        Leave(cast, cast.Second);

        await game.ResolveAsync();

        cast.Drawn.Should().BeEmpty();
        cast.Spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 601.2c, 400.7: one permanent may be the target of both "target"s; once destroyed it is not there to exile.
    [Fact]
    public async Task OnePermanentAsBothTargets_IsDestroyed_AndNotExiledFromTheGraveyard()
    {
        var cast = await CastAt(2, same: true);
        using var game = cast.Game;

        await game.ResolveAsync();

        cast.First.Zone.Should().Be(ZoneType.Graveyard);
        cast.Drawn.Should().ContainSingle();
    }
}
