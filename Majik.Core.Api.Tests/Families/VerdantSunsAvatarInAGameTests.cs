using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class VerdantSunsAvatarInAGameTests
{
    internal const string Avatar = "Verdant Sun's Avatar";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = TriggeredLineFamily.EntryToughnessLife;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCompleteCardIsAdmittedAndPlaysAsPrinted(int seats)
    {
        CardPlayability.RefusedIn([Avatar], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var caster = game.Players[^1];
        var card = game.Place(caster, Avatar, ZoneType.Hand);
        game.SetTurn(caster);
        game.AddMana(caster, "5GG");
        (await game.CastAsync(caster, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        game.Enter(caster, "Spined Wurm");
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal)
            .Should().Equal(Enumerable.Repeat(20, seats - 1).Append(29));
    }

    [Theory]
    [InlineData("another creature you control", "another land you control")]
    [InlineData("this creature or", "this permanent or")]
    [InlineData("another creature you control", "another Dinosaur you control")]
    [InlineData("this creature or another", "one or more")]
    [InlineData("this creature or another", "another")]
    [InlineData("you control enters", "an opponent controls enters")]
    [InlineData("you gain life", "you may gain life")]
    [InlineData("you gain life", "target player gains life")]
    [InlineData("toughness.", "toughness. Draw a card.")]
    [InlineData("Whenever", "Landfall — Whenever")]
    public void OnlyTheExactWholeFrameHasTheProof(string words, string changed)
    {
        var data = EmbeddedCardRepository.Shared.GetByName(Avatar)!;
        var printed = PrintedLines.Of(data).Single(line => line.Number == 1).RecordText;
        var family = new TriggeredLineFamily();
        family.Read(data, printed).Should().NotBeNull();
        var mutated = printed.Replace(words, changed, StringComparison.Ordinal);
        mutated.Should().NotBe(printed);
        var other = new CardEntity { Name = Avatar, TypeLine = data.TypeLine, OracleText = mutated };
        family.Read(other, mutated).Should().BeNull();
    }

    [Theory]
    [InlineData("that creature's power", 2, 5)]
    [InlineData("this creature's toughness", 5, 5)]
    public async Task EntryCountsTheBodyNamedByItsWords(string amount, int ownEntry, int anotherEntry)
    {
        var line = $"Whenever this creature or another creature you control enters, you gain life equal to {amount}.";
        var card = new CardEntity { Name = Avatar, TypeLine = "Creature", OracleText = line };
        var reading = new TriggeredLineFamily().Read(card, line).Should().BeOfType<LineReading>().Subject;
        using var game = new TestGame();
        var fixture = CardDefinition.Creature("Fixture Source", "", 2, 5).WithAbility(TriggeredLineFamily.Frame(reading)!);
        game.Enter(game.Alice, (Card)DefinitionBuild.Build(fixture.Build(), game.Alice));
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(20 + ownEntry);

        game.Enter(game.Bob, "Spined Wurm");
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(20 + ownEntry);

        game.Enter(game.Alice, "Spined Wurm");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(20 + ownEntry + anotherEntry);
    }

    [Theory]
    [InlineData("Station\n8+ | Flying\n", "")]
    [InlineData("Equipped creature has “Flying\n", "\nTrample.”")]
    public void ADetachedParagraphDoesNotInstallTheAbility(string prefix, string suffix)
    {
        var data = EmbeddedCardRepository.Shared.GetByName(Avatar)!;
        var printed = PrintedLines.Of(data).Single(line => line.Number == 1).RecordText;
        var scoped = new CardEntity { Name = Avatar, TypeLine = data.TypeLine, OracleText = prefix + printed + suffix };
        var family = new TriggeredLineFamily();
        family.Read(scoped, printed).Should().BeNull();
        using var game = new TestGame();
        var source = game.Place(game.Alice, new Creature("Detached trigger fixture", "{1}{G}", 2, 2));
        OracleTriggeredAbilityBinder.Bind(source, scoped, game.Alice).Should().BeEmpty();
    }

    /// <summary>You gain the toughness of the card as it enters and of each other creature you control that does, and
    /// nothing for a land or for another player's creature.</summary>
    internal static async Task PlayEntries(TestGame game, Player you, Player foe, Func<Permanent> enter)
    {
        var life = you.LifeTotal;
        var foesLife = foe.LifeTotal;
        var source = (Creature)enter();
        await game.ResolveAsync();
        life += source.GetToughness();
        you.LifeTotal.Should().Be(life, "its own entry");

        game.Enter(foe, "Grizzly Bears");
        game.Enter(you, "Forest");
        await game.ResolveAsync();
        you.LifeTotal.Should().Be(life, "neither is a creature you control");

        game.Enter(you, "Spined Wurm"); // 5/4
        await game.ResolveAsync();
        you.LifeTotal.Should().Be(life + 4, "another creature you control");
        foe.LifeTotal.Should().Be(foesLife);
    }

    internal static async Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 5);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Enter(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
        await game.ResolveAsync();

        game.Enter(game.Bob, "Grizzly Bears");
        game.Enter(game.Alice, "Forest");
        var creature = (Permanent)game.Enter(game.Alice, "Spined Wurm");
        using (game.Game.EnterScope())
        {
            source.Counters.Add(CounterType.PlusOnePlusOne, 3);
            creature.Counters.Add(CounterType.PlusOnePlusOne, 2);
        }
        await game.ResolveAsync();
    }

    [Fact]
    public async Task ASharedEntryEventNamesItsOwnCreatureForEachFiring()
    {
        using var game = new TestGame(carol: new());
        var avatar = game.Place(game.Alice, Avatar, ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var wurm = game.Place(game.Alice, "Craw Wurm", ZoneType.Hand);
        var foe = game.Place(game.Carol, "Spined Wurm", ZoneType.Hand);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo(
            [
                new(bears, ZoneType.Battlefield, game.Alice), new(foe, ZoneType.Battlefield, game.Carol),
                new(avatar, ZoneType.Battlefield, game.Alice), new(wurm, ZoneType.Battlefield, game.Alice),
            ]);

        game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().Select(a => a.TriggeringObject!.Object)
            .Should().BeEquivalentTo([bears.Ref, avatar.Ref, wurm.Ref]);
        var changes = game.Record<LifeChangedEvent>();
        await game.ResolveAsync();

        changes.Select(e => e.NewLife - e.PreviousLife).Should().BeEquivalentTo([2, 5, 4]);
        game.Players.Select(player => player.LifeTotal).Should().Equal(31, 20, 20);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatControlsTheFiringEvenAfterGivingAwayBothPermanents()
    {
        using var game = new TestGame(carol: new());
        var avatar = (Permanent)game.Place(game.Alice, Avatar);
        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.Gain(avatar, game.Carol));
        game.Enter(game.Alice, "Hunted Witness");
        game.Enter(game.Bob, "Grizzly Bears");
        var entrant = (Permanent)game.Place(game.Bob, "Spined Wurm", ZoneType.Hand);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(entrant, ZoneType.Hand, ZoneType.Battlefield, game.Carol);
            game.Services.Effects.Register(ControlEffects.Gain(avatar, game.Bob));
            game.Services.Effects.Register(ControlEffects.Gain(entrant, game.Bob));
            entrant.Counters.Add(CounterType.PlusOnePlusOne, 2);
        }
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();

        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 26);
        avatar.Controller.Should().Be(game.Bob);
        entrant.Controller.Should().Be(game.Bob);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyGainsForItsControllerAndRecognizesItsOwnEntrants()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, Avatar);
        using (game.Game.EnterScope())
            TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Should().ContainSingle();
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 25);

        game.Enter(game.Alice, "Grizzly Bears");
        game.Enter(game.Carol, "Spined Wurm");
        game.Enter(game.Bob, "Isamaru, Hound of Konda");
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal).Should().Equal(22, 20, 29);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task WaitingAndStackedFiringsKeepTheExactDepartedObjectInNestedForks(bool stacked, bool supplied)
    {
        using var game = new TestGame(carol: new());
        var avatar = game.Place(game.Carol, Avatar);
        var entrant = (Permanent)game.Enter(game.Carol, "Spined Wurm");
        var entered = entrant.Ref;
        if (stacked) await PutTriggersOnStack(game);
        using (game.Game.EnterScope())
        {
            entrant.Counters.Add(CounterType.PlusOnePlusOne, 3);
            game.Services.Zones.MoveCardsTo([new(entrant, ZoneType.Exile), new(avatar, ZoneType.Graveyard)]);
            game.Services.Zones.MoveCard(entrant, ZoneType.Exile, ZoneType.Battlefield, game.Carol);
        }
        entrant.Ref.Should().NotBe(entered);
        entrant.GetEffectiveToughness().Should().Be(4);
        game.Game.LastKnown(entered)!.Status.Toughness.Should().Be(7);

        var parent = Copy(game.Game, supplied);
        var child = Copy(parent.Game, supplied);
        foreach (var fork in new[] { parent, child })
        {
            fork.State.IsComplete.Should().BeTrue();
            var firing = (TriggeredAbility)(stacked ? fork.Game.Services.Stack.Top!
                : fork.Game.Services.Triggers.WaitingOrDelayed.Single());
            firing.TriggeringObject!.Object.Should().Be(entered);
            firing.TriggeringObject.Card.Should().NotBeSameAs(entrant);
            firing.TriggeringObject.Card.Ref.Should().Be(entrant.Ref);
            fork.Game.LastKnown(entered)!.Status.Toughness.Should().Be(7);
        }

        foreach (var fork in new[] { child, parent })
        {
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            fork.Game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 27);
            game.Carol.LifeTotal.Should().Be(20);
        }
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 27);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task TheResolvedAmountGoesThroughTheLifeReplacementPathOnce(bool prevented)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Avatar);
        if (prevented) game.Services.Replacements.Register(new CantGainLife());
        else await ScenarioKit.PutReplacement(game, game.Alice, ScenarioKit.LifeGainReplacement);
        var entrant = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope()) entrant.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var gains = game.Record<LifeChangedEvent>();
        await game.ResolveAsync();

        gains.Select(e => e.NewLife - e.PreviousLife).Should().Equal(prevented ? [] : new[] { 6 });
        game.Alice.LifeTotal.Should().Be(prevented ? 20 : 26);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ZeroAndNegativeToughnessNeverOfferALifeGain(int counters)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Avatar);
        var entrant = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        var entered = entrant.Ref;
        using (game.Game.EnterScope())
            entrant.Counters.Add(CounterType.MinusOneMinusOne, counters);
        var attempts = 0;
        game.Services.Replacements.Register(new LambdaReplacement<LifeGainIntent>(
            (_, _) => { attempts++; return false; }, (intent, _) => intent, oneShot: false));
        var gains = game.Record<LifeChangedEvent>();
        await game.ResolveAsync();

        entrant.Zone.Should().Be(ZoneType.Graveyard);
        game.Game.LastKnown(entered)!.Status.Toughness.Should().Be(2 - counters);
        attempts.Should().Be(0);
        gains.Should().BeEmpty();
        game.Alice.LifeTotal.Should().Be(20);
    }

    private static async Task PutTriggersOnStack(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
    }

    private static SandboxGame Copy(Majik.Core.Game.Game game, bool supplied) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            supplied ? game.Services.Stack : null, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
