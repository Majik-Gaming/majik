using Majik.Core.CardData;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticFlashbackGrantInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovingTheReadAbilityRemovesItsCast(bool duringYourTurn)
    {
        var name = duringYourTurn ? Return : Lier;
        var reader = new StaticFlashbackGrantFamily();
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(printed), p => reader.Read(printed, p) is not null);
        var reading = Assert.IsType<LineReading>(reader.Read(printed, line));
        Assert.True(LineText.Prints(reader.TryRender(reading)!, line.RecordText, printed));
        var abilities = reader.Define(reading)!.Value;
        Assert.Equal(new StaticFlashbackGrantDef(duringYourTurn), Assert.Single(abilities));

        foreach (var include in new[] { false, true })
        {
            using var game = NewGame(2);
            var you = game.Alice;
            var definition = CardDefinition.Enchantment("Flashback grant fixture", "{1}");
            if (include) foreach (var ability in abilities) definition.WithAbility(ability);
            game.Enter(you, DefinitionBuild.Build(definition.Build(), you));
            var card = game.Place(you, Instant, ZoneType.Graveyard);
            game.AddMana(you, "{1}{W}");
            if (!include)
            {
                Assert.Empty(Offers(game, you, card));
                continue;
            }
            Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, card))));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Exile, card.Zone);
        }
    }

    [Fact]
    public async Task TheBackFaceCanBeAnInstantEvenIfTheFrontIsACreature()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        game.Enter(you, Lier);
        var card = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        card.MdfcState = new MdfcState(card.Name, "Back face instant",
            MdfcFace.Spell("Back face instant", "{U}", [CardType.Instant],
                _ => new Instant("Back face instant", "{U}"),
                static (_, _, _, _) => new SpellDefinition([], false, [], _ => [])));
        game.AddMana(you, "{U}");
        game.SetTurn(game.Bob, StateMachine.StepStateType.End);

        var offer = Assert.Single(Offers(game, you, card));
        Assert.True(offer.MdfcBackFace);
        Assert.Equal("{U}", offer.AlternativeCost!.AlternativeManaCost.ToBraceString());
        Assert.True(await game.ActAsync(you, offer));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.True(you.ManaPool.IsEmpty);
    }

    [Fact]
    public void TheReaderLeavesClassifiedTemporaryAndConditionalSelfGrantsOpen()
    {
        var reader = new StaticFlashbackGrantFamily();
        foreach (var name in new[] { "Iroh, Grand Lotus", "Past in Flames", "Viral Spawning" })
        {
            var card = EmbeddedCardRepository.Shared.GetByName(name)!;
            Assert.DoesNotContain(PrintedLines.Of(card), line => reader.Read(card, line) is not null);
        }
    }

    [Fact]
    public void ACardReturningToTheGraveyardGetsTheCurrentGrantAfterLosingItsTemporaryOne()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        game.Enter(you, Return);
        var card = game.Place(you, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{1}{W}");
        card.GrantRuntimeFlashback(PermittedCastPrice.WithoutPayingItsManaCost);
        Assert.Equal(2, Offers(game, you, card).Count());
        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);
        Assert.Empty(Offers(game, you, card));
        game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Graveyard);
        Assert.Equal(FlashbackOrigin.Static,
            Assert.IsType<FlashbackAlternativeCost>(Assert.Single(Offers(game, you, card)).AlternativeCost).Origin);
    }
}
