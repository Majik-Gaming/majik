using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.NodePilot;

/// <summary>"An opponent controls" as a term of a target phrase (CR 102.2, 102.3, 109.5, 115.1, 608.2b).</summary>
[Trait("NotAGuard", "plays target legality in a game")]
public sealed class OpponentControlsTargetTests
{
    private static TargetSpec? Read(string phrase) => Grammar.Engine.Start().Read<TargetSpec>(NodeKind.Filter, new(phrase));

    [Theory]
    [InlineData("target creature an opponent controls")]
    [InlineData("target Human or artifact an opponent controls")]
    [InlineData("another target creature an opponent controls")]
    [InlineData("up to one target artifact or enchantment an opponent controls")]
    [InlineData("up to two target creatures an opponent controls")]
    [InlineData("target tapped creature an opponent controls")]
    [InlineData("target creature an opponent controls with flying")]
    [InlineData("target creature or planeswalker an opponent controls")]
    public void TheRiderReadsAndRendersBack(string phrase)
    {
        var spec = Read(phrase);

        spec.Should().NotBeNull();
        Grammar.Engine.Start().Render(NodeKind.Filter, spec!).Should().Be(phrase);
    }

    [Fact]
    public void TheRiderAppliesToEveryAlternative()
    {
        var spec = Read("target Human or artifact an opponent controls")!;

        ((ZoneSelector)spec.Filter).Filter.Should().Be(
            (ObjectFilter.Is(CardSubtype.Human) | ObjectFilter.Is(CardType.Artifact)) & ObjectFilter.AnOpponentControls);
        TargetSpecSource.TryWrite(TargetPhraseFamilyDescribe(spec)).Should().Contain("ObjectFilter.AnOpponentControls");
    }

    private static TargetSpec TargetPhraseFamilyDescribe(TargetSpec spec) => Majik.Core.CardText.Families.TargetPhraseFamily.Describe(spec);

