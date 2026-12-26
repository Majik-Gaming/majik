using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(ExpendGraveyardReturnFamily.FamilyName)]
public sealed partial class ExpendGraveyardReturnInAGameTests
{
    private const string Scout = "Trailtracker Scout";
    private const string OneManaSpell = "Universal Automaton";
    private static readonly ExpendGraveyardReturnFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    [Fact]
    public async Task TheEighthManaSpentOnSpellsReturnsTheChosenCard()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var scout = (Permanent)game.Place(you, Scout);
        scout.ClearSummoningSickness();
        var target = game.Place(you, "Forest", ZoneType.Graveyard);
        var untouched = game.Place(you, "Ornithopter", ZoneType.Graveyard);
        var rootwalla = game.Place(you, "Rootwalla");
        await SpendSeven(game, you);

        game.AddMana(you, "1G");
        Assert.True(await game.ActivateAsync(you, Assert.Single(rootwalla.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(7, you.ManaSpentOnSpellsThisTurn);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        Assert.Equal(ZoneType.Graveyard, target.Zone);

        game.Script(you).QueueTargets([target]);
        var crossing = await Cast(game, you, OneManaSpell);
        Assert.Equal(1, crossing.ManaSpent.From(scout.Ref));
        Assert.True(scout.IsTapped);
        Assert.Equal(8, you.ManaSpentOnSpellsThisTurn);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0)));
        Assert.Equal(scout.Ref, firing.SourceObject);
        Assert.Same(you, firing.Controller);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, target.Zone);
        Assert.Equal(ZoneType.Graveyard, untouched.Zone);
        await Cast(game, you, OneManaSpell, "1");
        Assert.Equal(9, you.ManaSpentOnSpellsThisTurn);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, untouched.Zone);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimLetsTheThirdSeatChooseOneOfItsPermanentCards(string name)
    {
        using var game = new TestGame(carol: new());
        var you = game.Carol;
        game.SetTurn(you);
        var scout = game.Place(you, name);
        var eligible = new[] { "Forest", "Ornithopter", "Centaur Courser", "Rancor", "Karn Liberated", "Invasion of Zendikar" }
            .Select(card => game.Place(you, card, ZoneType.Graveyard)).ToArray();
        var target = eligible[^1];
        var instant = game.Place(you, "Nameless Inversion", ZoneType.Graveyard);
        var sorcery = game.Place(you, "Divination", ZoneType.Graveyard);
        var foreign = game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        var wrongZone = game.Place(you, "Ornithopter");
        var prompts = 0;
        game.Script(you).OtherTargets = request =>
        {
            prompts++;
            Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
            Assert.Equivalent(eligible, request.LegalCandidates, strict: true);
            return [target];
        };
        var crossing = await ExpendToPrintedThreshold(game, you, name);
        Assert.Same(crossing, game.Services.Stack.Top);
        Assert.Equal(scout.Ref, Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0))).SourceObject);
        await game.ResolveAsync();

        Assert.Equal(1, prompts);
        Assert.Equal(ZoneType.Hand, target.Zone);
        Assert.All(eligible[..^1].Append(instant).Append(sorcery).Append(foreign),
            card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.Equal(ZoneType.Battlefield, wrongZone.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheTriggerCanChooseZeroTargets(bool hasCandidate)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var scout = game.Place(you, Scout);
        var candidate = game.Place(you, hasCandidate ? "Forest" : "Lightning Bolt", ZoneType.Graveyard);
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
            Assert.Equal(hasCandidate ? new object[] { candidate } : [], request.LegalCandidates);
            return [];
        };
        var chosen = game.Record<TargetsChosenEvent>();
        var resolutions = game.Record<StackObjectResolvedEvent>();
        await ExpendToPrintedThreshold(game, you, Scout);
        Assert.Equal(scout.Ref, Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0))).SourceObject);
        await game.ResolveAsync();

        Assert.Empty(chosen);
        var resolved = Assert.Single(resolutions.Select(item => item.StackObject).OfType<TriggeredAbility>());
        Assert.Equal(scout.Ref, resolved.SourceObject);
        Assert.Empty(resolved.ChosenTargets.SelectMany(slot => slot));
        Assert.True(game.Services.Stack.IsEmpty);
        Assert.Equal(ZoneType.Graveyard, candidate.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APlayersCommanderGameCountsManaSpentBeforeScoutEntersAndRestartsNextTurn(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Scout], EmbeddedCardRepository.Shared, seats));
        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        var first = game.Place(you, "Forest", ZoneType.Graveyard);
        var second = game.Place(you, "Ornithopter", ZoneType.Graveyard);
        await Cast(game, you, "Hill Giant", "3R");
        await game.ResolveAsync();
        var entry = await Cast(game, you, Scout, "1G");
        await game.ResolveAsync();
        var scout = Assert.IsAssignableFrom<Permanent>(entry.Card);
        Assert.True(scout.HasSummoningSickness);
        await Cast(game, you, OneManaSpell, "1");
        await game.ResolveAsync();
        Assert.Equal(7, you.ManaSpentOnSpellsThisTurn);

        game.Script(you).QueueTargets([first]);
        await Cast(game, you, OneManaSpell, "1");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.False(scout.IsTapped);

        var script = game.Script(you);
        var largeSpell = game.Place(you, "Crash of Rhinos", ZoneType.Hand);
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(you, "5GG");
            return new PriorityAction.CastSpell(largeSpell, []);
        });
        script.QueueTargets([second]);
        await game.RunTurnAsync(you, 2);
        Assert.Equal(ZoneType.Hand, second.Zone);
        Assert.True(scout.IsTapped);
        Assert.Equal(ZoneType.Battlefield, largeSpell.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenCopysControllerOwnsItsFiringAndItKeepsTheExactChosenObject(bool leaveAndReturn)
    {
        using var game = new TestGame(carol: new());
        var you = game.Carol;
        game.SetTurn(you);
        var original = (Permanent)game.Place(game.Bob, Scout);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, you));
        var other = game.Place(you, "Forest", ZoneType.Graveyard);
        var chosen = game.Place(you, "Forest", ZoneType.Graveyard);
        var old = chosen.Ref;
        game.Script(you).QueueTargets([chosen]);
        game.Services.EventBus.Subscribe<TargetsChosenEvent>(announcement =>
        {
            if (announcement.StackObject is not TriggeredAbility firing || firing.SourceObject != copy.Ref) return;
            game.Services.Effects.Register(ControlEffects.Gain(copy, game.Bob));
            if (!leaveAndReturn) return;
            game.Services.Zones.MoveCard(chosen, ZoneType.Graveyard, ZoneType.Exile);
            game.Services.Zones.MoveCard(chosen, ZoneType.Exile, ZoneType.Graveyard);
        });
        await ExpendToPrintedThreshold(game, you, Scout);
        Assert.Equal(copy.Ref, Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.QueuedSince(0))).SourceObject);
        await game.ResolveAsync();

        Assert.Same(game.Bob, copy.Controller);
        Assert.Equal(ZoneType.Graveyard, other.Zone);
        Assert.Equal(leaveAndReturn ? ZoneType.Graveyard : ZoneType.Hand, chosen.Zone);
        Assert.NotEqual(old, chosen.Ref);
    }

    private static async Task<Spell> ExpendToPrintedThreshold(TestGame game, Player player, string source)
    {
        var reading = Assert.Single(Family.LinesOf(source)).Reading;
        var threshold = int.Parse(reading.Parameters, System.Globalization.CultureInfo.InvariantCulture);
        for (var spent = 1; spent < threshold; spent++)
        {
            await Cast(game, player, OneManaSpell, "1");
            Assert.Equal(spent, player.ManaSpentOnSpellsThisTurn);
            Assert.Equal(0, game.Services.Triggers.PendingCount);
            await game.ResolveAsync();
        }
        var crossing = await Cast(game, player, OneManaSpell, "1");
        Assert.Equal(threshold, player.ManaSpentOnSpellsThisTurn);
        return crossing;
    }

    private static async Task SpendSeven(TestGame game, Player player)
    {
        await Cast(game, player, "Hill Giant", "3R");
        await game.ResolveAsync();
        await Cast(game, player, "Centaur Courser", "2G");
        await game.ResolveAsync();
        Assert.Equal(7, player.ManaSpentOnSpellsThisTurn);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    private static async Task<Spell> Cast(TestGame game, Player player, string name, string? mana = null)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        if (mana is not null) game.AddMana(player, mana);
        Assert.True(await game.CastAsync(player, card));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(card, spell.Card);
        return spell;
    }
}
