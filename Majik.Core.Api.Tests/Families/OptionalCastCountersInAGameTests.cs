using System.Collections.Immutable;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class OptionalCastCountersInAGameTests
{
    private const string Mauler = "Taurean Mauler";
    private const string Ancient = "Forgotten Ancient";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ProductionAdmissionIncludesMaulerAndStillRefusesAncient(int seats)
    {
        var refused = CardPlayability.RefusedIn([Mauler, Ancient], EmbeddedCardRepository.Shared, seats);
        refused.Should().ContainSingle().Which.Name.Should().Be(Ancient);
    }

    // The pool's family sweep admits complete cards. The cast line also works on this partial card.
    [Fact]
    [Validates(Ancient, 1)]
    public Task ForgottenAncientCastsCounterProof() => PlayAncient(Variant.Plain);

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = TriggeredLineFamily.PlayerCastCounter)]
    public Task ForgottenAncientPlacesTheDoubledAmount() => PlayAncient(Variant.Plain, doubled: true);

    internal static async Task PlayAncient(Variant variant, bool doubled = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(Ancient);
        var row = EmbeddedCardRepository.Shared.GetByName(Ancient)!;
        var line = PrintedLines.Of(row).Single(l => l.Number == 1).RecordText;
        var reading = new TriggeredLineFamily().Read(row, line)!;
        var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
        if (doubled)
        {
            await ScenarioKit.PutReplacement(game, table.You, "Doubling Season");
            words = words with { Doubler = table.You };
        }
        await Verify(game, table.You, table.Foe, source, words, sourceLeaves: false);
    }

    [Theory]
    [InlineData("an opponent casts a spell", "you cast a spell")]
    [InlineData("an opponent casts a spell", "an opponent casts a creature spell")]
    [InlineData("an opponent casts a spell", "an opponent casts their second spell each turn")]
    [InlineData("you may put", "put")]
    [InlineData("a +1/+1 counter", "two +1/+1 counters")]
    [InlineData("a +1/+1 counter", "a -1/-1 counter")]
    [InlineData("this creature", "target creature")]
    [InlineData("this creature", "this creature and draw a card")]
    public void WholeLineRefusesAnUnprovedVariation(string original, string changed)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Mauler)!;
        var line = PrintedLines.Of(row).Single(l => l.Number == 2).RecordText;
        var family = new TriggeredLineFamily();
        family.Read(row, line).Should().NotBeNull();
        family.Read(row, line.Replace(original, changed, StringComparison.Ordinal)).Should().BeNull();
    }

    [Fact]
    public async Task OpponentExcludesTeamButAnyPlayerIncludesThem()
    {
        using var game = new TestGame(carol: new(), dave: new(),
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2));
        var mauler = (Permanent)game.Place(game.Alice, Mauler);
        var ancient = (Permanent)game.Place(game.Alice, Ancient);
        var actor = game.Script(game.Alice);

        actor.QueueYesNo(false);
        await Cast(game, game.Bob);
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();
        actor.YesNoAsked.Should().Equal(Question(ancient));
        Count(ancient).Should().Be(0);
        Count(mauler).Should().Be(0);

        actor.QueueYesNo(true);
        actor.QueueYesNo(true);
        await Cast(game, game.Players[3]);
        game.Services.Triggers.PendingCount.Should().Be(2);
        await game.ResolveAsync();
        Count(ancient).Should().Be(1);
        Count(mauler).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartedOrBlinkedSourceAsksNothing(bool returns)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Mauler);
        await Cast(game, game.Bob);
        game.Services.Triggers.PendingCount.Should().Be(1);
        game.Leave(source, ZoneType.Exile);
        if (returns)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
        }

        await game.ResolveAsync();

        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        Count(source).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CounteringTheSpellLeavesTheChoiceAndCounteringTheFiringRemovesIt(bool counterFiring)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Mauler);
        await Cast(game, game.Bob);
        game.Services.Triggers.PendingCount.Should().Be(1);

        using (game.Game.EnterScope())
        {
            if (counterFiring)
            {
                await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Bob,
                    game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context());
                var firing = game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Subject;
                OracleSpellBinder.CounterSpell(game.Services.Stack, firing).Should().BeTrue();
            }
            else
            {
                Fx.Counter(game.Services.Stack, (Spell)game.Services.Stack.Top!);
                game.Script(game.Alice).QueueYesNo(true);
            }
        }

        await game.ResolveAsync();
        game.Script(game.Alice).YesNoAsked.Should().Equal(counterFiring ? [] : [Question(source)]);
        Count(source).Should().Be(counterFiring ? 0 : 1);
    }

    [Theory]
    [InlineData("Solemnity", false, 0)]
    [InlineData("Vorinclex, Monstrous Raider", true, 0)]
    [InlineData("Doubling Season", true, 2)]
    public async Task ProhibitionRemovesTheChoiceButAmountReplacementsApplyAfterYes(string replacement, bool asks, int amount)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Mauler);
        game.Place(amount > 0 ? game.Alice : game.Bob, replacement);
        var hits = game.Record<CounterAddedEvent>();
        await Cast(game, game.Bob);
        game.Services.Triggers.PendingCount.Should().Be(1);
        if (asks) game.Script(game.Alice).QueueYesNo(true);

        await game.ResolveAsync();

        game.Script(game.Alice).YesNoAsked.Should().Equal(asks ? [Question(source)] : []);
        Count(source).Should().Be(amount);
        hits.Should().HaveCount(amount > 0 ? 1 : 0);
    }

    [Fact]
    public async Task TheFiringControllerAnswersAndPlacesCountersAfterControlChanges()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, Mauler);
        game.Place(game.Bob, "Vorinclex, Monstrous Raider");
        await Cast(game, game.Carol);
        Steal(game, source, game.Bob);
        game.Script(game.Alice).QueueYesNo(true);

        await game.ResolveAsync();

        game.Script(game.Alice).YesNoAsked.Should().Equal(Question(source));
        game.Script(game.Bob).YesNoAsked.Should().BeEmpty();
        Count(source).Should().Be(0, "Vorinclex halves Alice's placement even on a creature Bob now controls");
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task DesktopBotAcceptsItsOwnBenefitAndDeclinesToBenefitAnOpponent(bool stolen, int amount)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Mauler);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", Strategy: "heuristic", RandomSeed: 1)));
        await Cast(game, game.Bob);
        if (stolen) Steal(game, source, game.Bob);
        await game.ResolveAsync();

        Count(source).Should().Be(amount);
    }

    [Fact]
    public async Task OpponentsOrderTheirFiringsBySeatAndSpellCopiesDoNotAddOne()
    {
        using var game = new TestGame(carol: new());
        var bob = (Permanent)game.Place(game.Bob, Mauler);
        var carol = (Permanent)game.Place(game.Carol, Mauler);
        var additions = game.Record<CounterAddedEvent>();
        await Cast(game, game.Alice);
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Alice);
        game.Services.Triggers.PendingCount.Should().Be(2);
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Carol).QueueYesNo(true);

        await game.ResolveAsync();

        additions.Select(e => e.Target).Should().Equal(carol, bob);
        Count(bob).Should().Be(1);
        Count(carol).Should().Be(1);
    }

    internal static async Task Verify(TestGame game, Player you, Player foe, Permanent source, TriggeredWords words, bool sourceLeaves)
    {
        var before = Count(source);
        var untouched = (Permanent)game.Place(you, "Grizzly Bears");
        var answering = game.Script(you);
        var first = game.Players.Last(p => p != you);
        await Cast(game, first);
        game.Services.Triggers.PendingCount.Should().Be(1);
        answering.YesNoAsked.Should().BeEmpty("the decision is made on resolution");
        if (sourceLeaves)
        {
            game.Leave(source, ZoneType.Exile);
            await game.ResolveAsync();
            answering.YesNoAsked.Should().BeEmpty();
            Count(source).Should().Be(0);
            return;
        }
        answering.QueueYesNo(false);
        await game.ResolveAsync();
        answering.YesNoAsked.Should().Equal(Question(source));
        Count(source).Should().Be(before);

        await Cast(game, foe, "Sol Ring");
        answering.QueueYesNo(true);
        await game.ResolveAsync();
        var step = words.Counters * (you == words.Doubler ? 2 : 1);
        Count(source).Should().Be(before + step);

        var any = words.Trigger == "Whenever a player casts a spell";
        await Cast(game, you);
        game.Services.Triggers.PendingCount.Should().Be(any ? 1 : 0);
        if (any) answering.QueueYesNo(true);
        await game.ResolveAsync();
        Count(source).Should().Be(before + step * (any ? 2 : 1));
        Count(untouched).Should().Be(0);
    }

    private static async Task Cast(TestGame game, Player caster, string spellName = "Ornithopter")
    {
        game.SetTurn(caster);
        var spell = game.Place(caster, spellName, ZoneType.Hand);
        if (spellName == "Sol Ring") game.AddMana(caster, "1");
        (await game.CastAsync(caster, spell)).Should().BeTrue();
    }

    private static void Steal(TestGame game, Permanent source, Player player)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(ControlEffects.Gain(source, player));
    }

    private static string Question(Permanent source) => $"{source.Name}: put a +1/+1 counter on this creature?";

    private static int Count(Permanent source) => source.Counters.Count(CounterType.PlusOnePlusOne);
}
