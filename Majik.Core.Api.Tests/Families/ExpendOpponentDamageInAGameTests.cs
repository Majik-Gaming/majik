using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed partial class ExpendOpponentDamageInAGameTests
{
    internal const string Slinger = "Teapot Slinger";
    internal const string ManaSpell = "Universal Automaton";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = TriggeredLineFamily.ExpendOpponentDamage;

    [GeneratedRegex(@"^Whenever you expend (\d+), ~ deals (\d+) damage to each opponent\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    internal static (int Threshold, int Damage) Expected(LineReading reading)
    {
        var words = Printed().Match(TriggeredLineProof.Line(reading));
        Assert.True(words.Success);
        return (int.Parse(words.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(words.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    internal static Task Baseline(TestGame game, (int Threshold, int Damage) expected, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Expend fixture", "", 3, 4);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        return Verify(game, game.Alice, source, expected);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeckBuiltSlingerCastsAndHitsEachOpponentInAPlayersGame(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Slinger], repository, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var source = (Permanent)game.Place(you, Slinger, ZoneType.Hand);
        game.AddMana(you, "3R");
        (await game.CastAsync(you, source)).Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.HasEffectiveKeyword("Menace").Should().BeTrue();

        await game.RunTurnAsync(game.Alice, 2);
        await Verify(game, you, source, (4, 2));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition, Wording = "each opponent")]
    public async Task BothOtherSeatsAreDamagedBeforeTheFirstHitIsPublished()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Carol, Slinger);
        var totalsAtFirstHit = new List<int[]>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(hit =>
        {
            if (hit.SourceCard == source) totalsAtFirstHit.Add(game.Players.Select(player => player.LifeTotal).ToArray());
        });

        await Verify(game, game.Carol, source, (4, 2));

        totalsAtFirstHit.Should().HaveCount(2);
        totalsAtFirstHit.Should().OnlyContain(totals => totals.SequenceEqual(new[] { 18, 18, 20 }));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheFiringExcludesItsControllerEvenAfterTheSourceChangesControl()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Bob, Slinger);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));

        await Verify(game, game.Alice, source, (4, 2), () =>
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol)));
        source.Controller.Should().BeSameAs(game.Carol);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyIsTheDamageSourceWhenItsControllerExpends()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Slinger);
        var source = Assert.Single(Majik.Core.Tokens.TokenFactory.CreateCopies(original, game.Alice));
        await Verify(game, game.Alice, source, (4, 2));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task BlinkingTheSourceKeepsTheOriginalDamagingObject()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Slinger);
        var old = source.Ref;
        var hits = game.Record<DamageDealtEvent>();
        await Verify(game, game.Alice, source, (4, 2), () =>
        {
            game.Leave(source, ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        });

        source.Ref.Should().NotBe(old);
        hits.Should().OnlyContain(hit => hit.ExplicitSource!.Object == old
            && hit.ExplicitSource.LastKnown!.Ref == old && hit.DealingController == game.Alice);
        game.Services.TurnState.WasDealtDamageBy(game.Bob, old, combat: false).Should().BeTrue();
        game.Services.TurnState.WasDealtDamageBy(game.Bob, source.Ref, combat: false).Should().BeFalse();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AShieldAndAnOpponentLeavingDoNotPreventTheOtherHit()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, Slinger);
        var shielded = game.Bob;
        var departing = game.Players[3];
        game.Services.Replacements.Register(new PreventAllDamageToYouAndYourPermanentsShield(shielded));

        await Verify(game, game.Alice, source, (4, 2), () =>
        {
            _ = game.Game.ConcedeWhenNextChecked(departing);
        }, expectedRecipients: [game.Carol]);
        departing.HasLost.Should().BeTrue();
    }

    [Fact]
    public async Task AQueuedFiringUsesTheForksOwnStackAndLeavesTheOriginalUntouched()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Slinger);
        await Expend(game, game.Alice, 4);
        var fork = SandboxGame.From(game.Players, new GameRandom(3819), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        var forkHits = new List<DamageDealtEvent>();
        fork.Game.Services.EventBus.Subscribe<DamageDealtEvent>(forkHits.Add);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();

        forkHits.Should().HaveCount(2).And.OnlyContain(hit => hit.Amount == 2
            && hit.SourceCard == fork.State.CardMap[source.InstanceId] && hit.DamageType == DamageType.Ability);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 20);
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 18, 18);
    }

    internal static async Task Verify(TestGame game, Player you, Permanent source, (int Threshold, int Damage) expected,
        Action? beforeResolution = null, Player[]? expectedRecipients = null)
    {
        var recipients = expectedRecipients ?? game.Players.Where(player => player != you).ToArray();
        var before = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        var hits = game.Record<DamageDealtEvent>();
        var targets = game.Record<TargetsChosenEvent>();
        await Expend(game, you, expected.Threshold);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
        firing.SourceObject.Should().Be(source.Ref);
        firing.Controller.Should().BeSameAs(you);
        firing.TargetRequests.Should().BeEmpty();
        hits.Should().BeEmpty();
        beforeResolution?.Invoke();
        await game.ResolveAsync();

        await CastOne(game, you);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        targets.Should().BeEmpty();
        hits.Select(hit => hit.TargetPlayer).Should().BeEquivalentTo(recipients);
        hits.Should().OnlyContain(hit => hit.SourceCard == source && hit.Amount == expected.Damage
            && hit.TargetCard == null && hit.DamageType == DamageType.Ability);
        foreach (var player in before.Keys)
            player.LifeTotal.Should().Be(before[player] - (recipients.Contains(player) ? expected.Damage : 0));
    }

    private static async Task Expend(TestGame game, Player you, int threshold)
    {
        game.SetTurn(you);
        for (var spent = 1; spent <= threshold; spent++)
        {
            await CastOne(game, you);
            you.ManaSpentOnSpellsThisTurn.Should().Be(spent);
            if (spent == threshold) break;
            game.Services.Triggers.PendingCount.Should().Be(0);
            await game.ResolveAsync();
        }
    }

    private static async Task CastOne(TestGame game, Player you)
    {
        var spell = game.Place(you, ManaSpell, ZoneType.Hand);
        game.AddMana(you, "R");
        (await game.CastAsync(you, spell)).Should().BeTrue();
    }
}