    [Theory]
    [InlineData("target creature an opponent control")]
    [InlineData("target creature your opponents control")]
    [InlineData("target creature each opponent controls")]
    [InlineData("target artifact or creature with flying an opponent controls")]
    [InlineData("target artifact or creature an opponent controls with flying")]
    public void NearWordingsStayUnread(string phrase) => Read(phrase).Should().BeNull();

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task OnlyOpponentsPermanentsAreOffered_AndAnyOpponentsResolves(int seats)
    {
        using var game = Seats(seats);
        var source = Bearer(game, game.Alice, "Target Human or artifact an opponent controls gains indestructible");
        Human(game, game.Alice, "My Human");
        game.Place(game.Alice, new Artifact("My artifact", ""));
        var opponents = game.Players.Skip(1).ToList();
        var humans = opponents.Select((p, i) => Human(game, p, $"Human {i}")).ToList();
        var artifacts = opponents.Select((p, i) => (Permanent)game.Place(p, new Artifact($"Artifact {i}", ""))).ToList();
        foreach (var (p, i) in opponents.Select((p, i) => (p, i))) game.Place(p, new Creature($"Bear {i}", "", 2, 2));

        Offered(game, source).Should().BeEquivalentTo(humans.Concat(artifacts).Select(p => p.Name));

        // The last seat's permanent: at three and four seats, neither you nor the first opponent.
        var target = artifacts[^1];
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, Activated(source), target)).Should().BeTrue();
        await game.ResolveAsync();
        target.HasEffectiveKeyword("indestructible").Should().BeTrue();
    }

    [Fact]
    public void ATeammatesPermanentIsNotAnOpponents()
    {
        using var game = new TestGame(new TestSeat(), new TestSeat(), new TestSeat(), dave: new TestSeat(),
            seatTeams: System.Collections.Immutable.ImmutableDictionary<int, int>.Empty
                .Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2));
        var source = Bearer(game, game.Alice, "Target creature an opponent controls gains indestructible");
        game.Place(game.Bob, new Creature("Mate", "", 2, 2));
        game.Place(game.Carol, new Creature("Foe", "", 2, 2));
        game.Place(game.Players[3], new Creature("Other foe", "", 2, 2));

        Offered(game, source).Should().BeEquivalentTo("Foe", "Other foe");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATargetThatChangesController_IsJudgedAsItIsAtResolution_CR608_2b(bool toYou)
    {
        using var game = Seats(3);
        var source = Bearer(game, game.Alice, "Target creature an opponent controls gains indestructible");
        var target = (Permanent)game.Place(game.Bob, new Creature("Foe", "", 2, 2));
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, Activated(source), target)).Should().BeTrue();

        game.Services.Effects.Register(ControlEffects.Gain(target, toYou ? game.Alice : game.Carol));
        await game.ResolveAsync();

        target.HasEffectiveKeyword("indestructible").Should().Be(!toYou);
    }

    [Fact]
    public async Task ATargetWhoseControllerLeavesTheGame_IsNoLongerThere_CR800_4a()
    {
        using var game = Seats(4);
        var source = Bearer(game, game.Alice, "Target creature an opponent controls gains indestructible");
        var target = (Permanent)game.Place(game.Bob, new Creature("Foe", "", 2, 2));
        game.Place(game.Carol, new Creature("Third", "", 2, 2));
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, Activated(source), target)).Should().BeTrue();

        _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();

        target.HasEffectiveKeyword("indestructible").Should().BeFalse();
        Offered(game, source).Should().BeEquivalentTo("Third");
    }

    [Fact]
    public void AnOpponentsHexproofPermanentIsNotOffered_CR702_11b()
    {
        using var game = Seats(3);
        var source = Bearer(game, game.Alice, "Target creature an opponent controls gains indestructible");
        game.Place(game.Bob, "Slippery Bogle");
        game.Place(game.Carol, "Grizzly Bears");

        Offered(game, source).Should().BeEquivalentTo("Grizzly Bears");
    }

    [Fact]
    public void TheOpponentsAreThoseOfTheAbilitysController_CR109_5()
    {
        using var game = Seats(3);
        var source = Bearer(game, game.Alice, "Target creature an opponent controls gains indestructible");
        game.Place(game.Alice, new Creature("Owners", "", 2, 2));
        game.Place(game.Bob, new Creature("Takers", "", 2, 2));
        game.Place(game.Carol, new Creature("Third", "", 2, 2));
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));

        TargetEvaluator.Candidates(Activated(source).TargetRequests.Single().Spec, game.Context(game.Bob),
                new TargetChooser(game.Bob, source))
            .Cast<Permanent>().Select(p => p.Name).Should().BeEquivalentTo("Owners", "Third");
    }

    private static TestGame Seats(int seats) => new(new TestSeat(), new TestSeat(),
        seats > 2 ? new TestSeat() : null, dave: seats > 3 ? new TestSeat() : null);

    private static Permanent Human(TestGame game, Player player, string name)
    {
        var human = (Permanent)game.Place(player, new Creature(name, "", 1, 1));
        human.AddSubtype(CardSubtype.Human);
        return human;
    }

    private static ActivatedAbility Activated(Permanent source) => source.Abilities.OfType<ActivatedAbility>().Single();

    private static IEnumerable<string> Offered(TestGame game, Permanent source) =>
        TargetEvaluator.Candidates(Activated(source).TargetRequests.Single().Spec, game.Context(game.Alice),
            new TargetChooser(game.Alice, source)).Cast<Permanent>().Select(p => p.Name);

    private static Permanent Bearer(TestGame game, Player controller, string effect)
    {
        var text = $"{{1}}: {effect} until end of turn.";
        var row = new CardEntity { Name = "Probe", TypeLine = "Creature", OracleText = text };
        var line = Grammar.Engine.ReadLine<ActivatedAbilityDef>(text, row, out _)!;
        var definition = CardDefinition.Creature(row.Name, "", 2, 4).WithAbility(line).Build();
        return (Permanent)game.Place(controller, DefinitionBuild.Build(definition, controller));
    }
}
