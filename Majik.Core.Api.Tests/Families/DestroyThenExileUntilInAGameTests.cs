using FluentAssertions;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class DestroyThenExileUntilInAGameTests
{
    private const string ProofFamily = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = DestroyThenExileUntilSpellGame.Partition;
    internal const string Flourish = "Transforming Flourish";
    internal const string Words = "Destroy target artifact or creature you don't control. If that permanent is destroyed this way, its controller exiles cards from the top of their library until they exile a nonland card, then they may cast that card without paying its mana cost.";

    [Fact]
    public void TheDependentClauseIsOneInstructionAndRoundTrips()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Flourish)!;
        var family = new InstructionSpellFamily();
        var reading = family.Read(card, Words);
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(Words);
        family.Uncite(family.Cite(reading!), card).Should().Be(reading);
        family.DefineSpell(reading!).Should().NotBeNull();
        var printed = Assert.Single(PrintedLines.Of(card), line => line.Number == 2);
        Assert.Single(DefinitionGenerator.Readers, reader => reader.Read(card, printed) is not null);
    }

    [Theory]
    [SecondEffectCase]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(ProofFamily, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(ProofFamily, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheControllerOfAnotherPlayersPermanentChoosesForTheirOwnLibrary(bool accept)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var target = (Permanent)game.Place(game.Carol, "Mind Stone");
        var controllersHit = OnTop(game, game.Bob, "Grizzly Bears");
        var ownersHit = OnTop(game, game.Carol, "Hill Giant");
        var castersHit = OnTop(game, game.Alice, "Forest");
        var land = OnTop(game, game.Bob, "Wastes");
        var offers = 0;
        game.Script(game.Bob).OtherOptionalAnswer = () => { offers++; return accept; };

        await CastAndResolve(game, target, () => game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob)));

        target.Zone.Should().Be(ZoneType.Graveyard);
        game.Carol.Zones.Graveyard.CardsView.Should().Contain(target);
        land.Zone.Should().Be(ZoneType.Exile);
        land.MayLookAtFaceDownExile(game.Players[3]).Should().BeTrue();
        controllersHit.Zone.Should().Be(accept ? ZoneType.Battlefield : ZoneType.Exile);
        ownersHit.Zone.Should().Be(ZoneType.Library);
        castersHit.Zone.Should().Be(ZoneType.Library);
        offers.Should().Be(1);
    }

    [Fact]
    public async Task AnIndestructibleTargetDoesNotStartTheWalk()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Darksteel Citadel");
        var hit = OnTop(game, game.Bob, "Grizzly Bears");

        await CastAndResolve(game, target);

        target.Zone.Should().Be(ZoneType.Battlefield);
        hit.Zone.Should().Be(ZoneType.Library);
    }

    [Fact]
    [SecondEffectCase]
    [ProvesFamily(ProofFamily, Scenario.Replacement, Partition = Partition)]
    public async Task AGraveyardReplacementStillLetsTheControllerChoose()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Mind Stone");
        var hit = OnTop(game, game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Rest in Peace");
        game.Script(game.Bob).QueueYesNo(true);

        await CastAndResolve(game, target);

        target.Zone.Should().Be(ZoneType.Exile);
        hit.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AnUncastableFirstNonlandStopsTheWalkWithoutAnOffer()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Mind Stone");
        game.Place(game.Alice, "Drannith Magistrate");
        var after = OnTop(game, game.Bob, "Hill Giant");
        var hit = OnTop(game, game.Bob, "Grizzly Bears");
        game.Script(game.Bob).OtherOptionalAnswer = () =>
            throw new InvalidOperationException("An illegal cast received an offer.");

        await CastAndResolve(game, target);

        hit.Zone.Should().Be(ZoneType.Exile);
        after.Zone.Should().Be(ZoneType.Library);
    }

    internal static Card OnTop(TestGame game, Player player, string name)
    {
        var card = game.Place(player, name, ZoneType.Library);
        player.Zones.Library.RemoveCard(card);
        player.Zones.Library.InsertCardAt(0, card);
        return card;
    }

    private static async Task CastAndResolve(TestGame game, Card target, Action? beforeResolution = null)
    {
        var spell = game.Place(game.Alice, Flourish, ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = prompt =>
            prompt.StartsWith("Demonstrate", StringComparison.Ordinal) ? false : null;
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        beforeResolution?.Invoke();
        await game.ResolveAsync();
    }
}
