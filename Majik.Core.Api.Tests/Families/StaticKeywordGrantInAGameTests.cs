using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class StaticKeywordGrantInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ReleasedCardsPassStrictAdmission(int seats)
    {
        const string cohort = "Majik.Core.Api.Tests/Definitions/released-cards/live-keyword-grants.txt";
        var names = Ratchet.Rows(Ratchet.Working.Read(cohort)).Select(row => row[0]).ToArray();
        Assert.NotEmpty(names);
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: names), playersGame: true);
        Assert.Equal(seats, game.Players.Count);
        Assert.Equal(names.Length, game.Alice.Zones.Library.CardsView.Count);
        Assert.All(game.Alice.Zones.Library.CardsView, card =>
            Assert.True(CardImplementation.IsPlayable(card, out var why), why));
    }

    // Blade of Selves (2015-11-04): a copy does not inherit Equipment or its grant. With one opponent no copies are made.
    // CR 702.116b: two copies of the granted ability trigger separately.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachBladeOfSelvesGivesItsOwnMyriadTrigger(int seats)
    {
        const string name = "Blade of Selves";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        // Play the printed equip ability even when the generator cannot yet read the static line.
        var definition = DefinitionGenerator.Generate(row).Card?.Definition
            ?? CardDefinition.Artifact(name, "{2}").WithSubtypes(CardSubtype.Equipment)
                .WithAbility(new EquipDef("{4}")).Build();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            definitions: new Dictionary<string, CardDefinition> { [name] = definition });
        var attacker = (Creature)game.Place(game.Alice, "Siege Mastodon");
        game.SetTurn(game.Alice);
        attacker.ClearSummoningSickness();

        for (var i = 0; i < 2; i++)
        {
            var blade = (Permanent)game.Place(game.Alice, name);
            game.AddMana(game.Alice, "4");
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(blade.Abilities.OfType<EquipActivatedAbility>()), attacker));
            await game.ResolveAsync();
        }

        var script = game.Script(game.Alice);
        var triggers = 0;
        var forecast = AttackRewardPolicy.WatchDeclaration(game.Alice)?.ForAttack(attacker, game.Bob);
        script.QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        for (var i = 0; i < 2 * (seats - 2); i++) script.QueueYesNo(true);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            triggers = game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(a => a.KeywordName == Myriad.Keyword);
            return PriorityAction.Pass;
        });

        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, triggers);
        Assert.Equal(seats == 4 ? 12 : 0, forecast?.InstructionValue ?? 0);
        Assert.Equal(life[game.Bob] - 3, game.Bob.LifeTotal);
        foreach (var opponent in game.Players.Skip(2)) Assert.Equal(life[opponent] - 6, opponent.LifeTotal);
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.GetCards(), card => card is Permanent { IsToken: true });
    }

    // Adventures in the Forgotten Realms release notes: when a permanent has two wards, each asks for its own payment.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AnAnkhegKeepsItsOwnWardAlongsideTheOtherAnkhegsWard(int seats, bool payBoth)
    {
        using var game = GrantTable(seats, "Giant Ankheg");
        var target = (Creature)game.Place(game.Bob, "Giant Ankheg");
        var giver = game.Place(game.Bob, "Giant Ankheg");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, payBoth ? "4R" : "2R");
        game.Script(game.Alice).QueueYesNo(true);
        if (payBoth) game.Script(game.Alice).QueueYesNo(true);
        var counters = game.Record<SpellCounteredEvent>();

        Assert.True(await game.CastAsync(game.Alice, shock, target));
        await game.ResolveAsync();

        Assert.Equal(payBoth ? 2 : 0, target.Damage);
        Assert.Equal(payBoth ? 0 : 1, counters.Count);
        Assert.Equal(2, target.Abilities.OfType<KeywordAbility>().Count(ability => ability.Keyword == "Ward" && ability.Arg == 2));
        using var scope = game.Game.EnterScope();
        game.Leave(giver, ZoneType.Graveyard);
        Assert.Single(target.Abilities.OfType<KeywordAbility>(), ability => ability.Keyword == "Ward");
    }

    // CR 611.3a, 702.21a. A group change applies immediately, but ward triggers only at targeting.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFirstCounterGrantsWardWithoutCounteringASpellAlreadyAimed(int seats)
    {
        using var game = GrantTable(seats, "Cathedral Acolyte");
        var acolyte = (Permanent)game.Place(game.Bob, "Cathedral Acolyte");
        var host = (Creature)game.Place(game.Bob, "Siege Mastodon");
        game.SetTurn(game.Alice);
        var counters = game.Record<SpellCounteredEvent>();

        foreach (var putCounter in new[] { true, false })
        {
            var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
            game.AddMana(game.Alice, "R");
            Assert.True(await game.CastAsync(game.Alice, shock, host));
            if (putCounter)
            {
                using var scope = game.Game.EnterScope();
                host.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 1);
            }
            await game.ResolveAsync();
            Assert.Equal(2, host.Damage);
        }
        Assert.Single(counters);
        Assert.Single(host.EffectiveAbilities.OfType<KeywordAbility>(), ability => ability.Keyword == "Ward" && ability.Arg == 1);
        Assert.DoesNotContain(acolyte.EffectiveAbilities.OfType<KeywordAbility>(), ability => ability.Keyword == "Ward");
    }

    // Absolute Grace (2004-10-04): every player’s creatures get the protection (CR 702.16b–e, 608.2b, 704.5m).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AbsoluteGraceMakesAnExistingBlackAuraFallOffAndPreventsNewBlackTargets(int seats)
    {
        using var game = GrantTable(seats, "Absolute Grace");
        var target = (Creature)game.Place(game.Bob, "Siege Mastodon");
        var aura = game.Place(game.Alice, "Dead Weight", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");
        Assert.True(await game.CastAsync(game.Alice, aura, target));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, aura.Zone);

        var grace = game.Place(game.Alice, "Absolute Grace");
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        var black = game.Place(game.Alice, "Disfigure", ZoneType.Hand);
        game.AddMana(game.Alice, "B");
        Assert.False(Targetability.CanTarget(target, game.Alice, black));

        var blocked = (Creature)game.Place(game.Alice, "Walking Corpse");
        var unblocked = (Creature)game.Place(game.Alice, "Walking Corpse");
        var combat = await KeywordLines.Fight(game, game.Alice, game.Bob, [blocked, unblocked], (target, blocked));
        Assert.True(combat.Blocked(target, blocked));
        Assert.Equal(0, combat.DealtBy(blocked, target));
        Assert.Equal(2, combat.DealtBy(unblocked, game.Bob));

        using var scope = game.Game.EnterScope();
        game.Leave(grace, ZoneType.Graveyard);
        Assert.True(Targetability.CanTarget(target, game.Alice, black));
        var pending = game.Place(game.Alice, "Dead Weight", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");
        Assert.True(await game.CastAsync(game.Alice, pending, target));
        game.Place(game.Alice, "Absolute Grace");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, pending.Zone);
        Assert.Empty(target.Attachments);
    }

    // Rattleblaze Scarecrow (2013-06-07): persist sees the grant immediately before simultaneous deaths (CR 603.10a, 702.79a).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScarecrowPersistsWhenTheCreatureEnablingItsPersistDiesWithIt(int seats)
    {
        const string name = "Rattleblaze Scarecrow";
        using var game = GrantTable(seats, name);
        var scarecrow = (Creature)game.Place(game.Alice, name);
        var enabler = game.Place(game.Alice, "Walking Corpse");
        var token = Assert.Single(TokenFactory.CreateCopies(scarecrow, game.Alice));
        Assert.Contains(token.EffectiveAbilities.OfType<TriggeredAbility>(), ability => ability.KeywordName == "Persist");
        game.SetTurn(game.Bob);
        for (var sweep = 0; sweep < 2; sweep++)
        {
            var verdict = game.Place(game.Bob, "Day of Judgment", ZoneType.Hand);
            game.AddMana(game.Bob, "2WW");
            Assert.True(await game.CastAsync(game.Bob, verdict));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, enabler.Zone);
            Assert.DoesNotContain(token, game.Alice.Zones.Battlefield.CardsView);
            Assert.Equal(sweep == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, scarecrow.Zone);
            if (sweep == 0)
            {
                Assert.Equal(1, scarecrow.Counters.Count(Majik.Core.Counters.CounterType.MinusOneMinusOne));
                enabler = game.Place(game.Alice, "Walking Corpse");
            }
        }
    }

    // Bloomburrow release notes, CR 702.108b. Bria grants another prowess; each instance triggers independently.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BriaGivesAnAdditionalProwessToACreatureThatAlreadyHasIt(int seats)
    {
        using var game = GrantTable(seats, "Bria, Riptide Rogue");
        var adept = (Creature)game.Place(game.Alice, "Monastery Swiftspear");
        var opponent = (Creature)game.Place(game.Bob, "Siege Mastodon");
        var bria = (Creature)game.Place(game.Alice, "Bria, Riptide Rogue");
        var opt = game.Place(game.Alice, "Opt", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        game.Script(game.Alice).QueueTargets([adept]);

        Assert.True(await game.CastAsync(game.Alice, opt));
        await game.ResolveAsync();

        Assert.Equal(3, adept.GetEffectivePower());
        Assert.Equal(4, adept.GetEffectiveToughness());
        Assert.Equal(4, bria.GetEffectivePower());
        Assert.Equal(3, opponent.GetEffectivePower());
        Assert.False(BlockLegality.CanBlock(opponent, adept, out _));
    }

    // CR 702.25a–b. Both Slivers give the opposing attacker flanking. A blocker with flanking is exempt.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SidewinderSliversGrantBothFlankingInstancesAcrossTheTable(int seats, bool flankingBlocker)
    {
        using var game = GrantTable(seats, "Sidewinder Sliver");
        game.Place(game.Bob, "Sidewinder Sliver");
        game.Place(game.Bob, "Sidewinder Sliver");
        var attacker = (Creature)game.Place(game.Alice, "Metallic Sliver");
        var blocker = (Creature)game.Place(game.Bob, flankingBlocker ? "Knight of the Holy Nimbus" : "Grizzly Bears");
        await KeywordLines.Fight(game, game.Alice, game.Bob, [attacker], (blocker, attacker));
        Assert.Equal(flankingBlocker ? ZoneType.Graveyard : ZoneType.Battlefield, attacker.Zone);
        Assert.Equal(flankingBlocker ? ZoneType.Battlefield : ZoneType.Graveyard, blocker.Zone);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    // CR 702.21a, 113.7a. Re-equipping transfers the grant. A pending ward is independent of its source.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LavaspurBootsTransferTheirBonusAndWardAndAnExistingWardStillResolves(int seats)
    {
        using var game = GrantTable(seats, "Lavaspur Boots");
        game.SetTurn(game.Bob);
        var first = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var second = (Creature)game.Place(game.Bob, "Siege Mastodon");
        var boots = (Permanent)game.Place(game.Bob, "Lavaspur Boots");
        var equip = Assert.Single(boots.Abilities.OfType<EquipActivatedAbility>());
        game.AddMana(game.Bob, "2");
        Assert.True(await game.ActivateAsync(game.Bob, equip, first));
        await game.ResolveAsync();
        Assert.Equal(3, first.GetEffectivePower());
        Assert.Equal(2, first.GetEffectiveToughness());
        Assert.True(CombatAbilities.HasHaste(first));

        Assert.True(await game.ActivateAsync(game.Bob, equip, second));
        await game.ResolveAsync();
        Assert.Equal(2, first.GetEffectivePower());
        Assert.False(CombatAbilities.HasHaste(first));
        Assert.DoesNotContain(first.EffectiveAbilities.OfType<KeywordAbility>(), ability => ability.Keyword == "Ward");
        Assert.Equal(4, second.GetEffectivePower());
        Assert.True(CombatAbilities.HasHaste(second));

        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        var counters = game.Record<SpellCounteredEvent>();
        Assert.True(await game.CastAsync(game.Alice, shock, second));
        using var scope = game.Game.EnterScope();
        game.Leave(boots, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Single(counters);
        Assert.Equal(0, second.Damage);
        Assert.Equal(3, second.GetEffectivePower());
        Assert.False(CombatAbilities.HasHaste(second));
    }

    // Etched Champion (2011-01-01): protection is applied for each of the five colors (CR 702.16h).
    // CR 509.1h: losing metalcraft keeps an existing block.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EtchedChampionHasFiveProtectionsOnlyWhileMetalcraftHolds(int seats)
    {
        using var game = GrantTable(seats, "Etched Champion");
        var champion = (Creature)game.Place(game.Alice, "Etched Champion");
        var sword = game.Place(game.Alice, "Bonesplitter");
        var colorless = (Permanent)game.Place(game.Bob, "Alloy Myr");
        var green = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var multicolored = game.Place(game.Bob, "Terminate", ZoneType.Hand);
        Assert.True(BlockLegality.CanBlock(green, champion, out _));

        var third = game.Place(game.Alice, "Bonesplitter");
        Assert.Equal(5, Protection.IndividualQualities(champion).Count());
        Assert.True(BlockLegality.CanBlock(colorless, champion, out _));
        Assert.False(BlockLegality.CanBlock(green, champion, out _));
        Assert.False(Targetability.CanTarget(champion, game.Bob, multicolored));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Leave(third, ZoneType.Graveyard);
            Assert.True(Targetability.CanTarget(champion, game.Bob, multicolored));
            return PriorityAction.Pass;
        });
        var fight = await KeywordLines.Fight(game, game.Bob, game.Alice, [green], (champion, green));
        Assert.True(fight.Blocked(champion, green));
        Assert.Equal(2, fight.DealtBy(green, champion));
        Assert.Equal(ZoneType.Graveyard, champion.Zone);
        Assert.Equal(ZoneType.Battlefield, sword.Zone);
    }

    // Dominaria United release notes (2022-08-26): the enchanted creature's controller draws, even after control changes.
    // CR 113.2c, 603.3a, 611.3a. The bonus and ward apply only to a legendary host.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CombatResearchGrantsTheDrawToItsHostAndWardsOnlyALegend(int seats, bool legendary)
    {
        using var game = GrantTable(seats, "Combat Research");
        var host = (Creature)game.Place(game.Alice, legendary ? "Isamaru, Hound of Konda" : "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Combat Research", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, aura, host), string.Join(", ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
        using var scope = game.Game.EnterScope();
        host.ChangeController(game.Bob);
        Assert.Equal(legendary ? 3 : 2, host.GetEffectivePower());
        Assert.Equal(legendary ? 3 : 2, host.GetEffectiveToughness());

        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        var counters = game.Record<SpellCounteredEvent>();
        Assert.True(await game.CastAsync(game.Alice, shock, host));
        await game.ResolveAsync();
        Assert.Equal(legendary ? 1 : 0, counters.Count);
        if (!legendary) Assert.Equal(ZoneType.Graveyard, host.Zone);
        else
        {
            var alice = game.Alice.Zones.Hand.Count;
            var bob = game.Bob.Zones.Hand.Count;
            host.ClearSummoningSickness();
            game.Script(game.Bob).QueueAttackers(new CombatPlan([new(host, game.Alice)]));
            await game.RunTurnAsync(game.Bob);
            Assert.Equal(alice, game.Alice.Zones.Hand.Count);
            Assert.Equal(bob + 2, game.Bob.Zones.Hand.Count);
        }
    }

    [Fact]
    public async Task OneHundredCreaturesUnderOneWardGiver()
    {
        var ordinary = await TableRound(withWard: false);
        var warded = await TableRound(withWard: true);
        output.WriteLine($"100 creatures without/with ward, priority {ordinary.Priority:N0}/{warded.Priority:N0} bytes, turn with attack {ordinary.Attack:N0}/{warded.Attack:N0} bytes.");

        static async Task<(long Priority, long Attack)> TableRound(bool withWard)
        {
            using var game = GrantTable(4, "Giant Ankheg");
            var creatures = Enumerable.Range(0, 100).Select(_ => (Creature)game.Place(game.Alice, "Grizzly Bears")).ToArray();
            if (withWard) game.Place(game.Alice, "Giant Ankheg");
            game.SetTurn(game.Alice);
            var priority = await AllocationMeasurement.ObserveProcessBytesAsync(game.ResolveAsync);
            Assert.Equal(withWard ? 100 : 0, creatures.Count(creature =>
                creature.Abilities.OfType<TriggeredAbility>().Any(ability => ability.KeywordName == "Ward")));

            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(creatures[0], game.Bob)]));
            var attack = await AllocationMeasurement.ObserveProcessBytesAsync(() => game.RunTurnAsync(game.Alice));
            Assert.Equal(18, game.Bob.LifeTotal);
            return (priority, attack);
        }
    }

    private static TestGame GrantTable(int seats, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var definition = DefinitionGenerator.GenerateReplacing(row);
        Assert.True(definition.Card is not null, string.Join(Environment.NewLine, definition.Refusals));
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            definitions: new Dictionary<string, CardDefinition> { [name] = definition.Card!.Definition });
    }
}
