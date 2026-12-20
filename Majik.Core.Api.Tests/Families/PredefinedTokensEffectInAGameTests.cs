using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6569 — "create a Treasure token" inside another ability (CR 111.10, 701.7a): the effect is read from the printed words of
/// an activated or a triggered ability, built into a card, and played. Whoever controls the ability as it resolves gets the
/// tokens (CR 111.2, 109.5); a token doubler doubles them (CR 614.16); "tapped" is the tokens' own state; an ability whose
/// source has left still resolves (CR 113.7a, 608.2h); and no other seat is touched (CR 102.3). The built card has exactly the
/// ability its line prints and no other (<see cref="HasOnly"/>), which the last test shows the check rejects.
/// </summary>
public sealed class PredefinedTokensEffectInAGameTests
{
    private const string Mint = "Zz Fixture Mint";
    private const string Warden = "Zz Fixture Warden";

    // ── The card, built from the printed line ───────────────────────────

    /// <summary>The ability the line prints, read by the grammar, on a card that has no other.</summary>
    private static CardDefinition Defined(string line, string type, string extra = "")
    {
        var entity = new CardEntity { Name = type == "Creature" ? Warden : Mint, TypeLine = type, OracleText = line };
        AbilityDef ability = line.Contains(':', StringComparison.Ordinal)
            ? Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, entity, out _) ?? throw new InvalidOperationException($"'{line}' is not read.")
            : Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, entity, out _) ?? throw new InvalidOperationException($"'{line}' is not read.");
        var builder = type switch
        {
            "Creature" => CardDefinition.Creature(Warden, "", 0, 3),
            "Land" => CardDefinition.Land(Mint),
            _ => CardDefinition.Artifact(Mint, ""),
        };
        builder.WithAbility(ability);
        if (extra.Length > 0) builder.WithKeyword(extra);
        return builder.Build();
    }

    private static Permanent Put(TestGame game, Player owner, Player you, string line, string type = "Artifact", string extra = "")
    {
        var card = (Card)DefinitionBuild.Build(Defined(line, type, extra), owner);
        var permanent = (Permanent)game.Place(owner, card);
        permanent.ClearSummoningSickness();
        if (!ReferenceEquals(owner, you)) game.Services.Effects.Register(ControlEffects.Gain(permanent, you));
        return permanent;
    }

    /// <summary>CR 113.3, 702: the built card has the abilities its line prints, and nothing else: no second ability, no
    /// keyword, no mana ability.</summary>
    private static void HasOnly(Permanent card, int activated, int triggered)
    {
        card.Abilities.Select(a => a.GetType().Name).Order().Should().Equal(
            [.. Enumerable.Repeat(nameof(ActivatedAbility), activated), .. Enumerable.Repeat(nameof(TriggeredAbility), triggered)],
            $"{card.Name} has the abilities its line prints and no other");
        foreach (var keyword in new[] { "Flying", "Lifelink", "Haste", "Trample", "Vigilance", "Deathtouch", "Reach", "Menace" })
            card.HasEffectiveKeyword(keyword).Should().BeFalse($"{card.Name} prints no {keyword}");
    }

    private static async Task Activate(TestGame game, Player you, Permanent source)
    {
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(you, ability)).Should().BeTrue("the ability is activated");
        await game.ResolveAsync();
    }

    private static List<Permanent> Tokens(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToList();

    /// <summary>Exactly <paramref name="count"/> of the token, made by and controlled by <paramref name="you"/>, with the
    /// characteristics and the ability of the rule, and no token anywhere else.</summary>
    private static void Made(TestGame game, Player you, PredefinedToken token, int count, bool tapped = false, Permanent? beside = null)
    {
        var made = Tokens(you).Where(t => !ReferenceEquals(t, beside)).ToList();
        made.Should().HaveCount(count);
        foreach (var one in made)
        {
            one.Name.Should().Be(token.TokenName);
            one.Controller.Should().BeSameAs(you);
            one.Owner.Should().BeSameAs(you, "the player who creates a token owns it (CR 111.2)");
            one.IsTapped.Should().Be(tapped);
            one.GetEffectiveSubtypes().Should().Equal(token.Subtypes, $"CR {token.Rule}: what a {token.Name} token is");
        }
        foreach (var other in game.Players.Where(p => !ReferenceEquals(p, you)))
        {
            Tokens(other).Where(t => !ReferenceEquals(t, beside)).Should().BeEmpty($"{other.Name} created none (CR 102.3)");
            other.LifeTotal.Should().Be(20);
        }
    }

    // ── What the ability does ───────────────────────────────────────────

    [Theory]
    [InlineData("{T}: Create a Treasure token.", "Treasure", 1, false)]
    [InlineData("{T}: Create two Treasure tokens.", "Treasure", 2, false)]
    [InlineData("{T}: Create a tapped Powerstone token.", "Powerstone", 1, true)]
    [InlineData("{T}: Create three tapped Food tokens.", "Food", 3, true)]
    [InlineData("{T}: Create a Clue token.", "Clue", 1, false)]
    [InlineData("{T}: Create a Blood token.", "Blood", 1, false)]
    [InlineData("{T}: Create a Lander token.", "Lander", 1, false)]
    [InlineData("{T}: Create a Map token.", "Map", 1, false)]
    public async Task AnActivatedAbility_CreatesTheTokens_ForItsController(string line, string name, int count, bool tapped)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = Table.Of(game).You;
        var source = Put(game, you, you, line);
        HasOnly(source, activated: 1, triggered: 0);
        var hand = you.Zones.Hand.GetCards().Count();

        await Activate(game, you, source);

        Made(game, you, PredefinedToken.Named(name), count, tapped);
        source.IsTapped.Should().BeTrue("the cost was {T}");
        you.Zones.Hand.GetCards().Should().HaveCount(hand, "the line only creates tokens");
    }

    [Fact]
    public async Task Investigate_CreatesAClue_AndIsAnInvestigation()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = Table.Of(game).You;
        var investigations = game.Record<KeywordActionEvent>();
        var source = Put(game, you, you, "{T}: Investigate.");

        await Activate(game, you, source);

        Made(game, you, PredefinedToken.Clue, 1);
        investigations.Should().ContainSingle(e => e.Action == KeywordActionFamilies.Investigate && ReferenceEquals(e.Player, you),
            "\"whenever you investigate\" sees it (CR 701.16a)");
    }

    [Fact]
    public async Task ACluesCreationByName_IsNoInvestigation()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = Table.Of(game).You;
        var investigations = game.Record<KeywordActionEvent>();
        var source = Put(game, you, you, "{T}: Create a Clue token.");

        await Activate(game, you, source);

        Made(game, you, PredefinedToken.Clue, 1);
        investigations.Should().BeEmpty("a player who creates a Clue has not investigated (CR 701.16a)");
    }

    // ── The scenarios of the line-shape proof design, 4.6 ───────────────

    [Fact]
    public async Task ControlChange_TheAbilitysControllerGetsIt_NotTheOwnerOfTheSource()
    {
        using var game = Table.New(Variant.ControlChange, ScenarioKit.Library);
        var table = Table.Of(game);
        table.Owner.Should().NotBeSameAs(table.You);
        var source = Put(game, table.Owner, table.You, "{T}: Create a Treasure token.", type: "Land");
        source.Controller.Should().BeSameAs(table.You);
        source.Owner.Should().BeSameAs(table.Owner);

        await Activate(game, table.You, source);

        Made(game, table.You, PredefinedToken.Treasure, 1);
        Tokens(table.Owner).Should().BeEmpty("the owner of the source created nothing (CR 111.2, 109.5)");
    }

    [Fact]
    public async Task ThreeSeats_TheThirdSeatGetsIt_AndNoOtherSeatChanges()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var table = Table.Of(game);
        table.You.Should().BeSameAs(game.Carol);
        var before = game.Players.ToDictionary(p => p, p => (p.LifeTotal, p.Zones.Hand.GetCards().Count(), p.Zones.Battlefield.GetCards().Count()));
        var source = Put(game, table.You, table.You, "{T}: Create two Treasure tokens.");

        await Activate(game, table.You, source);

        Made(game, table.You, PredefinedToken.Treasure, 2);
        foreach (var other in game.Players.Where(p => !ReferenceEquals(p, table.You)))
            (other.LifeTotal, other.Zones.Hand.GetCards().Count(), other.Zones.Battlefield.GetCards().Count()).Should().Be(before[other]);
    }

    [Theory]
    [InlineData("{T}: Create a Treasure token.", "Treasure", 1, false)]
    [InlineData("{T}: Create two tapped Powerstone tokens.", "Powerstone", 2, true)]
    public async Task Replacement_ATokenDoublerDoublesWhatTheAbilityCreates(string line, string name, int count, bool tapped)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = Table.Of(game).You;
        await ScenarioKit.PutReplacement(game, you, "Doubling Season");
        var source = Put(game, you, you, line);

        await Activate(game, you, source);

        Made(game, you, PredefinedToken.Named(name), count * 2, tapped);
    }

    [Fact]
    public async Task Replacement_ADoublerOfAnotherPlayer_DoublesNothingOfYours()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var table = Table.Of(game);
        await ScenarioKit.PutReplacement(game, table.Foe, "Doubling Season");
        var source = Put(game, table.You, table.You, "{T}: Create a Treasure token.");

        await Activate(game, table.You, source);

        Made(game, table.You, PredefinedToken.Treasure, 1);
    }

    [Theory]
    [InlineData("{T}: Create a Treasure token.", "Treasure", 1)]
    [InlineData("{T}: Create two Food tokens.", "Food", 2)]
    public async Task LastKnownInformation_TheSourceLeavesBeforeItResolves_AndTheTokensAreStillMade(string line, string name, int count)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = Table.Of(game).You;
        var source = Put(game, you, you, line);
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(you, ability)).Should().BeTrue();
        game.Services.Stack.GetAll().Should().ContainSingle("the ability waits on the stack");

        ScenarioKit.Leave(game, source, ZoneType.Exile);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Exile);
        Made(game, you, PredefinedToken.Named(name), count);
    }

    [Fact]
    public async Task Copy_ACopyOfThePermanent_CreatesThemForTheCopysController()
    {
        using var game = Table.New(Variant.Copy, ScenarioKit.Library);
        var table = Table.Of(game);
        var staged = Put(game, table.Owner, table.Owner, "{T}: Create a Treasure token.");
        var copy = table.TakeNow(staged);
        copy.ClearSummoningSickness();
        HasOnly(copy, activated: 1, triggered: 0);

        await Activate(game, table.You, copy);

        Made(game, table.You, PredefinedToken.Treasure, 1, beside: copy);
        Tokens(table.Owner).Should().BeEmpty();
    }

    // ── Triggered abilities read it too ─────────────────────────────────

    [Fact]
    public async Task ATriggeredAbility_CreatesThem_WhenItsSourceAttacks()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = Put(game, table.You, table.You, "Whenever this creature attacks, create a Treasure token.", "Creature");
        HasOnly(source, activated: 0, triggered: 1);
        game.SetTurn(table.You);
        game.Script(table.You).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, table.Foe)]));

        await game.RunTurnAsync(table.You);

        Made(game, table.You, PredefinedToken.Treasure, 1);
    }

    [Fact]
    public async Task ATriggeredAbility_CreatesThemTapped_AtTheBeginningOfItsControllersEndStep()
    {
        using var game = Table.New(Variant.ControlChange, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = Put(game, table.Owner, table.You, "At the beginning of your end step, create a tapped Powerstone token.");
        HasOnly(source, activated: 0, triggered: 1);

        await game.BeginStepAsync(StepStateType.End);

        Made(game, table.You, PredefinedToken.Powerstone, 1, tapped: true);
        Tokens(table.Owner).Should().BeEmpty();
    }

    // ── The built card has the one ability it prints ────────────────────

    [Fact]
    public void AnAbilityTheLineDoesNotPrint_IsRejectedByTheCheckEveryGameMakes()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = Table.Of(game).You;

        HasOnly(Put(game, you, you, "{T}: Create a Treasure token."), activated: 1, triggered: 0);

        // A second ability the card does not print: a keyword, and a second copy of the line.
        var withKeyword = Put(game, you, you, "{T}: Create a Treasure token.", extra: "Lifelink");
        var keyword = () => HasOnly(withKeyword, activated: 1, triggered: 0);
        keyword.Should().Throw<XunitException>("an added lifelink is an ability the line does not print");

        var twice = (Card)DefinitionBuild.Build(
            CardDefinition.Artifact(Mint, "")
                .WithAbility(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>("{T}: Create a Treasure token.", new CardEntity { Name = Mint, TypeLine = "Artifact" }, out _)!)
                .WithAbility(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>("{T}: Create a Treasure token.", new CardEntity { Name = Mint, TypeLine = "Artifact" }, out _)!)
                .Build(), you);
        var second = () => HasOnly((Permanent)game.Place(you, twice), activated: 1, triggered: 0);
        second.Should().Throw<XunitException>("two abilities are built for the one line");
    }
}
