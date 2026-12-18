using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// CR 106.6a, 603.7a, 903.3, 205.3m in real Commander games: mana whose line says "When that mana is spent to cast a creature
/// spell that shares a creature type with your commander, scry 1" is a delayed trigger of the spell it pays for. The
/// permanent is a fixture that prints exactly the clause and the rider (the card's own lines are proved by its family,
/// <c>commander-identity-scry-mana</c>). The scry shows as the top card of the library going to the bottom: the
/// scripted seat bottoms what it looks at unless told otherwise.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ManaRiderCastInAGameTests
{
    private const string Fixture = "Rider Path";
    private const string Angel = "Aurelia, the Warleader";
    private const string Bears = "Grizzly Bears";
    private const string Cleric = "Cleric of the Forward Order";
    private const string Vitality = "Angel of Vitality";

    private static readonly string[] Partners = ["Thrasios, Triton Hero", "Tymna the Weaver"];

    private static TestGame Game(string[]? mine = null, string[]? theirs = null, string[]? third = null) => new(
        format: GameFormat.Commander,
        alice: new(Deck: ScenarioKit.Library, Commanders: mine ?? [Angel]),
        bob: new(Deck: ScenarioKit.Library, Commanders: theirs ?? ["Kozilek, the Great Distortion"]),
        carol: third is null ? null : new(Deck: ScenarioKit.Library, Commanders: third));

    /// <summary>The fixture on <paramref name="player"/>'s battlefield: "{T}: Add one mana of any color in your
    /// commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with
    /// your commander, scry 1."</summary>
    internal static Permanent Path(TestGame game, Player player, string name = Fixture)
    {
        var definition = CardDefinition.Artifact(name, "{0}")
            .WithAbility(new TapManaDef(default, Set: new ManaOutputSet.CommanderIdentity(),
                Rider: new ManaRiderDef.ScryWhenCreatureSharesType(1)));
        var path = (Permanent)game.Place(player, DefinitionBuild.Build(definition.Build(), player));
        path.ClearSummoningSickness();
        return path;
    }

    /// <summary>Taps <paramref name="path"/> for its mana of <paramref name="color"/> and leaves it in the pool.</summary>
    private static async Task Float(TestGame game, Player player, Permanent path, char color = 'W')
    {
        var ability = path.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated.ToString() == color.ToString());
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(path, ability))).Should().BeTrue();
    }

    private static string Top(Player player) => player.Zones.Library.GetCards().First().Name;

    private static List<IStackObject> Stack(TestGame game) => [.. game.Services.Stack.GetAll()];

    /// <summary>The triggers the casts made, on the stack (CR 603.3b: they wait until a player would receive priority).</summary>
    private static async Task<List<TriggeredAbility>> Triggers(TestGame game)
    {
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Services.Effects.ActivePlayer ?? game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        return [.. Stack(game).OfType<TriggeredAbility>()];
    }

    // 106.6a, 603.3 — plan 6: the trigger is put on the stack above the spell, and its scry resolves before the spell does.
    [Fact]
    public async Task ASpellThatSharesATypeIsPaidWithTheMana_TheTriggerIsAboveItAndTheScryComesFirst()
    {
        using var game = Game();
        var path = Path(game, game.Alice);
        var angel = game.Place(game.Alice, Vitality, ZoneType.Hand);
        await Float(game, game.Alice, path);
        game.AddMana(game.Alice, "2");
        var top = Top(game.Alice);

        (await game.CastAsync(game.Alice, angel)).Should().BeTrue();

        (await Triggers(game)).Should().ContainSingle();
        var stack = Stack(game);
        stack.Should().HaveCount(2);
        game.Services.Stack.Top.Should().BeAssignableTo<TriggeredAbility>("the stack's top is the trigger");
        var trigger = (TriggeredAbility)game.Services.Stack.Top!;
        trigger.Source.Should().BeSameAs(path);
        trigger.Controller.Should().BeSameAs(game.Alice);
        stack.Single(o => o is ISpell).Should().NotBeSameAs(trigger);
        Top(game.Alice).Should().Be(top, "nothing has resolved yet");

        await game.ResolveAsync();
        Top(game.Alice).Should().NotBe(top, "the scry looked at the top card and bottomed it");
        angel.Zone.Should().Be(ZoneType.Battlefield);
    }

    // 106.6, 109.2 — plan 7: a spell of no shared type, a noncreature spell that has the type, and mana spent on an ability.
    [Fact]
    public async Task ACreatureSpellOfAnotherType_Triggers_Nothing()
    {
        using var game = Game();
        var path = Path(game, game.Alice);
        var bears = game.Place(game.Alice, Bears, ZoneType.Hand);
        await Float(game, game.Alice, path, 'R');
        game.AddMana(game.Alice, "G");

        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();

        (await Triggers(game)).Should().BeEmpty();
    }

    [Fact]
    public async Task ANoncreatureSpellThatHasACreatureTypeOfTheCommander_Triggers_Nothing()
    {
        using var game = Game(mine: ["Krenko, Mob Boss"]);
        var path = Path(game, game.Alice);
        // A Kindred instant of the commander's creature type is no creature spell (CR 109.2, 205.3m).
        var tarfire = game.Place(game.Alice, "Tarfire", ZoneType.Hand);
        await Float(game, game.Alice, path, 'R');

        (await game.CastAsync(game.Alice, tarfire, game.Bob)).Should().BeTrue();

        (await Triggers(game)).Should().BeEmpty();
    }

    [Fact]
    public async Task ACreatureSpellOfTheCommandersType_PaidWithTheMana_Triggers_WhereAKindredSpellOfItDoesNot()
    {
        using var game = Game(mine: ["Krenko, Mob Boss"]);
        var path = Path(game, game.Alice);
        var guide = game.Place(game.Alice, "Goblin Guide", ZoneType.Hand);
        await Float(game, game.Alice, path, 'R');

        (await game.CastAsync(game.Alice, guide)).Should().BeTrue();

        (await Triggers(game)).Should().ContainSingle();
    }

    [Fact]
    public async Task ManaSpentOnAnAbility_TriggersNothing_AndNoLaterSpellBorrowsIt()
    {
        using var game = Game();
        var path = Path(game, game.Alice);
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");
        stone.ClearSummoningSickness();
        var vitality = game.Place(game.Alice, Vitality, ZoneType.Hand);
        await Float(game, game.Alice, path);
        var draw = stone.Abilities.OfType<ActivatedAbility>().Single();

        (await game.ActivateAsync(game.Alice, draw)).Should().BeTrue();
        (await Triggers(game)).Should().BeEmpty("the mana paid for an ability");
        await game.ResolveAsync();

        game.AddMana(game.Alice, "2W");
        (await game.CastAsync(game.Alice, vitality)).Should().BeTrue();
        (await Triggers(game)).Should().BeEmpty("Path's mana is gone: it paid for the ability");
    }

    // 702.73a — plan 8: the commander itself, a changeling spell and a changeling commander.
    [Fact]
    public async Task TheCommanderItself_PaidWithTheMana_Triggers()
    {
        using var game = Game();
        var path = Path(game, game.Alice);
        var commander = game.CommandersOf(game.Alice).Single();
        await Float(game, game.Alice, path);
        game.AddMana(game.Alice, "RRWW2");

        (await game.CastAsync(game.Alice, commander)).Should().BeTrue();

        (await Triggers(game)).Should().ContainSingle();
    }

    [Fact]
    public async Task ACreatureSpellWithChangeling_SharesATypeWithAnyCommander()
    {
        using var game = Game();
        var path = Path(game, game.Alice);
        var mirror = game.Place(game.Alice, "Mirror Entity", ZoneType.Hand);
        await Float(game, game.Alice, path);
        game.AddMana(game.Alice, "2");

        (await game.CastAsync(game.Alice, mirror)).Should().BeTrue();

        (await Triggers(game)).Should().ContainSingle();
    }

    [Fact]
    public async Task ACommanderWithChangeling_SharesATypeWithAnyCreatureSpell()
    {
        using var game = Game(mine: ["Mirror Entity"]);
        var path = Path(game, game.Alice);
        var bears = game.Place(game.Alice, Bears, ZoneType.Hand);
        await Float(game, game.Alice, path, 'W');
        game.AddMana(game.Alice, "1G");

        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();

        (await Triggers(game)).Should().ContainSingle("a changeling is every creature type in the command zone too");
    }

    // 702.124e — plan 9: either of two partners.
    [Theory]
    [InlineData(Cleric)]
    [InlineData("Merfolk Looter")]
    public async Task EitherPartnerWillDo_AndOneTriggerIsMade(string spell)
    {
        using var game = Game(mine: Partners);
        var path = Path(game, game.Alice);
        var creature = game.Place(game.Alice, spell, ZoneType.Hand);
        await Float(game, game.Alice, path, 'W');
        game.AddMana(game.Alice, "1U");

        (await game.CastAsync(game.Alice, creature)).Should().BeTrue();

        (await Triggers(game)).Should().ContainSingle();
    }

    // 106.6a — plan 10: two permanents' mana pay for one spell: a trigger for each, and a scry for each.
    [Fact]
    public async Task TwoPathsPayForOneSpell_TwoTriggersAndTwoScrys()
    {
        using var game = Game();
        var first = Path(game, game.Alice);
        var second = Path(game, game.Alice, "Rider Path Two");
        var vitality = game.Place(game.Alice, Vitality, ZoneType.Hand);
        await Float(game, game.Alice, first);
        await Float(game, game.Alice, second, 'R');
        game.AddMana(game.Alice, "1");
        var library = game.Alice.Zones.Library.GetCards().Select(c => c.Name).ToList();

        (await game.CastAsync(game.Alice, vitality)).Should().BeTrue();
        (await Triggers(game)).Should().HaveCount(2);

        await game.ResolveAsync();
        game.Alice.Zones.Library.GetCards().Select(c => c.Name).Take(3).Should().Equal(library.Skip(2).Take(3),
            "two scrys each bottomed the card they looked at");
    }

    // 732.1 — plan 11: a cast backed out of at the payment reverses the mana abilities it used: no trigger is left, and the
    // next cast, made again, makes one.
    [Fact]
    public async Task ACastThatIsReversed_MakesNoTrigger_AndTheNextCastMakesOne()
    {
        using var game = Game();
        var path = Path(game, game.Alice);
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        var vitality = game.Place(game.Alice, Vitality, ZoneType.Hand);
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);

        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, vitality));

        (await Triggers(game)).Should().BeEmpty();
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        path.IsTapped.Should().BeFalse("its mana ability was reversed");
        vitality.Zone.Should().Be(ZoneType.Hand);

        (await game.CastAsync(game.Alice, vitality)).Should().BeTrue();
        (await Triggers(game)).Should().ContainSingle();
    }

    // 603.7, 113.7a — plan 12: the source leaves with its mana in the pool.
    [Fact]
    public async Task ThePermanentLeavesWithItsManaInThePool_AndTheTriggerStillHappens()
    {
        using var game = Game();
        var path = Path(game, game.Alice);
        var vitality = game.Place(game.Alice, Vitality, ZoneType.Hand);
        await Float(game, game.Alice, path);
        ScenarioKit.Leave(game, path);
        game.AddMana(game.Alice, "2");
        var top = Top(game.Alice);

        (await game.CastAsync(game.Alice, vitality)).Should().BeTrue();
        (await Triggers(game)).Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Alice);

        await game.ResolveAsync();
        Top(game.Alice).Should().NotBe(top);
    }

    // 603.7 — plan 13: the spell is countered with the trigger on the stack: the scry still happens.
    [Fact]
    public async Task TheSpellIsCountered_TheScryStillHappens()
    {
        using var game = Game();
        var path = Path(game, game.Alice);
        var vitality = game.Place(game.Alice, Vitality, ZoneType.Hand);
        await Float(game, game.Alice, path);
        game.AddMana(game.Alice, "2");
        (await game.CastAsync(game.Alice, vitality)).Should().BeTrue();
        var top = Top(game.Alice);

        var spell = Stack(game).OfType<ISpell>().Single();
        using (game.Game.EnterScope())
            game.Services.Stack.Remove(spell);
        await game.ResolveAsync();

        Top(game.Alice).Should().NotBe(top);
    }

    // 109.5 — plan 14: another player's permanent, spent by its new controller: they compare with their own commander.
    [Fact]
    public async Task AnOpponentsPermanent_IsReadForTheOneWhoSpendsItsMana()
    {
        using var game = Game(theirs: Partners);
        var path = Path(game, game.Alice);
        ScenarioKit.Steal(game, game.Alice, game.Bob, "Mind Stone");
        game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(path, game.Bob));
        game.SetTurn(game.Bob);
        var cleric = game.Place(game.Bob, Cleric, ZoneType.Hand);
        var angel = game.Place(game.Bob, Vitality, ZoneType.Hand);
        path.ClearSummoningSickness();
        await Float(game, game.Bob, path, 'W');
        var topBob = Top(game.Bob);
        var topAlice = Top(game.Alice);
        game.AddMana(game.Bob, "1");

        (await game.CastAsync(game.Bob, cleric)).Should().BeTrue();
        (await Triggers(game)).Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Bob);
        await game.ResolveAsync();

        Top(game.Bob).Should().NotBe(topBob, "Bob's commanders are Human Cleric and Merfolk Wizard");
        Top(game.Alice).Should().Be(topAlice);
        angel.Zone.Should().Be(ZoneType.Hand);
    }

    // 903.3 — "your commander" is the caster's: a type only an opponent's commander has is no match.
    [Fact]
    public async Task ATypeOnlyAnOpponentsCommanderHas_Triggers_Nothing()
    {
        using var game = Game(theirs: Partners);
        var path = Path(game, game.Alice);
        var cleric = game.Place(game.Alice, Cleric, ZoneType.Hand);
        await Float(game, game.Alice, path);
        game.AddMana(game.Alice, "1");

        (await game.CastAsync(game.Alice, cleric)).Should().BeTrue();

        (await Triggers(game)).Should().BeEmpty();
    }

    // 800.4a — plan 15: a seat that concedes while the trigger waits does not stop the game, at three seats.
    [Fact]
    public async Task ASeatThatConcedes_WhileTheTriggerWaits_DoesNotStopTheGame()
    {
        using var game = Game(third: ["Isamaru, Hound of Konda"]);
        var path = Path(game, game.Alice);
        var vitality = game.Place(game.Alice, Vitality, ZoneType.Hand);
        await Float(game, game.Alice, path);
        game.AddMana(game.Alice, "2");
        (await game.CastAsync(game.Alice, vitality)).Should().BeTrue();

        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue();
        game.Bob.HasLost.Should().BeFalse();
        game.Carol.HasLost.Should().BeFalse();
        game.Services.Stack.IsEmpty.Should().BeTrue("the departing player's spell and trigger leave with them (CR 800.4a)");
    }

    // CR 106.6, #4384 — plan 16: auto-payment for a spell the rider triggers for spends the mana that has it.
    [Fact]
    public async Task AutoPayment_PrefersTheManaThatHasTheRider_ForASpellItTriggersFor()
    {
        using var game = Game();
        var path = Path(game, game.Alice);
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        var vitality = game.Place(game.Alice, Vitality, ZoneType.Hand);

        (await game.CastAsync(game.Alice, vitality)).Should().BeTrue();

        path.IsTapped.Should().BeTrue("the payment used the rider's mana");
        (await Triggers(game)).Should().ContainSingle();
    }
}
