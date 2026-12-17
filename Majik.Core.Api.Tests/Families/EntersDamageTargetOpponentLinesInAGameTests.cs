using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DoneRecords;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(EntersDamageTargetOpponentFamily))]
[PlaysFamily(FamilyName)]
public sealed class EntersDamageTargetOpponentLinesInAGameTests
{
    internal const string FamilyName = "enters-damage-target-opponent";
    internal const string Backwoods = "Bristling Backwoods";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Abraded Bluffs"] = "#6489 step D: legacy damage closure and direct factory tests",
        ["Festering Gulch"] = "#6489 step D: legacy damage closure and direct factory tests",
        ["Soured Springs"] = "#6489 step D: legacy damage closure and direct factory tests",
    };

    private static WholeLineFamily Family => FamilyRegistry.LineFamily(FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [Theory]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedLand_DamagesOnlyTheChosenOpponent(string name) => Plays(name, Variant.Plain);

    internal static async Task Plays(string name, Variant variant)
    {
        using var audit = ConstructionAudit.Begin();
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var reading = Family.LinesOf(name).Should().ContainSingle().Which;
        var printedDamage = int.Parse(reading.Parameters, CultureInfo.InvariantCulture);
        var opponent = game.Players.Last(player => player != table.You);
        var damage = game.Record<DamageDealtEvent>();
        var entries = new List<(ICard Land, bool Tapped)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.Card is Permanent land) entries.Add((land, land.IsTapped));
        });
        game.Script(table.You).QueueTargets([opponent]);

        var desert = variant switch
        {
            Variant.Copy => TokenFactory.CreateCopies(table.Stage(name), table.You, zones: game.Services.Zones).Single(),
            Variant.ControlChange => ControlledNotOwned.Put(game, table.Owner, table.You, name),
            _ => (Permanent)await game.EnterAsync(table.You, name),
        };

        entries.Should().ContainSingle().Which.Should().Be((desert, true));
        desert.GetEffectiveSubtypes().Should().BeEquivalentTo([CardSubtype.Desert]);
        desert.Controller.Should().BeSameAs(table.You);
        if (variant == Variant.ControlChange) desert.Owner.Should().BeSameAs(table.Owner);
        if (variant == Variant.Copy) desert.IsToken.Should().BeTrue();
        else ConstructedLines.Route(desert, EmbeddedCardRepository.Shared.GetByName(name)!).Should().Be("generated definition");
        damage.Should().BeEmpty();

        await game.ResolveAsync();

        game.Script(table.You).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates
            .Should().BeEquivalentTo(game.Players.Where(player => player != table.You));
        var hit = damage.Should().ContainSingle().Which;
        hit.SourceCard.Should().BeSameAs(desert);
        hit.TargetPlayer.Should().BeSameAs(opponent);
        hit.Amount.Should().Be(printedDamage);
        hit.DamageType.Should().Be(DamageType.Ability);
        game.Players.Select(player => player.LifeTotal)
            .Should().Equal(game.Players.Select(player => player == opponent ? 20 - printedDamage : 20));
    }

    [Theory]
    [InlineData(Backwoods, "R", "G")]
    [InlineData("Creosote Heath", "G", "W")]
    [InlineData("Eroded Canyon", "U", "R")]
    [InlineData("Forlorn Flats", "W", "B")]
    [InlineData("Jagged Barrens", "B", "R")]
    [InlineData("Lonely Arroyo", "W", "U")]
    [InlineData("Lush Oasis", "G", "U")]
    public async Task EachLandCanTapForEitherPrintedColorAfterUntapping(string name, string first, string second)
    {
        foreach (var color in new[] { first, second })
        {
            using var game = new TestGame(alice: new(Deck: ["Wastes"]));
            var land = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            var mana = ManaCost.Parse(color);
            var ability = land.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == mana);
            game.Script(game.Alice).QueueTargets([game.Bob]);
            (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
            land.IsTapped.Should().BeTrue();
            await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability));
            game.Alice.ManaPool.IsEmpty.Should().BeTrue();
            await game.ResolveAsync();

            ManaCounts produced = default;
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.ActivateManaAbility(land, ability));
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                produced = game.Alice.ManaPool.Counts;
                return PriorityAction.Pass;
            });
            await game.RunTurnAsync(game.Alice, 4);
            produced.Should().Be(ManaCounts.Of(mana));
            game.Players.Select(player => player.LifeTotal).Should().Equal(20, 19);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void ThePlayerDeckGateAdmitsExactlyTheSevenClaimedLands(int seats)
    {
        var names = Family.PlayedCards();
        names.Should().HaveCount(7);
        CardPlayability.RefusedIn(names, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        CardPlayability.RefusedIn(NotYet.Keys, EmbeddedCardRepository.Shared, seats).Should().HaveCount(3);
    }
}
