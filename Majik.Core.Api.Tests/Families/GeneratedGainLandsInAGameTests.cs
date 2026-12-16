using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GeneratedGainLandsInAGameTests
{
    internal const string Labs = "A.I.M. Labs";

    private static readonly string[] Names =
    [
        Labs, "Andoria", "Asgardian Citadel", "Avengers Hangar", "Bajor", "Birnin Zana Plaza",
        "Cardassia Prime", "Earth, Sector 001", "Ferenginar", "Fisk Tower", "Hell's Kitchen",
        "Los Diablos Missile Base", "Orion", "Pym Technologies", "Qo'noS", "Risa", "Romulus",
        "Stark Industries", "Subterranean Cavern", "Vulcan",
    ];

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheNamedDeckGate_AdmitsAllTwenty(int seats) =>
        CardPlayability.RefusedIn(Names, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    [Theory]
    [InlineData("U")]
    [InlineData("B")]
    public async Task TheThirdSeat_PlaysLabsAndTapsItForManaAfterUntapping(string colour)
    {
        using var game = new TestGame(carol: new(Deck: ["Wastes"]));
        var carol = game.Carol;
        game.SetTurn(carol);
        var land = (Permanent)game.Place(carol, Labs, ZoneType.Hand);
        var life = game.Record<LifeChangedEvent>();
        var entries = new List<bool>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card == land && e.ToZone == ZoneType.Battlefield) entries.Add(land.IsTapped);
        });
        (await game.ActAsync(carol, new PriorityAction.PlayLand(land))).Should().BeTrue();
        entries.Should().Equal(true);
        life.Should().BeEmpty();

        var mana = ManaCost.Parse(colour);
        var ability = land.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == mana);
        await game.ActAsync(carol, new PriorityAction.ActivateManaAbility(land, ability));
        carol.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();
        life.Should().ContainSingle().Which.Player.Should().BeSameAs(carol);
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 21);

        ManaCounts produced = default;
        game.Script(carol).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.ActivateManaAbility(land, ability));
        game.Script(carol).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            produced = carol.ManaPool.Counts;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(carol, 4);
        produced.Should().Be(ManaCounts.Of(mana));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(20)]
    public async Task SimultaneousEntries_ResolveOneReplaceableGainEach(int count)
    {
        using var game = new TestGame(carol: new());
        var lands = Names.Take(count).Select(name => (Permanent)game.Place(game.Bob, name, ZoneType.Hand)).ToArray();
        await ScenarioKit.PutReplacement(game, game.Carol, ScenarioKit.LifeGainReplacement);
        var life = game.Record<LifeChangedEvent>();
        var moves = game.Record<CardMovedEvent>();

        game.Services.Zones.MoveCardsTo(lands.Select(land => new ZoneMove(land, ZoneType.Battlefield, game.Carol)).ToArray());

        var batch = moves.Select(e => e.Simultaneous).ToList();
        batch.Should().HaveCount(count).And.OnlyContain(e => e != null);
        batch.Should().OnlyContain(e => ReferenceEquals(e, batch[0]));
        lands.Should().OnlyContain(land => land.IsTapped);
        game.Services.Triggers.QueuedSince(0).Select(t => t.Source).Should().BeEquivalentTo(lands);
        life.Should().BeEmpty();
        await game.ResolveAsync();

        life.Select(e => e.NewLife - e.PreviousLife).Should().Equal(Enumerable.Repeat(2, count));
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 20 + count * 2);
    }

    [Fact]
    public async Task ACopyEntersTapped_AndAReplacedEntryDoesNotTrigger()
    {
        using var game = new TestGame(carol: new());
        var donor = (Permanent)game.Place(game.Bob, Labs);
        var blocked = game.Place(game.Bob, "Andoria", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == blocked && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }, tag: "Exile the entering land"));
        var life = game.Record<LifeChangedEvent>();
        var copy = TokenFactory.CreateCopies(donor, game.Carol, 1, game.Services.Zones).Should().ContainSingle().Which;

        await game.Services.Zones.MoveCardAsync(blocked, ZoneType.Hand, ZoneType.Battlefield,
            new ResolutionContext(game.Carol, null, game.Context(game.Carol), []), game.Carol);
        blocked.Zone.Should().Be(ZoneType.Exile);
        copy.IsTapped.Should().BeTrue();
        game.Services.Triggers.QueuedSince(0).Select(t => t.Source).Should().Equal(copy);
        await game.ResolveAsync();

        life.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Carol);
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 21);
    }
}
