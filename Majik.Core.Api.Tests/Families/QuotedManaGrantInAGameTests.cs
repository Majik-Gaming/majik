using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(QuotedManaGrantFamily.FamilyName)]
public sealed class QuotedManaGrantInAGameTests
{
    private const string FamilyId = "line." + QuotedManaGrantFamily.FamilyName;
    private static WholeLineFamily Family => FamilyRegistry.Reader<QuotedManaGrantFamily>();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces
        .Any(face => face.Abilities.OfType<StaticTapManaGrant>().Any()) == true;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));
    public static TheoryData<string> Cards() => Family.Cards();
    public static TheoryData<LineReading> Readings() => new(new QuotedManaGrantProof().PoolReadings);

    [MemberData(nameof(Cards))]
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task TheNamedBearerActivatesTheGrant(string name) => PlayCard(name, Variant.Plain);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task EachReadingGrantsTheManaItPrints(LineReading reading) =>
        ProofRunner.For(new QuotedManaGrantProof()).Baseline(reading);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public async Task ItWorksWithAGiverOrBearerUnderAnotherPlayer()
    {
        await PlayCard("Cryptolith Rite", Variant.ControlChange);
        await PlayCard("Abundant Growth", Variant.ControlChange);
        await PlayCard("Gemhide Sliver", Variant.ControlChange);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public async Task OtherSeatsGetOnlyTheGrantsThatIncludeThem()
    {
        await PlayCard("Great Divide Guide", Variant.ThreeSeats);
        await PlayCard("Gemhide Sliver", Variant.ThreeSeats);
        await PlayCard("Manaweft Sliver", Variant.ThreeSeats);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public async Task ACopyOfTheGiverGrantsManaToItsControllersGroup()
    {
        using var game = Table.New(Variant.Copy, ScenarioKit.Library);
        const string name = "Cryptolith Rite";
        var table = Table.Of(game);
        var board = new ManaGrantBoard(game, table.You, Assert.Single(Family.LinesOf(name)).Reading);
        var copy = table.Put(name);
        board.Check();
        game.Leave(copy, ZoneType.Graveyard);
        board.Check(granted: false);
    }

    private static async Task PlayCard(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        DungeonGameBoard.Arrange(game);
        var reading = Assert.Single(Family.LinesOf(name)).Reading;
        var board = new ManaGrantBoard(game, game.Alice, reading);
        var source = (Permanent)SpellLines.InHandWithItsMana(game, row);
        if (row.ManaCost?.Contains("{X}", StringComparison.Ordinal) == true)
        {
            game.AddMana(game.Alice, "2");
            game.Script(game.Alice).QueueX(2);
        }
        var isAura = row.TypeLine.Contains("Aura", StringComparison.Ordinal);
        if (isAura) Assert.True(AuraEnchant.CanEnchant(source, board.Host!));
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        Assert.True(await game.CastAsync(game.Alice, source, isAura ? [board.Host!] : []),
            string.Join(", ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
        Assert.True(source.IsPresentOnBattlefield);

        if (board.Host is { } host && row.TypeLine.Contains("Equipment", StringComparison.Ordinal))
        {
            game.AddMana(game.Alice, "2");
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<EquipActivatedAbility>()), host));
            await game.ResolveAsync();
        }
        board.Check();
        if (reading.Parameters.StartsWith("Other ", StringComparison.Ordinal) || board.Host is not null)
            Assert.Empty(Payment.AbilitiesOf(source, game.Services.Effects));
        if (reading.Parameters.StartsWith("All Slivers have;", StringComparison.Ordinal)
            || reading.Parameters.StartsWith("Sliver creatures you control have;", StringComparison.Ordinal))
            Assert.Equal(5, Payment.AbilitiesOf(source, game.Services.Effects).Count);

        var controller = game.Alice;
        if (variant == Variant.ControlChange)
        {
            controller = game.Bob;
            game.Services.Effects.Register(ControlEffects.Gain(board.Host ?? source, board.Host?.Controller == game.Bob ? game.Alice : game.Bob));
            board.Check(controller);
        }
        var (bearer, ability) = board.Find(controller);
        var payer = bearer.Controller!;
        game.SetTurn(payer);
        bearer.ClearSummoningSickness();
        Assert.Same(payer, ability.Controller);
        Assert.True(await game.ActAsync(payer, new PriorityAction.ActivateManaAbility(bearer, ability)));
        Assert.True(bearer.IsTapped);
        Assert.Equal(ability.ManaGenerated.TotalValue, payer.ManaPool.Units.Count(unit => unit.Source == bearer.Ref));

        game.Leave(source, ZoneType.Graveyard);
        board.Check(granted: false);
    }
}
