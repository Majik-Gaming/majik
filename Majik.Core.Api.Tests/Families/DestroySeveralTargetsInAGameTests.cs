using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(DestroySeveralTargetsFamily.FamilyName)]
public sealed partial class DestroySeveralTargetsInAGameTests
{
    private const string Decimate = "Decimate";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeparateDeclarationsCanNameTheSamePermanent(int seats)
    {
        using var game = CommanderGame(seats);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var artifactCreature = (Permanent)game.Place(game.Alice, "Ornithopter");
        var enchantment = (Permanent)game.Place(game.Alice, "Glorious Anthem");
        var land = (Permanent)game.Place(game.Alice, "Forest");
        var victims = new[] { artifactCreature, enchantment, land };
        var moves = new List<Guid>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone != ZoneType.Battlefield || !victims.Any(card => ReferenceEquals(card, move.Card))) return;
            moves.Add(move.Card.InstanceId);
            victims.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard, "all moves precede the first announcement");
        });

        var spell = await ScenarioKit.Cast(game, caster, Decimate, "2RG",
            artifactCreature, artifactCreature, enchantment, land);
        var stacked = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        stacked.AnnouncedTargets!.Select(slot => slot.Single()).Should().Equal(artifactCreature, artifactCreature, enchantment, land);
        game.Script(caster).TargetRequestsSeen.Select(request => request.Description).Should()
            .Equal("target artifact", "target creature", "target enchantment", "target land");
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        victims.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);
        moves.Should().BeEquivalentTo(victims.Select(card => card.InstanceId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task MissingAnyRequiredTargetRefusesTheCastBeforeCosts(int missing)
    {
        using var game = CommanderGame(2);
        string[] permanents = ["Sol Ring", "Grizzly Bears", "Glorious Anthem", "Forest"];
        for (var i = 0; i < permanents.Length; i++)
            if (i != missing) game.Place(game.Bob, permanents[i]);
        var card = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName(Decimate)!);
        var script = game.Script(game.Alice);
        script.OtherTargets = request => request.LegalCandidates.Take(1).ToArray();

        SpellLines.WasRefused(game, card, await game.CastAsync(game.Alice, card),
            "every printed occurrence needs a legal target");

        var impossible = script.TargetRequestsSeen.Last();
        impossible.RequirementIndex.Should().Be(missing);
        impossible.LegalCandidates.Should().BeEmpty();
        game.Alice.ManaPool.Total.Should().Be(4);
    }

    [Fact]
    public async Task ARegenerationShieldReplacesOnlyOneAttemptOnAnOverlappingTarget()
    {
        using var game = CommanderGame(3);
        var overlap = (Permanent)game.Place(game.Bob, "Ornithopter");
        var enchantment = (Permanent)game.Place(game.Carol, "Glorious Anthem");
        var land = (Permanent)game.Place(game.Bob, "Forest");
        overlap.AddRegenerationShield();

        await ScenarioKit.Cast(game, game.Alice, Decimate, "2RG", overlap, overlap, enchantment, land);
        await game.ResolveAsync();

        overlap.Zone.Should().Be(ZoneType.Battlefield);
        overlap.IsTapped.Should().BeTrue();
        overlap.RegenerationShieldCount.Should().Be(0);
        enchantment.Zone.Should().Be(ZoneType.Graveyard);
        land.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task IndestructibleSurvivesAndControlChangesDoNotChangeTheGraveyardOwner()
    {
        using var game = CommanderGame(3);
        var artifactLand = (Permanent)game.Place(game.Bob, "Darksteel Citadel");
        var stolen = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var enchantment = (Permanent)game.Place(game.Carol, "Glorious Anthem");
        artifactLand.HasEffectiveKeyword("Indestructible").Should().BeTrue();

        await ScenarioKit.Cast(game, game.Alice, Decimate, "2RG", artifactLand, stolen, enchantment, artifactLand);
        stolen.ChangeController(game.Carol);
        await game.ResolveAsync();

        artifactLand.Zone.Should().Be(ZoneType.Battlefield);
        enchantment.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Graveyard.CardsView.Should().Contain(stolen);
        game.Carol.Zones.Graveyard.CardsView.Should().NotContain(stolen);
    }

    [Fact]
    public async Task AReplacementInTheSameBatchSeesEveryDestructionBeforeItLeaves()
    {
        using var game = CommanderGame(3);
        var restInPeace = await game.EnterAsync(game.Carol, "Rest in Peace");
        await game.ResolveAsync();
        var overlap = (Permanent)game.Place(game.Bob, "Ornithopter");
        var land = (Permanent)game.Place(game.Carol, "Forest");

        var spell = await ScenarioKit.Cast(game, game.Alice, Decimate, "2RG", overlap, overlap, restInPeace, land);
        await game.ResolveAsync();

        restInPeace.Zone.Should().Be(ZoneType.Exile);
        overlap.Zone.Should().Be(ZoneType.Exile);
        land.Zone.Should().Be(ZoneType.Exile);
        spell.Zone.Should().Be(ZoneType.Graveyard, "Rest in Peace has left before the spell leaves the stack");
    }

    [Fact]
    public async Task TheSameObjectCanBeIllegalInOneOccurrenceAndLegalInAnother()
    {
        using var game = CommanderGame(2);
        var artifact = (Permanent)game.Place(game.Bob, "Sol Ring");
        var land = (Permanent)game.Place(game.Bob, "Forest");
        var enchantment = (Permanent)game.Place(game.Bob, "Glorious Anthem");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, land, CardSubtype.Shapeshifter, 2, 2, grantsHaste: false);

        await ScenarioKit.Cast(game, game.Alice, Decimate, "2RG", artifact, land, enchantment, land);
        game.Services.Effects.Register(TypeEffects.NotACreature(land));
        land.IsEffectivelyCreature().Should().BeFalse();
        game.Leave(artifact, ZoneType.Exile);
        game.Enter(game.Bob, artifact);
        await game.ResolveAsync();

        artifact.Zone.Should().Be(ZoneType.Battlefield, "the returned artifact is a new object");
        land.Zone.Should().Be(ZoneType.Graveyard, "its land declaration remains legal");
        enchantment.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task AllIllegalOccurrencesCounterTheSpellOnResolution()
    {
        using var game = CommanderGame(2);
        var artifactCreature = (Permanent)game.Place(game.Bob, "Ornithopter");
        var enchantment = (Permanent)game.Place(game.Bob, "Glorious Anthem");
        var land = (Permanent)game.Place(game.Bob, "Forest");
        var card = await ScenarioKit.Cast(game, game.Alice, Decimate, "2RG", artifactCreature, artifactCreature, enchantment, land);
        foreach (var target in new[] { artifactCreature, enchantment, land })
        {
            game.Leave(target, ZoneType.Exile);
            game.Enter(game.Bob, target);
        }

        var countered = new List<SpellCounteredEvent>();
        game.Services.EventBus.Subscribe<SpellCounteredEvent>(countered.Add);
        await game.ResolveAsync();

        countered.Should().ContainSingle().Which.Reason.Should().Be(SpellCounterReason.AllTargetsIllegal);
        card.Zone.Should().Be(ZoneType.Graveyard);
        new[] { artifactCreature, enchantment, land }.Should().OnlyContain(target => target.Zone == ZoneType.Battlefield);
    }

    [Fact]
    public async Task ACopysNewDeclarationsAndTheOriginalResolveAsIndependentBatches()
    {
        using var game = new TestGame(carol: new());
        var original = Victims(game.Bob);
        var copy = Victims(game.Carol);
        var spell = await ScenarioKit.Cast(game, game.Alice, Decimate, "2RG",
            original[0], original[0], original[1], original[2]);

        await ScenarioKit.Cast(game, game.Carol, "Reverberate", "RR",
            game.Services.Stack.Top!, copy[0], copy[0], copy[1], copy[2]);
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        original.Concat(copy).Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);

        Permanent[] Victims(Majik.Core.Players.Player owner) =>
            [(Permanent)game.Place(owner, "Ornithopter"), (Permanent)game.Place(owner, "Glorious Anthem"),
                (Permanent)game.Place(owner, "Forest")];
    }

    private static TestGame CommanderGame(int seats)
    {
        var seat = new TestSeat(Commanders: ["Bello, Bard of the Brambles"]);
        return new TestGame(alice: seat, bob: seat, carol: seats >= 3 ? seat : null, dave: seats >= 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
    }
}
