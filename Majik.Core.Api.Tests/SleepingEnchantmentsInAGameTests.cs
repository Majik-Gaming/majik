using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>The enchantments that sleep until something happens and are then creatures (CR 205.1a, 603, 613).</summary>
[WholeCards.OwnCardRows("What wakes each enchantment, when the change happens, and what it does and doesn't keep.")]
public sealed class SleepingEnchantmentsInAGameTests
{
    private const StringComparison Any = StringComparison.OrdinalIgnoreCase;

    private static TestGame Table(int seats, int? aliceLife = null, int? bobLife = null)
    {
        string[] deck = [.. Enumerable.Repeat("Wastes", 12)];
        var other = new TestSeat(Deck: deck);
        return new TestGame(new TestSeat(aliceLife, deck), new TestSeat(bobLife, deck), seats >= 3 ? other : null,
            dave: seats >= 4 ? other : null);
    }

    private static Card Hold(TestGame game, Player player, string name) => game.Place(player, name, ZoneType.Hand);

    private static Permanent Sleeper(TestGame game, string name, Player? owner = null) =>
        (Permanent)game.Place(owner ?? game.Alice, name);

    private static async Task<Card> Cast(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var spell = Hold(game, caster, name);
        if (mana.Length > 0) game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, spell, targets), name);
        return spell;
    }

    private static async Task Stacked(TestGame game) =>
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(
            game.Alice, game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context()));

    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
    }

    private static void IsCreature(Permanent card, int power, int toughness, params CardSubtype[] types)
    {
        Assert.Equal([CardType.Creature], CurrentCharacteristics.Types(card));
        Assert.Equal(types.Order(), CurrentCharacteristics.Subtypes(card).Order());
        Assert.Equal((power, toughness), (card.GetEffectivePower(), card.GetEffectiveToughness()));
        // What the client is sent.
        var shown = StateSnapshotter.SnapshotCard(card);
        Assert.Equal(["Creature"], shown.Types);
        Assert.Equal((power, toughness), (shown.Power, shown.Toughness));
    }

    private static void IsAsleep(Permanent card)
    {
        Assert.Equal([CardType.Enchantment], CurrentCharacteristics.Types(card));
        Assert.Empty(CurrentCharacteristics.Subtypes(card));
    }

    public static TheoryData<string, string, string, int, int, CardSubtype[], string, int> Casts()
    {
        var rows = new TheoryData<string, string, string, int, int, CardSubtype[], string, int>();
        foreach (var seats in new[] { 2, 4 })
        {
            rows.Add("Hidden Ancients", "Glorious Anthem", "1WW", 5, 5, [CardSubtype.Treefolk], "", seats);
            rows.Add("Hidden Gibbons", "Fog", "G", 4, 4, [CardSubtype.Ape], "", seats);
            rows.Add("Hidden Guerrillas", "Ornithopter", "", 5, 3, [CardSubtype.Soldier], "Trample", seats);
            rows.Add("Hidden Spider", "Storm Crow", "1U", 3, 5, [CardSubtype.Spider], "Reach", seats);
            rows.Add("Opal Acrolith", "Grizzly Bears", "1G", 2, 4, [CardSubtype.Soldier], "", seats);
            rows.Add("Opal Archangel", "Grizzly Bears", "1G", 5, 5, [CardSubtype.Angel], "Flying,Vigilance", seats);
            rows.Add("Opal Caryatid", "Grizzly Bears", "1G", 2, 2, [CardSubtype.Soldier], "", seats);
            rows.Add("Opal Champion", "Grizzly Bears", "1G", 3, 3, [CardSubtype.Knight], "First strike", seats);
            rows.Add("Opal Gargoyle", "Grizzly Bears", "1G", 2, 2, [CardSubtype.Gargoyle], "Flying", seats);
            rows.Add("Opal Guardian", "Grizzly Bears", "1G", 3, 4, [CardSubtype.Gargoyle], "Flying", seats);
            rows.Add("Opal Titan", "Grizzly Bears", "1G", 4, 4, [CardSubtype.Giant], "", seats);
            rows.Add("Veil of Birds", "Fog", "G", 1, 1, [CardSubtype.Bird], "Flying", seats);
            rows.Add("Veiled Apparition", "Fog", "G", 3, 3, [CardSubtype.Illusion], "Flying", seats);
            rows.Add("Veiled Sentry", "Grizzly Bears", "1G", 2, 2, [CardSubtype.Illusion], "", seats);
            rows.Add("Veiled Serpent", "Fog", "G", 4, 4, [CardSubtype.Serpent], "", seats);
        }
        return rows;
    }

    // CR 603.2, 603.3: the trigger is above the spell, so the creature is there before the spell resolves.
    [Theory]
    [MemberData(nameof(Casts))]
    public async Task AnOpponentsSpellWakesItBeforeThatSpellResolves(string name, string spell, string mana,
        int power, int toughness, CardSubtype[] types, string keywords, int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, name);
        game.SetTurn(game.Alice);
        // The controller's own spell wakes nothing.
        if (spell == "Fog")
        {
            await Cast(game, game.Alice, spell, mana);
            await game.ResolveAsync();
            IsAsleep(card);
        }
        game.SetTurn(game.Bob);
        var cast = await Cast(game, game.Bob, spell, mana);
        await Stacked(game);
        await ResolveTop(game);

        Assert.Equal(ZoneType.Stack, cast.Zone);
        IsCreature(card, power, toughness, types);
        Assert.Equal(name, card.Name);
        foreach (var keyword in keywords.Split(',', StringSplitOptions.RemoveEmptyEntries))
            Assert.True(CombatAbilities.HasKeyword(card, keyword), keyword);
        await game.ResolveAsync();
        IsCreature(card, power, toughness, types);
    }

    [Theory]
    [InlineData("Hidden Ancients", "Fog", "G")]
    [InlineData("Hidden Gibbons", "Grizzly Bears", "1G")]
    [InlineData("Hidden Guerrillas", "Grizzly Bears", "1G")]
    [InlineData("Hidden Spider", "Grizzly Bears", "1G")]
    [InlineData("Opal Caryatid", "Fog", "G")]
    public async Task AnotherKindOfSpellLeavesItAsleep(string name, string spell, string mana)
    {
        using var game = Table(2);
        var card = Sleeper(game, name);
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, spell, mana);
        await game.ResolveAsync();
        IsAsleep(card);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GuardianHasProtectionFromRedOnceAwake(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Opal Guardian");
        Assert.False(Protection.HasProtectionFromColor(card, ManaColor.Red));
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        Assert.True(Protection.HasProtectionFromColor(card, ManaColor.Red));
        Assert.False(Protection.HasProtectionFromColor(card, ManaColor.Green));
    }

    // CR 608.2h: the spell's colors as it last was on the stack, so a countered spell still gives them.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task TitanHasProtectionFromThatSpellsColors(int seats, bool countered)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Opal Titan");
        game.SetTurn(game.Bob);
        var bears = await Cast(game, game.Bob, "Watchwolf", "GW");
        var spell = game.Services.Stack.Top!;
        await Stacked(game);
        if (countered)
        {
            await Cast(game, game.Alice, "Counterspell", "UU", spell);
            await ResolveTop(game);
            Assert.Equal(ZoneType.Graveyard, bears.Zone);
        }
        await game.ResolveAsync();

        IsCreature(card, 4, 4, CardSubtype.Giant);
        Assert.True(Protection.HasProtectionFromColor(card, ManaColor.Green));
        Assert.True(Protection.HasProtectionFromColor(card, ManaColor.White));
        Assert.False(Protection.HasProtectionFromColor(card, ManaColor.Red));
    }

    [Fact]
    public async Task TitanWokenByAColorlessSpellHasNoProtection()
    {
        using var game = Table(2);
        var card = Sleeper(game, "Opal Titan");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Ornithopter", "");
        await game.ResolveAsync();
        IsCreature(card, 4, 4, CardSubtype.Giant);
        foreach (var color in Enum.GetValues<ManaColor>()) Assert.False(Protection.HasProtectionFromColor(card, color));
    }

    // CR 603.4: the second ability finds no enchantment and does nothing.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondTriggerDoesNothing(int seats)
    {
        using var game = Table(seats);
        var sentry = Sleeper(game, "Veiled Sentry");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Grizzly Bears", "1G");
        await Stacked(game);
        await Cast(game, game.Bob, "Fog", "G");
        await Stacked(game);
        await ResolveTop(game);
        IsCreature(sentry, 1, 1, CardSubtype.Illusion);
        await game.ResolveAsync();
        IsCreature(sentry, 1, 1, CardSubtype.Illusion);
    }

    // CR 202.3e, 608.2h: X counts on the stack, and the value is kept once the spell is gone.
    [Theory]
    [InlineData(3, false, 4)]
    [InlineData(3, true, 4)]
    public async Task SentryTakesTheSpellsManaValueWithX(int x, bool countered, int size)
    {
        using var game = Table(2);
        var sentry = Sleeper(game, "Veiled Sentry");
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueX(x);
        var blaze = await Cast(game, game.Bob, "Blaze", "RRRR", game.Alice);
        var spell = game.Services.Stack.Top!;
        await Stacked(game);
        if (countered)
        {
            await Cast(game, game.Alice, "Counterspell", "UU", spell);
            await ResolveTop(game);
            Assert.Equal(ZoneType.Graveyard, blaze.Zone);
        }
        await game.ResolveAsync();
        IsCreature(sentry, size, size, CardSubtype.Illusion);
    }

    // CR 608.2b: it is no enchantment when Disenchant resolves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EnchantmentRemovalAimedAtItFindsNoTarget(int seats)
    {
        using var game = Table(seats);
        var birds = Sleeper(game, "Veil of Birds");
        var aura = (Permanent)game.Place(game.Bob, "Feedback");
        aura.AttachTo(birds);
        game.SetTurn(game.Bob);
        var disenchant = await Cast(game, game.Bob, "Disenchant", "1W", birds);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, birds.Zone);
        Assert.Equal(ZoneType.Graveyard, disenchant.Zone);
        IsCreature(birds, 1, 1, CardSubtype.Bird);
        // CR 704.5m: an Aura that enchants only an enchantment falls off.
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    // CR 302.6: it can attack only if it has been controlled since the turn began, whatever it was then.
    [Fact]
    public async Task ItAttacksOnlyIfItWasThereWhenTheTurnBegan()
    {
        using var game = Table(2);
        var old = Sleeper(game, "Veil of Birds");
        game.SetTurn(game.Alice);
        var fresh = (Permanent)await game.EnterAsync(game.Alice, "Hidden Gibbons");
        await Cast(game, game.Bob, "Fog", "G");
        await game.ResolveAsync();

        var eligible = CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects);
        Assert.Contains(old, eligible);
        Assert.DoesNotContain(fresh, eligible);
        Assert.True(Majik.Core.Abilities.SummoningSicknessTapGate.CanTapForAbility(old));
        Assert.False(Majik.Core.Abilities.SummoningSicknessTapGate.CanTapForAbility(fresh));
    }

    // CR 400.7: a card that left and came back is the printed enchantment.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LeavingAndReturningPutsItBackToSleep(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Opal Caryatid");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        await Cast(game, game.Alice, "Cloudshift", "W", card);
        await game.ResolveAsync();
        IsAsleep(card);
    }

    // CR 611.2a: no duration, so it stays a creature through cleanup and a change of control.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItStaysACreatureThroughCleanupControlChangeAndPhasing(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Opal Caryatid");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        await Cast(game, game.Bob, "Act of Treason", "2R", card);
        await game.ResolveAsync();
        Assert.Same(game.Bob, card.Controller);
        IsCreature(card, 2, 2, CardSubtype.Soldier);
        // CR 514.2. Play through cleanup. Act of Treason expires, the change of form stays.
        await game.RunTurnAsync(game.Bob, 2).WaitAsync(HangGuard.Bound);
        Assert.Same(game.Alice, card.Controller);
        IsCreature(card, 2, 2, CardSubtype.Soldier);
        // CR 702.26d: phasing is no zone change.
        using (game.Game.EnterScope())
        {
            Majik.Core.Game.PhaseGroups.Apply([(Permanent)card], []);
            Majik.Core.Game.PhaseGroups.Apply([], [(Permanent)card]);
        }
        IsCreature(card, 2, 2, CardSubtype.Soldier);
    }

    // CR 707.2: a copy has the printed values, not what the ability made of the original.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheCreatureIsThePrintedEnchantment(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Opal Caryatid");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueFromPile(card);
        var clone = (Permanent)await Cast(game, game.Alice, "Clone", "3U");
        await game.ResolveAsync();

        Assert.Equal("Opal Caryatid", game.Services.Effects.Compute(clone).Name);
        IsAsleep(clone);
        IsCreature(card, 2, 2, CardSubtype.Soldier);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AcrolithGoesBackToSleepAndWakesAgain(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Opal Acrolith");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        var back = card.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Single();
        Assert.True(await game.ActivateAsync(game.Alice, back));
        await game.ResolveAsync();
        IsAsleep(card);
        await Cast(game, game.Bob, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        IsCreature(card, 2, 4, CardSubtype.Soldier);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ApparitionIsSacrificedUnlessItsControllerPays(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Veiled Apparition");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Island");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Fog", "G");
        await game.ResolveAsync();

        game.SetTurn(game.Alice, StepStateType.Untap, 2);
        game.Script(game.Alice).QueueYesNo(true);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        game.SetTurn(game.Alice, StepStateType.Untap, 3);
        game.Script(game.Alice).QueueYesNo(false);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SerpentAttacksOnlyAPlayerWithAnIsland(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Veiled Serpent");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Fog", "G");
        await game.ResolveAsync();
        game.SetTurn(game.Alice, turn: 2);
        Assert.DoesNotContain(card, CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects));
        game.Place(game.Bob, "Island");
        Assert.Contains(card, CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects));
    }

    // The bot searches in a copy of the game: what the sleeper woke into, and what it was given, go with it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopiedGameKeepsTheCreatureAndItsGivenAbilities(int seats)
    {
        using var game = Table(seats);
        var serpent = Sleeper(game, "Veiled Serpent");
        var guardian = Sleeper(game, "Opal Guardian");
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Grizzly Bears", "1G");
        await game.ResolveAsync();

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.Game.EnterScope())
        {
            var copy = (Permanent)fork.State.CardMap[serpent.InstanceId];
            IsCreature(copy, 4, 4, CardSubtype.Serpent);
            var you = fork.State.PlayerFor(game.Alice);
            var players = game.Players.Select(player => fork.State.PlayerFor(player)).ToArray();
            copy.ClearSummoningSickness();
            Assert.DoesNotContain(copy, CombatDeclarationRules.EligibleAttackers(you, players, fork.Game.Services.Effects));
            var guard = (Permanent)fork.State.CardMap[guardian.InstanceId];
            IsCreature(guard, 3, 4, CardSubtype.Gargoyle);
            Assert.True(Protection.HasProtectionFromColor(guard, ManaColor.Red));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SerpentCyclesFromTheHand(int seats)
    {
        using var game = Table(seats);
        var card = Hold(game, game.Alice, "Veiled Serpent");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");
        var cycle = card.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Single();
        Assert.True(await game.ActivateAsync(game.Alice, cycle));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal("Wastes", Assert.Single(game.Alice.Zones.Hand.CardsView).Name);
    }

    private static async Task Land(TestGame game, Player player, string name)
    {
        game.SetTurn(player);
        game.Services.LandDrops.SetMaxLandDropsThisTurn(player, 9);
        var land = Hold(game, player, name);
        Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(land)), name);
        await game.ResolveAsync();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HerdWakesOnAnOpponentsNonbasicLandPlay(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Hidden Herd");
        await Land(game, game.Alice, "City of Traitors");
        await Land(game, game.Bob, "Forest");
        await game.EnterAsync(game.Bob, "Ghost Quarter");
        await game.ResolveAsync();
        IsAsleep(card);
        await Land(game, game.Bob, "City of Traitors");
        IsCreature(card, 3, 3, CardSubtype.Beast);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StagGoesBackAndForthWithLandPlays(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Hidden Stag");
        await Land(game, game.Alice, "Forest");
        IsAsleep(card);
        await Land(game, game.Bob, "Forest");
        IsCreature(card, 3, 2, CardSubtype.Elk, CardSubtype.Beast);
        await Land(game, game.Alice, "Forest");
        IsAsleep(card);
        await Land(game, game.Bob, "Forest");
        IsCreature(card, 3, 2, CardSubtype.Elk, CardSubtype.Beast);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SkirgeWakesWhenAnOpponentsCreatureDies(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Lurking Skirge");
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, "Murder", "1BB", mine);
        await game.ResolveAsync();
        IsAsleep(card);
        await Cast(game, game.Alice, "Murder", "1BB", theirs);
        await game.ResolveAsync();
        IsCreature(card, 3, 2, CardSubtype.Phyrexian, CardSubtype.Imp);
        Assert.True(CombatAbilities.HasFlying(card));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PredatorsWakeWhenAnOpponentControlsABigCreature(int seats)
    {
        using var game = Table(seats);
        var card = Sleeper(game, "Hidden Predators");
        await game.EnterAsync(game.Alice, "Craw Wurm");
        await game.EnterAsync(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();
        IsAsleep(card);
        await game.EnterAsync(game.Bob, "Craw Wurm");
        await game.ResolveAsync();
        IsCreature(card, 4, 4, CardSubtype.Beast);
    }

    [Theory]
    [InlineData("Lurking Jackals", false, 2)]
    [InlineData("Lurking Jackals", false, 4)]
    [InlineData("Opal Avenger", true, 2)]
    [InlineData("Opal Avenger", true, 4)]
    public async Task LowLifeWakesIt(string name, bool yourOwn, int seats)
    {
        using var game = Table(seats, aliceLife: 13, bobLife: 13);
        var card = Sleeper(game, name);
        var low = yourOwn ? game.Alice : game.Bob;
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, "Lightning Bolt", "R", yourOwn ? game.Bob : game.Alice);
        await game.ResolveAsync();
        IsAsleep(card);
        await Cast(game, game.Alice, "Lightning Bolt", "R", low);
        await game.ResolveAsync();
        if (yourOwn) IsCreature(card, 3, 5, CardSubtype.Soldier);
        else IsCreature(card, 3, 2, CardSubtype.Jackal);
    }

    // CR 603.8: a state that already holds triggers at once.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task JackalsEnteringWhileTheStateHoldsWakeAtOnce(int seats)
    {
        using var game = Table(seats, bobLife: 7);
        var card = (Permanent)await game.EnterAsync(game.Alice, "Lurking Jackals");
        await game.ResolveAsync();
        IsCreature(card, 3, 2, CardSubtype.Jackal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CrocodileWakesWhenAnyPlayersHandIsEmpty(int seats)
    {
        using var game = Table(seats);
        foreach (var player in game.Players) Hold(game, player, "Wastes");
        var card = Sleeper(game, "Veiled Crocodile");
        game.SetTurn(game.Bob);
        await game.ResolveAsync();
        IsAsleep(card);
        var wastes = Assert.Single(game.Bob.Zones.Hand.CardsView);
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.PlayLand(wastes)));
        await game.ResolveAsync();
        IsCreature(card, 4, 4, CardSubtype.Crocodile);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BurgeoningPutsALandOntoTheBattlefieldWhenAnOpponentPlaysOne(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Burgeoning");
        var mine = Hold(game, game.Alice, "Forest");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueFromHand(mine);
        await Land(game, game.Bob, "Forest");
        Assert.Equal(ZoneType.Battlefield, mine.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WurmGrowsAndHornDrawsAndPangosaurReturnsOnLandPlays(int seats)
    {
        using var game = Table(seats);
        var wurm = (Permanent)game.Place(game.Alice, "Dirtcowl Wurm");
        var pangosaur = game.Place(game.Alice, "Pangosaur");
        game.Place(game.Alice, "Horn of Greed");

        // A player's own land play: the Wurm stays as it was, Horn draws for that player, Pangosaur returns.
        await Land(game, game.Alice, "Forest");
        Assert.Equal((3, 4), (wurm.GetEffectivePower(), wurm.GetEffectiveToughness()));
        Assert.Equal(ZoneType.Hand, pangosaur.Zone);
        Assert.Equal(["Pangosaur", "Wastes"], game.Alice.Zones.Hand.CardsView.Select(c => c.Name).Order());

        var again = game.Place(game.Alice, "Pangosaur");
        await Land(game, game.Bob, "Forest");
        Assert.Equal((4, 5), (wurm.GetEffectivePower(), wurm.GetEffectiveToughness()));
        Assert.Equal(ZoneType.Hand, again.Zone);
        Assert.Equal("Wastes", Assert.Single(game.Bob.Zones.Hand.CardsView).Name);
    }

    // CR 102.3, 305.1. "An opponent" excludes a teammate. "A player" still includes that player.
    [Fact]
    public async Task ATeammatesLandPlayDrawsForThemButDoesNotWakeTheHerd()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 12)]);
        using var game = new TestGame(seat, seat, seat, dave: seat,
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1));
        var herd = Sleeper(game, "Hidden Herd");
        game.Place(game.Alice, "Horn of Greed");
        await Land(game, game.Bob, "City of Traitors");
        Assert.Equal("Wastes", Assert.Single(game.Bob.Zones.Hand.CardsView).Name);
        IsAsleep(herd);
        await Land(game, game.Players[2], "City of Traitors");
        IsCreature(herd, 3, 3, CardSubtype.Beast);
    }
}
