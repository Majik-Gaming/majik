using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class FirespitterWhelpInAGameTests
{
    internal const string Whelp = "Firespitter Whelp";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = TriggeredLineFamily.FilteredCastOpponentDamage;

    internal static async Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Cast fixture", "", 2, 2);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        await PlayCastMatrix(game, game.Alice, source);
        await VerifyKindredCast(game, game.Alice, source);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeckBuiltWhelpFliesAndRespondsToBothKindsOfSpells(int seats)
    {
        CardPlayability.RefusedIn([Whelp], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        var you = game.Players[^1];
        var source = (Permanent)game.Place(you, Whelp, ZoneType.Hand);
        await Cast(game, you, source, "2R");
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.HasEffectiveKeyword("Flying").Should().BeTrue();

        await PlayCastMatrix(game, you, source);
    }

    internal static async Task Verify(TestGame game, Player you, Permanent source, Action? beforeResolution = null,
        int[]? expectedAmounts = null)
    {
        var targets = game.Record<TargetsChosenEvent>();
        var dragon = game.Place(you, "Thunderbreak Regent", ZoneType.Hand);
        await CastAndVerify(game, you, source, dragon, "2RR", fires: true,
            beforeResolution: beforeResolution, expectedAmounts: expectedAmounts);
        targets.Should().BeEmpty();
    }

    private static async Task PlayCastMatrix(TestGame game, Player you, Permanent source)
    {
        var foe = game.Players.First(player => player != you);
        var bear = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        await CastAndVerify(game, you, source, bear, "1G", fires: false);

        var ring = game.Place(you, "Sol Ring", ZoneType.Hand);
        await CastAndVerify(game, you, source, ring, "1", fires: true);
        await Verify(game, you, source);

        var opposingRing = game.Place(foe, "Sol Ring", ZoneType.Hand);
        await CastAndVerify(game, foe, source, opposingRing, "1", fires: false);
    }

    [Fact]
    public async Task AKindredSpellMatchingBothAlternativesCausesOneFiring()
    {
        using var game = new TestGame(carol: new());
        await VerifyKindredCast(game, game.Alice, (Permanent)game.Place(game.Alice, Whelp));
    }

    private static Task VerifyKindredCast(TestGame game, Player you, Permanent source)
    {
        // Nameless Inversion has a changeling proof. Its own effect is outside strict admission.
        var foe = game.Players.First(player => player != you);
        var kindred = game.Place(you, "Nameless Inversion", ZoneType.Hand);
        var giant = game.Place(foe, "Hill Giant");
        return CastAndVerify(game, you, source, kindred, "1B", fires: true, target: giant, beforeResolution: () =>
        {
            CurrentCharacteristics.HasType(kindred, CardType.Creature).Should().BeFalse();
            CurrentCharacteristics.HasSubtype(kindred, CardSubtype.Dragon).Should().BeTrue();
        });
    }

    [Theory]
    [InlineData(false, "2R", 0)]
    [InlineData(true, "4R", 1)]
    public async Task OnlyTheAnnouncedModalFaceCounts(bool back, string mana, int expected)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, Whelp);
        var birgi = game.Place(game.Alice, "Birgi, God of Storytelling", ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        var hits = game.Record<DamageDealtEvent>();

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(birgi, [], MdfcBackFace: back))).Should().BeTrue();
        ((Spell)game.Services.Stack.Top!).Card.Name.Should().Be(back ? "Harnfel, Horn of Bounty" : "Birgi, God of Storytelling");
        game.Services.Triggers.PendingCount.Should().Be(expected);
        await game.ResolveAsync();

        hits.Should().HaveCount(expected).And.OnlyContain(hit => hit.Amount == 1
            && hit.SourceCard == source && hit.TargetPlayer == game.Bob);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition, Wording = "each opponent")]
    public async Task TheThirdSeatDamagesBothItsOpponents()
    {
        using var game = new TestGame(carol: new());
        await Verify(game, game.Carol, (Permanent)game.Place(game.Carol, Whelp));
        game.Players.Select(player => player.LifeTotal).Should().Equal(19, 19, 20);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheFiringKeepsTheControllerWhoCastTheSpell()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Bob, Whelp);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        var hits = game.Record<DamageDealtEvent>();
        await Verify(game, game.Alice, source, beforeResolution: () =>
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol)));
        source.Controller.Should().BeSameAs(game.Carol);
        hits.Should().HaveCount(2).And.OnlyContain(hit => hit.DealingController == game.Carol);
        hits.Select(hit => hit.TargetPlayer).Should().BeEquivalentTo(new[] { game.Bob, game.Carol });
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyIsTheDamageSourceForItsControllersSpell()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Whelp);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Alice));
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
        await Verify(game, game.Alice, copy);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task BlinkingTheSourceKeepsTheOriginalDamageSource()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Whelp);
        var old = source.Ref;
        var hits = game.Record<DamageDealtEvent>();
        await Verify(game, game.Alice, source, beforeResolution: () =>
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
    public async Task PreventionAndDoublingAreAppliedToTheirOwnSeats()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, Whelp);
        game.Services.Replacements.Register(new PreventAllDamageToYouAndYourPermanentsShield(game.Bob));
        game.Services.Replacements.Register(new DamageDoubleReplacement(intent => intent.TargetPlayer == game.Carol));

        await Verify(game, game.Alice, source, expectedAmounts: [0, 0, 2, 1]);
    }

    [Fact]
    public async Task AWaitingFiringResolvesIndependentlyInNestedForks()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Whelp);
        await Cast(game, game.Alice, game.Place(game.Alice, "Sol Ring", ZoneType.Hand), "1");
        game.Services.Triggers.PendingCount.Should().Be(1);
        var first = Fork(game.Players, game.Services, 3115);
        var nested = Fork(first.State.Players, first.Game.Services, 8810);

        await Resolve(first, source.InstanceId);
        await Resolve(nested, source.InstanceId);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 20);
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 19, 19);

        static SandboxGame Fork(IReadOnlyList<Player> players, GameServices services, int seed) =>
            SandboxGame.From(players, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                services.Stack, services.TurnState, EmbeddedCardRepository.Shared);

        static async Task Resolve(SandboxGame fork, Guid sourceId)
        {
            fork.State.IsComplete.Should().BeTrue();
            var hits = new List<DamageDealtEvent>();
            fork.Game.Services.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();

            hits.Should().HaveCount(2).And.OnlyContain(hit => hit.Amount == 1
                && hit.SourceCard == fork.State.CardMap[sourceId] && hit.DamageType == DamageType.Ability);
        }
    }

    private static async Task CastAndVerify(TestGame game, Player caster, Permanent source, Card spell, string mana, bool fires,
        Card? target = null, Action? beforeResolution = null, int[]? expectedAmounts = null)
    {
        var before = game.Players.Select(player => player.LifeTotal).ToArray();
        var amounts = expectedAmounts ?? game.Players.Select(player => fires && player != caster ? 1 : 0).ToArray();
        var hits = game.Record<DamageDealtEvent>();
        await Cast(game, caster, spell, mana, target);
        if (fires)
        {
            var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
            firing.SourceObject.Should().Be(source.Ref);
            firing.Controller.Should().BeSameAs(caster);
            firing.TargetRequests.Should().BeEmpty();
        }
        else game.Services.Triggers.PendingCount.Should().Be(0);

        hits.Should().BeEmpty();
        beforeResolution?.Invoke();
        await game.ResolveAsync();

        for (var seat = 0; seat < game.Players.Count; seat++)
        {
            var player = game.Players[seat];
            player.LifeTotal.Should().Be(before[seat] - amounts[seat]);
            var toPlayer = hits.Where(hit => hit.TargetPlayer == player);
            if (amounts[seat] == 0) toPlayer.Should().BeEmpty();
            else
            {
                toPlayer.Should().ContainSingle().Which.Amount.Should().Be(amounts[seat]);
                toPlayer.Should().OnlyContain(hit => hit.SourceCard == source && hit.TargetCard == null
                    && hit.DamageType == DamageType.Ability);
            }
        }
    }

    private static async Task Cast(TestGame game, Player caster, Card spell, string mana, Card? target = null)
    {
        game.SetTurn(caster);
        game.AddMana(caster, mana);
        (await game.CastAsync(caster, spell, target is null ? [] : [target])).Should().BeTrue();
    }
}
