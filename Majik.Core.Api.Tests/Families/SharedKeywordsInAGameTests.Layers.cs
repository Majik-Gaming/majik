using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SharedKeywordsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALossBeforeTheGiftKeepsItAndALossAfterItTakesIt(int seats)
    {
        // CR 613.7. The gift has its own timestamp.
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var before = Put(game, game.Alice, "Lost its abilities before", "Trample");
        var after = Put(game, game.Alice, "Loses its abilities after");
        Put(game, game.Alice, "Flyer", "Flying").AddAbility(new ProtectionAbility("red"));
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(before));

        await Share(game, "Flying", "Protection", "Trample");

        foreach (var recipient in new[] { before, after })
        {
            recipient.HasEffectiveKeyword("Flying").Should().BeTrue();
            recipient.HasEffectiveKeyword("Trample").Should().BeFalse();
            QualitiesOf(recipient).Should().Equal("red");
        }
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(after));

        after.HasEffectiveKeyword("Flying").Should().BeFalse();
        QualitiesOf(after).Should().BeEmpty();
        Protection.IsProtectedFrom(after, IntrinsicColorProtectionInAGameTests.Source(game, game.Bob, [ManaColor.Red]))
            .Should().BeFalse();
        QualitiesOf(before).Should().Equal("red");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SharedProtectionDropsAttachmentsOfItsQualityOnly(int seats)
    {
        // CR 704.5m, 704.5n. The Aura goes to its owner's graveyard, the Equipment stays without a bearer.
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var bearer = Put(game, game.Alice, "Bearer");
        Put(game, game.Alice, "Donor").AddAbility(new ProtectionAbility("white and from artifacts"));
        var white = (Permanent)game.Place(game.Bob, "Pacifism");
        var red = (Permanent)game.Place(game.Alice, "Firebreathing");
        var equipment = (Permanent)game.Place(game.Alice, "Bonesplitter");
        foreach (var attachment in new[] { white, red, equipment }) attachment.AttachTo(bearer);
        game.CheckStateBasedActions();
        white.AttachedTo.Should().BeSameAs(bearer);

        await Share(game, "Protection");

        game.Bob.Zones.Graveyard.CardsView.Should().Contain(white);
        equipment.Zone.Should().Be(ZoneType.Battlefield);
        equipment.AttachedTo.Should().BeNull();
        red.AttachedTo.Should().BeSameAs(bearer);
    }

    [Fact]
    public async Task PrintedAndConditionalProtectionsGoAsTheyAreNow()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var recipient = Put(game, game.Alice, "Recipient");
        var champion = (Permanent)game.Place(game.Alice, "Etched Champion");
        await Share(game, "Protection");
        QualitiesOf(recipient).Should().BeEmpty("there is no metalcraft");

        var artifacts = new[] { game.Place(game.Alice, "Bonesplitter"), game.Place(game.Alice, "Bonesplitter") };
        Put(game, game.Alice, "Other donor").AddAbility(new ProtectionAbility("everything"));
        var angel = (Permanent)game.Place(game.Alice, "Baneslayer Angel");
        var emrakul = (Permanent)game.Place(game.Alice, "Emrakul, the World Anew");
        await Share(game, "Protection", "First strike", "Lifelink");
        foreach (var artifact in artifacts) ScenarioKit.Leave(game, artifact);
        ScenarioKit.Leave(game, champion);
        ScenarioKit.Leave(game, angel);
        ScenarioKit.Leave(game, emrakul);

        QualitiesOf(recipient).Should().BeEquivalentTo("white", "blue", "black", "red", "green",
            "everything", "demons", "dragons", "spells and permanents cast this turn", "spells");
        recipient.HasEffectiveKeyword("Lifelink").Should().BeTrue();
        Protection.IsProtectedFrom(recipient, Protection.UnknownSource).Should().BeTrue();
        var seen = StateSnapshotter.SnapshotCard(recipient, game.Bob);
        seen.Keywords.Should().Contain(["First strike", "Lifelink", "Protection from everything", "Protection from demons", "Protection from dragons"]);
    }

    [Fact]
    public async Task ALordsWalkIsSharedAndACopyOfTheRecipientHasNoneOfIt()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var recipient = Put(game, game.Alice, "Recipient");
        var lord = (Permanent)game.Place(game.Alice, "Lord of Atlantis");
        game.Place(game.Alice, "Merfolk of the Pearl Trident");
        await Share(game, "Landwalk", "Protection");
        ScenarioKit.Leave(game, lord);
        recipient.HasEffectiveKeyword("Islandwalk").Should().BeTrue();

        game.PushSpell(game.Bob, new Sorcery("Copy probe", "{0}"),
            new Effect("copy", async ctx => await TokenFactory.CreateCopiesAsync(recipient, ctx.Controller, ctx)));
        await game.ResolveAsync();
        var copy = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().Single();
        copy.Name.Should().Be("Recipient");
        copy.HasEffectiveKeyword("Islandwalk").Should().BeFalse();
    }

    [Fact]
    public async Task TheViewNamesEachSharedQualityByItself()
    {
        // The letters of "red" are in "multicolored" and "monocolored".
        using var game = Table.New(deck: ScenarioKit.Library);
        var recipient = Put(game, game.Alice, "Recipient");
        Put(game, game.Alice, "Donor").AddAbility(new ProtectionAbility("multicolored"));
        Put(game, game.Alice, "Other donor").AddAbility(new ProtectionAbility("red"));

        await Share(game, "Protection");

        StateSnapshotter.SnapshotCard(recipient, game.Bob).Keywords
            .Should().BeEquivalentTo("Protection from multicolored", "Protection from red");
    }

    [Fact]
    public async Task TwoEqualGiftsDoNoHarm()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var recipient = Put(game, game.Alice, "Recipient");
        Put(game, game.Alice, "Donor", "First strike").AddAbility(new ProtectionAbility("red"));
        await Share(game, "First strike", "Protection");
        await Share(game, "First strike", "Protection");
        QualitiesOf(recipient).Distinct().Should().Equal("red");
        var seen = StateSnapshotter.SnapshotCard(recipient, game.Bob);
        seen.Keywords!.Count(k => k.StartsWith("Protection", StringComparison.Ordinal)).Should().Be(1);
        recipient.ClearSummoningSickness();
        var fought = await KeywordLines.Fight(game, game.Alice, [recipient], []);
        fought.DealtBy(recipient, game.Bob).Should().Be(3);
        await game.RunTurnAsync(game.Bob);
        QualitiesOf(recipient).Should().BeEmpty();
    }

    private static IEnumerable<string> QualitiesOf(Permanent permanent) =>
        permanent.Abilities.OfType<ProtectionAbility>().Where(p => p.IsCurrentlyActive).Select(p => p.Quality);
}
