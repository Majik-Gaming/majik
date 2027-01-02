using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BaseSizeTriggerInAGameTests
{
    internal const string Warkite = "target creature defending player controls loses all abilities and has base power and toughness 0/1 until end of turn";
    internal const string Animator = "target artifact you control becomes an artifact creature with base power and toughness 5/5 for as long as this creature remains on the battlefield";
    internal const string Eldrazi = "you may have this creature's base power and toughness become equal to that creature's power and toughness until end of turn";
    internal const string ColorlessEntry = "Whenever another colorless creature you control enters";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOldUpkeepTriggerCannotChangeTheWallAfterItLeaves(bool comesBack)
    {
        using var game = NewGame(2);
        var you = game.Alice;
        var wall = (Permanent)game.Place(you, "Wall of Tombstones");
        game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var identity = wall.Ref;
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Assert.Equal(1, game.Services.Stack.Count);
            game.Leave(wall, ZoneType.Exile);
            if (comesBack) game.Enter(you, wall);
            Assert.NotEqual(identity, wall.Ref);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(comesBack ? ZoneType.Battlefield : ZoneType.Exile, wall.Zone);
        Assert.Equal((0, 1), Body(wall));
    }

    // CR 202.2d, 603.2: a hybrid spell has both colors, whichever color pays for it.
    [Theory]
    [InlineData("red and white", "{R/W}", "{R}", "{W}", 4, 2, "first strike", 2)]
    [InlineData("white and black", "{W/B}", "{W}", "{B}", 4, 4, "flying", 4)]
    [InlineData("blue and red", "{U/R}", "{U}", "{R}", 3, 3, null, 4)]
    [InlineData("green and blue", "{G/U}", "{G}", "{U}", 5, 3, "trample", 2)]
    [InlineData("black and green", "{B/G}", "{B}", "{G}", 4, 5, "wither", 4)]
    public async Task BothSpellColorsAreRequired(string colors, string hybrid, string first, string second,
        int power, int toughness, string? keyword, int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.SetTurn(you);
        var rider = keyword is null ? "can't be blocked this turn" : $"gains {keyword} until end of turn";
        var source = Put(game, $"Whenever you cast a spell that's both {colors}",
            $"this creature has base power and toughness {power}/{toughness} until end of turn and {rider}");
        await Cast(first, first);
        await Cast(second, second);
        await game.ResolveAsync();
        Assert.Equal((2, 8), Body(source));
        await Cast(hybrid, second);
        await game.ResolveAsync();
        Assert.Equal((power, toughness), Body(source));
        if (keyword is not null) Assert.True(source.HasEffectiveKeyword(keyword));

        async Task Cast(string cost, string payment)
        {
            var spell = CastSpells.Hold(game, you, new CastSpells.Spell(cost, CardType.Instant, []));
            game.AddMana(you, payment);
            Assert.True(await game.CastAsync(you, spell));
        }
    }

    // CR 508.5, 608.2b: this attack's defender is the only eligible controller. Leaving invalidates the target.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task DefenderComesFromTheAttackAndTheTargetIsRechecked(int seats, bool removeTarget)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players.Last();
        var attacker = Put(game, "Whenever this creature attacks", Warkite);
        var target = (Permanent)game.Place(foe, "Air Elemental");
        var irrelevant = game.Players.Where(seat => seat != foe).Select(seat => game.Place(seat, "Air Elemental")).ToArray();
        game.SetTurn(you);
        attacker.ClearSummoningSickness();
        game.Script(you).QueueTargetChoice(request =>
        {
            Assert.Contains(target, request.LegalCandidates);
            Assert.All(irrelevant, card => Assert.DoesNotContain(card, request.LegalCandidates));
            return [target];
        });
        await DefendingPlayerDamageInAGameTests.Declare(game, you, (attacker, foe));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Equal((4, 4), Body(target));
        game.Leave(removeTarget ? target : attacker, ZoneType.Exile);
        await game.ResolveAsync();
        if (!removeTarget)
        {
            Assert.Equal((0, 1), Body(target));
            Assert.False(target.HasEffectiveKeyword("Flying"));
        }
    }

    // CR 611.2b, 400.7: a source that leaves before resolution cannot begin the duration.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task AnAnimationLastsOnlyWhileItsOriginalSourceIsPresent(int seats, bool leavesBeforeResolution)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var source = Put(game, "When this creature enters", Animator, ZoneType.Hand);
        var target = (Permanent)game.Place(you, "Sol Ring");
        game.Script(you).QueueTargets([target]);
        await game.EnterAsync(you, source);
        if (leavesBeforeResolution) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        if (!leavesBeforeResolution)
        {
            Assert.True(CurrentCharacteristics.HasType(target, CardType.Artifact));
            Assert.True(CurrentCharacteristics.HasType(target, CardType.Creature));
            Assert.Equal((5, 5), Body(target));
            game.Leave(source, ZoneType.Exile);
        }
        Assert.False(CurrentCharacteristics.HasType(target, CardType.Creature));
    }

    // CR 107.1b, 608.2d, 608.2h: the optional change uses both last-known values, including negative power.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task TheEntrantsLastSizeIsTakenOnceIfYouAccept(int seats, bool accept)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Eldrazi Mimic");
        var colored = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        await game.EnterAsync(you, colored);
        await game.ResolveAsync();
        Assert.Equal((2, 1), Body(source));

        var entrant = TriggerEventGame.Creature(game, you, ZoneType.Hand);
        await game.EnterAsync(you, entrant);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(entrant, -4, 3));
        game.Leave(entrant, ZoneType.Exile);
        game.Script(you).QueueYesNo(accept);
        await game.ResolveAsync();
        Assert.Equal(accept ? (-3, 7) : (2, 1), Body(source));
    }

    // CR 601.2c, 603.3d: zero is a legal choice. CR 613.1d–f: animation retains land, sets colors and grants trample.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task TheAnimatedLandCanAttackWithoutChoosingAnotherCreature(int seats, bool choose)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players.Last();
        var land = (Permanent)game.Place(you, "Restless Vinestalk");
        var target = (Permanent)game.Place(foe, "Air Elemental");
        game.SetTurn(you);
        game.AddMana(you, "{3}{G}{U}");
        Assert.True(await game.ActivateAsync(you, land.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();
        Assert.Equal((5, 5), Body(land));
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.Contains(CardSubtype.Plant, CurrentCharacteristics.Subtypes(land));
        Assert.Equal(new[] { ManaColor.Blue, ManaColor.Green }, CurrentCharacteristics.Colors(land).Order());
        Assert.True(land.HasEffectiveKeyword("Trample"));
        land.ClearSummoningSickness();
        game.Script(you).QueueTargetChoice(request =>
        {
            Assert.Contains(target, request.LegalCandidates);
            Assert.DoesNotContain(land, request.LegalCandidates);
            return choose ? [target] : [];
        });
        await DefendingPlayerDamageInAGameTests.Declare(game, you, (land, foe));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        Assert.Single(game.Script(you).TargetRequestsSeen);
        await game.ResolveAsync();
        Assert.Equal(choose ? (3, 3) : (4, 4), Body(target));
        Assert.Equal((5, 5), Body(land));
    }

    private static TestGame NewGame(int seats) => seats == 2 ? new() : new(carol: new(), dave: new());

    private static Permanent Put(TestGame game, string head, string words, ZoneType zone = ZoneType.Battlefield) =>
        (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Form Source", "", 2, 8)
                .WithAbility(TriggerProductGame.Frame(head, words)).Build(), game.Alice), zone);

    private static (int, int) Body(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());
}
