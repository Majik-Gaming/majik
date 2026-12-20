using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The mandatory any-player cast partition of the triggered family. Casts create a firing for each
/// eligible bearer. Copies of a spell and direct entries do not create cast events (CR 601.2i, 603.2, 707.10).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class MandatoryCastCountersInAGameTests
{
    private const string Hydra = "Managorger Hydra";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = TriggeredLineFamily.MandatoryPlayerCastCounter;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void HydraIsAdmittedByTheProductionGate(int seats) =>
        CardPlayability.RefusedIn([Hydra], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    [Fact]
    public async Task APlayersGameCastsHydraAndItsNextSpellAddsACounter()
    {
        using var game = new TestGame(playersGame: true);
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, Hydra, "2G");
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.HasEffectiveKeyword("Trample").Should().BeTrue();
        Count(source).Should().Be(0, "the Hydra was not on the battlefield when it was cast");

        await Cast(game, game.Alice);
        await game.ResolveAsync();

        Count(source).Should().Be(1);
        source.GetEffectivePower().Should().Be(2);
        NoQuestions(game);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task EverySeatedCasterTriggersTheHydra(int seats)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library, atLeast: seats);
        var source = Table.Of(game).Put(Hydra);
        var additions = game.Record<CounterAddedEvent>();
        foreach (var caster in game.Players)
        {
            await Cast(game, caster);
            game.Services.Triggers.PendingCount.Should().Be(1);
            await game.ResolveAsync();
        }

        Count(source).Should().Be(seats);
        additions.Select(added => added.Target).Should().Equal(Enumerable.Repeat(source, seats));
        NoQuestions(game);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheFiringUsesItsOwnControllerForCounterReplacementsAfterAControlChange()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Hydra);
        game.Place(game.Bob, "Vorinclex, Monstrous Raider");
        await Cast(game, game.Carol);

        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        await game.ResolveAsync();

        source.Controller.Should().BeSameAs(game.Bob);
        Count(source).Should().Be(0, "Bob's Vorinclex halves Alice's placement from the old firing");
        await Cast(game, game.Alice);
        await game.ResolveAsync();

        Count(source).Should().Be(2, "Bob controls the new firing and his Vorinclex doubles its counter");
        NoQuestions(game);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task BothHydrasTriggerFromOneCastAndNeitherTriggersFromTheSpellCopy()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var original = (Permanent)game.Place(game.Bob, Hydra);
        var additions = game.Record<CounterAddedEvent>();
        Permanent copy;
        using (game.Game.EnterScope())
            copy = TokenFactory.CreateCopies(original, game.Carol, 1, game.Services.Zones).Single();
        game.Services.Triggers.PendingCount.Should().Be(0, "the Hydra copy entered without a cast");
        await Cast(game, game.Alice);
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Alice);
        game.Services.Triggers.PendingCount.Should().Be(2);
        await game.ResolveAsync();

        additions.Select(added => added.Target).Should().Equal(copy, original);
        Count(original).Should().Be(1);
        Count(copy).Should().Be(1);
        NoQuestions(game);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheOldFiringCannotPutACounterOnABlinkedHydra(bool returns)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Hydra);
        var original = source.Ref;
        var additions = game.Record<CounterAddedEvent>();
        await Cast(game, game.Bob);
        game.Services.Triggers.PendingCount.Should().Be(1);
        ScenarioKit.Leave(game, source, ZoneType.Exile);
        if (returns)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield, game.Alice);
            source.Ref.Should().NotBe(original);
        }

        await game.ResolveAsync();

        Count(source).Should().Be(0);
        additions.Should().BeEmpty();
        NoQuestions(game);
    }

    [Theory]
    [InlineData("Doubling Season", 2)]
    [InlineData("Solemnity", 0)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task CounterEffectsApplyToMandatoryPlacement(string replacement, int amount)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Hydra);
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);
        game.Services.Triggers.PendingCount.Should().Be(0, "the replacement entered without a cast");
        var additions = game.Record<CounterAddedEvent>();
        await Cast(game, game.Bob);
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();

        Count(source).Should().Be(amount);
        additions.Select(added => added.Amount).Should().Equal(amount == 0 ? [] : [amount]);
        NoQuestions(game);
    }

    [Fact]
    public async Task TwoCastsProduceTwoFiringsEvenWhenOneSpellIsCountered()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Hydra);
        var additions = game.Record<CounterAddedEvent>();
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", game.Alice);
        var second = await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", game.Alice);
        game.Services.Triggers.PendingCount.Should().Be(1, "the second cast is still waiting to be stacked");
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle("the first firing is already stacked");
        var countered = game.Services.Stack.GetAll().OfType<Spell>().Single(s => ReferenceEquals(s.Card, second));
        using (game.Game.EnterScope()) Fx.Counter(game.Services.Stack, countered);
        await game.ResolveAsync();

        Count(source).Should().Be(2);
        additions.Select(added => (added.Target, added.Amount)).Should().Equal((source, 1), (source, 1));
        game.Alice.LifeTotal.Should().Be(17);
        NoQuestions(game);
    }

    internal static async Task Verify(TestGame game, Player you, Permanent source, TriggeredWords words, bool sourceLeaves)
    {
        var expected = Count(source);
        var untouched = (Permanent)game.Place(you, "Grizzly Bears");
        foreach (var caster in game.Players)
        {
            await Cast(game, caster);
            game.Services.Triggers.PendingCount.Should().Be(1, $"a cast by {caster.Name} is a cast by a player");
            Count(source).Should().Be(expected, "the counter is placed only as the firing resolves");
            if (sourceLeaves) ScenarioKit.Leave(game, source);
            await game.ResolveAsync();
            expected = sourceLeaves ? 0 : expected + words.Counters * (words.Doubler == you ? 2 : 1);
            Count(source).Should().Be(expected);
            if (sourceLeaves) break;
        }
        Count(untouched).Should().Be(0);
        NoQuestions(game);
    }

    private static async Task Cast(TestGame game, Player player)
    {
        game.SetTurn(player);
        var spell = game.Place(player, "Ornithopter", ZoneType.Hand);
        (await game.CastAsync(player, spell)).Should().BeTrue();
    }

    private static int Count(Permanent source) => source.Counters.Count(CounterType.PlusOnePlusOne);

    private static void NoQuestions(TestGame game)
    {
        foreach (var player in game.Players)
            game.Script(player).YesNoAsked.Should().BeEmpty("the trigger does not offer a choice");
    }
}
