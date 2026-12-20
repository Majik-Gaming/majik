using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ActivatedRestrictionTests(ITestOutputHelper output)
{
    private const string Family = "frame.activated";
    private const string Restricted = "restricted";
    private const string Pump = "{1}: Creatures you control get +7/+7 until end of turn.";
    private const string Sorcery = "as a sorcery";
    private const string YourTurn = "during your turn";
    private const string Once = "once each turn";
    private const string SorceryOnce = Sorcery + " and only " + Once;
    private const string YourTurnOnce = YourTurn + " and only " + Once;

    [Theory]
    [InlineData(Sorcery, false, false)]
    [InlineData(YourTurn, true, false)]
    [InlineData(Once, true, true)]
    [InlineData(SorceryOnce, false, true)]
    [InlineData(YourTurnOnce, true, true)]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Restricted)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Restricted)]
    public async Task RespectsTheWindowAndTheLimitIndependently(string rider, bool responds, bool limited)
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        var alice = game.Alice;
        var source = (Permanent)game.Place(alice, "Grizzly Bears");
        var ability = Install(source, alice, Line(rider));
        game.AddMana(alice, "3");
        foreach (var opponent in new[] { game.Bob, game.Carol })
        {
            game.SetTurn(opponent);
            if (rider != Once) await Refused(game, alice, ability);
        }

        game.SetTurn(alice, StepStateType.BeginningOfCombat);
        if (!responds) await Refused(game, alice, ability);
        game.SetTurn(alice);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", game.Carol);
        if (responds)
            Assert.True(await game.ActivateAsync(alice, ability));
        else
            await Refused(game, alice, ability);
        await game.ResolveAsync();
        if (!responds) Assert.True(await game.ActivateAsync(alice, ability));
        await game.ResolveAsync();
        Assert.Equal(9, source.GetEffectivePower());
        if (limited)
            await Refused(game, alice, ability);
        else
            Assert.True(await game.ActivateAsync(alice, ability));
        Assert.Equal(limited ? 1 : 0, source.TimesActivatedOnTurn(ability.Label!, 1));
    }

    [Theory]
    [InlineData(Once)]
    [InlineData(YourTurnOnce)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Restricted)]
    public async Task AControlChangeKeepsTheUseAndChangesWhoseTurnCounts(string rider)
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(rider));
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        game.AddMana(game.Carol, "2");
        await Refused(game, game.Carol, ability);
        await game.ResolveAsync();
        game.SetTurn(game.Alice, turn: 2);
        if (rider == YourTurnOnce) await Refused(game, game.Carol, ability);
        game.SetTurn(game.Carol, turn: 3);
        Assert.True(await game.ActivateAsync(game.Carol, ability));
        await game.ResolveAsync();
        Assert.Equal(9, source.GetEffectivePower());
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Restricted)]
    public async Task CopyingTheActivationSpendsNothingAndAPermanentCopyHasItsOwnWindowAndUse()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        const string name = "Copy Probe";
        var frame = Read(Line(YourTurnOnce), name);
        var definition = CardDefinition.Creature(name, "{1}{G}", 2, 2).WithAbility(frame).Build();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        var stack = game.Services.Stack;
        OntoTheStack.CopyActivation(stack, (StackActivation)stack.Top!, game.Carol, game.Services.EventBus);
        Assert.Equal(1, source.TimesActivatedOnTurn(new AbilityUseKey("", Ability: ability.Id), 1));
        await game.ResolveAsync();
        var copy = TokenFactory.CreateCopies(source, game.Carol, 1, game.Services.Zones).Single();
        var copied = Assert.Single(copy.EffectiveAbilities.OfType<ActivatedAbility>());
        game.AddMana(game.Carol, "2");
        await Refused(game, game.Carol, copied);
        game.SetTurn(game.Carol);
        Assert.True(await game.ActivateAsync(game.Carol, copied));
        await game.ResolveAsync();
        Assert.Equal(9, copy.GetEffectivePower());
        await Refused(game, game.Carol, copied);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Restricted)]
    public async Task ExilingTheSourceDoesNotStopResolutionAndTheReturnedObjectHasAFreshUse()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(YourTurnOnce));
        var original = source.Ref;
        game.AddMana(game.Alice, "2");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(9, ally.GetEffectivePower());
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
        Assert.NotEqual(original, source.Ref);
        game.SetTurn(game.Bob);
        await Refused(game, game.Alice, ability);
        game.SetTurn(game.Alice);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(1, source.TimesActivatedOnTurn(ability.Label!, 1));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Restricted)]
    public async Task ASacrificeCostStillPaysWhenItsMoveIsReplaced()
    {
        using var scene = new Scene();
        var game = scene.Game;
        await ScenarioKit.PutReplacement(game, game.Bob, "Rest in Peace");
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(YourTurnOnce, "Sacrifice this creature" + Pump[3..]));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(ZoneType.Exile, source.Zone);
        await game.ResolveAsync();
        Assert.Equal(9, ally.GetEffectivePower());
    }

    [Fact]
    public async Task ACounteredActivationKeepsTheUseAndAnUnpaidActivationDoesNotSpendIt()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(SorceryOnce));
        await Refused(game, game.Alice, ability);
        Assert.False(ability.IsUsedUpOnTurn(1));
        game.AddMana(game.Alice, "2");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(2, source.GetEffectivePower());
        Assert.True(ability.IsUsedUpOnTurn(1));
        await Refused(game, game.Alice, ability);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IdenticalGrantsAndTheBearersOwnAbilityHaveSeparateUses(bool bearerPrintsIt)
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        var line = Line(YourTurnOnce);
        var bearer = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var granting = game.Place(game.Carol, "Agatha's Soul Cauldron");
        var exiled = new[] { game.Alice, game.Bob }.Select(owner =>
        {
            var card = (Permanent)game.Place(owner, "Grizzly Bears", ZoneType.Exile);
            Install(card, owner, line);
            return card;
        }).ToArray();
        var abilities = GrantedActivatedAbilities.For(exiled, bearer, game.Carol, granting,
            name => new CardEntity { Name = name, OracleText = line }).Cast<ActivatedAbility>().ToList();
        Assert.Equal(2, abilities.Count);
        foreach (var ability in abilities) bearer.AddAbility(ability);
        if (bearerPrintsIt) abilities.Add(Install(bearer, game.Carol, line));
        game.AddMana(game.Carol, "4");
        foreach (var ability in abilities) await Refused(game, game.Carol, ability);
        game.SetTurn(game.Carol);
        foreach (var ability in abilities)
        {
            Assert.True(await game.ActivateAsync(game.Carol, ability));
            await Refused(game, game.Carol, ability);
        }
        await game.ResolveAsync();
        Assert.Equal(2 + abilities.Count * 7, bearer.GetEffectivePower());
    }

    [Fact]
    public async Task ARestrictedGrantFollowsBothObjectsAndTheAbilityThroughACopy()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var from = (Permanent)game.Place(game.Bob, "Grizzly Bears", ZoneType.Exile);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        // A rebindable ability with no printed paragraph uses the ability id as its slot.
        var own = new ActivatedAbility(from, game.Bob, rebindSafe: true) { OnceEachTurn = true };
        from.AddAbility(own);
        ActivatedAbility Grant(Permanent by) => Assert.Single(
            GrantedActivatedAbilities.For([from], bearer, game.Alice, by, _ => null).OfType<ActivatedAbility>());

        var grantor = first.Ref;
        var ability = Grant(first);
        bearer.AddAbility(ability);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.True(Grant(first).IsUsedUpOnTurn(1));
        Assert.False(Grant(second).IsUsedUpOnTurn(1)); // CR 602.5c
        Assert.False(ability.IsUsedUpOnTurn(2));
        var fork = SandboxGame.From(game.Players, new GameRandom(6031), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        var copied = Assert.Single(fork.State.CardMap[bearer.InstanceId].Abilities.OfType<ActivatedAbility>());
        Assert.True(copied.IsUsedUpOnTurn(1));
        copied.CountUseOnTurn(2);
        Assert.True(ability.IsUsedUpOnTurn(1));

        // CR 400.7. A new granting object grants a fresh use, even of the same ability.
        game.Leave(first, ZoneType.Exile);
        game.Services.Zones.MoveCard(first, ZoneType.Exile, ZoneType.Battlefield);
        Assert.False(Grant(first).IsUsedUpOnTurn(1));
        Assert.Equal(new AbilityUseKey("", grantor, from.Ref, own.Id),
            ability.GrantedFrom!.UseKey);
    }

    [Fact]
    public void APrintedKeyFollowsTheLineOrTheCurrentAbilityId()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var labelled = new ActivatedAbility(bearer, game.Alice) { OnceEachTurn = true, Label = Pump };
        labelled.CountUseOnTurn(1);
        var same = new ActivatedAbility(bearer, game.Alice) { Label = Pump, OnceEachTurn = true };
        Assert.True(same.IsUsedUpOnTurn(1));

        var unlabelled = new ActivatedAbility(bearer, game.Alice) { OnceEachTurn = true };
        unlabelled.CountUseOnTurn(1);
        Assert.True(unlabelled.IsUsedUpOnTurn(1));
        unlabelled.StartAsCopiedAbility();
        Assert.False(unlabelled.IsUsedUpOnTurn(1));
    }

    [Fact]
    public void AGrantWithNoPrintedSlotCountsByCardIdAndText()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var from = (Permanent)game.Place(game.Bob, "Grizzly Bears", ZoneType.Exile);
        ActivatedAbility Grant(string line) => new ActivatedAbility(bearer, game.Alice) { OnceEachTurn = true }
            .MarkGrantedFrom(new(line, from.Name, from.InstanceId, bearer.Name, bearer.InstanceId));

        Grant(Pump).CountUseOnTurn(1);
        Assert.True(Grant(Pump).IsUsedUpOnTurn(1));
        Assert.False(Grant(Pump + " Other").IsUsedUpOnTurn(1));
        Assert.Equal(1, bearer.TimesActivatedOnTurn(new AbilityUseKey(Pump, From: new(from.InstanceId, 0)), 1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public async Task ThePlayerOffersUseTheSameWindowAndLedger(int count)
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        foreach (var seat in game.Players)
        {
            for (var i = 0; i < count; i++)
                Install((Permanent)game.Place(seat, "Grizzly Bears"), seat, Line(i % 2 == 0 ? YourTurnOnce : SorceryOnce));
            game.AddMana(seat, "2");
        }

        foreach (var active in game.Players)
        {
            foreach (var step in Enum.GetValues<StepStateType>().Where(step => step is not StepStateType.Untap and not StepStateType.Cleanup))
            {
                game.SetTurn(active, step);
                foreach (var seat in game.Players) CheckOffers(seat, active, step);
            }
        }

        game.SetTurn(game.Alice);
        Assert.True(await game.ActivateAsync(game.Alice, Abilities(game.Alice).First()));
        await game.ResolveAsync();
        CheckOffers(game.Alice, game.Alice, StepStateType.PreCombatMain);

        static IEnumerable<ActivatedAbility> Abilities(Player seat) =>
            seat.Zones.Battlefield.GetCards().SelectMany(source => source.Abilities.OfType<ActivatedAbility>());

        void CheckOffers(Player seat, Player active, StepStateType step)
        {
            var ctx = game.Context(seat);
            var legal = PriorityLegalActions.Build(ctx, game.Services.Effects);
            foreach (var ability in Abilities(seat))
            {
                var allowed = active == seat && (!ability.IsSorcerySpeed || step.IsMain()) && !ability.IsUsedUpOnTurn(1);
                Assert.Equal(allowed, ActivationLegality.Check(ability, seat, ctx).IsValid);
                Assert.Equal(allowed, legal.ActivatableAbilities.Any(item => item.AbilityId == ability.Id));
                Assert.Equal(!allowed, legal.UnavailableAbilities?.Any(item => item.AbilityId == ability.Id && item.Reason.Length > 0) == true);
            }
        }
    }

    [Fact]
    public async Task AResolvedForkKeepsTheWindowAndUse()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(YourTurnOnce));
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        var fork = SandboxGame.From(game.Players, new GameRandom(6145), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        var copy = fork.State.CardMap[source.InstanceId];
        var copied = Assert.Single(copy.Abilities.OfType<ActivatedAbility>());
        var alice = fork.State.Players[0];
        var bob = fork.State.Players[1];
        using (fork.Driver.Open())
        {
            Assert.True(copied.IsUsedUpOnTurn(1));
            fork.Driver.SetPosition(bob, 2, StepStateType.PreCombatMain);
            Assert.False(ActivationLegality.Check(copied, alice, fork.Driver.ContextFor(alice)).IsValid);
            fork.Driver.SetPosition(alice, 3, StepStateType.PreCombatMain);
            Assert.True(ActivationLegality.Check(copied, alice, fork.Driver.ContextFor(alice)).IsValid);
        }
        Assert.True(ability.IsUsedUpOnTurn(1));
        Assert.Equal(9, source.GetEffectivePower());
    }

    [Fact]
    public async Task AConcedingControllersActivationLeavesTheStack()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        game.SetTurn(game.Carol);
        var ability = Install(source, game.Carol, Line(YourTurnOnce));
        game.AddMana(game.Carol, "1");
        Assert.True(await game.ActivateAsync(game.Carol, ability));
        var before = scene.Snapshot();
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        Assert.True(game.Carol.HasLost);
        Assert.Equal(0, game.Services.Stack.Count);
        Assert.Equal(2, source.GetEffectivePower());
        ScenarioKit.Unchanged(before, scene.Snapshot(), 1);
    }

    [Fact]
    public void AFrameWithAMissingGateIsUnread()
    {
        using var scene = new Scene();
        var source = (Permanent)scene.Game.Place(scene.You, "Grizzly Bears");
        var line = Line(YourTurn);
        var frame = Read(line, source.Name);
        var without = new ActivatedAbility(source, scene.You,
            costs: frame.Bind(source, scene.You, line).Costs,
            effects: [new ActivatedAbilityDef.BoundEffect(frame.Effect, source, line)]) { Definition = frame };
        var face = new CardEntityFace(source.Name, TypeLine: "Creature");
        var occurrence = Assert.Single(LineSplitter.Lines(line, face: source.Name));
        Assert.Null(PrintedStructure.UnreadText(occurrence, face, [frame.Bind(source, scene.You, line)], flip: false));
        Assert.Equal(line, PrintedStructure.UnreadText(occurrence, face, [without], flip: false));
    }

    private static string Line(string rider, string activation = Pump) => $"{activation} Activate only {rider}.";

    private static ActivatedAbilityDef Read(string line, string name) =>
        Assert.IsType<ActivatedAbilityDef>(Grammar.Engine.ReadLine<ActivatedAbilityDef>(line,
            new CardEntity { Name = name, TypeLine = "Creature", OracleText = line }, out _));

    private static ActivatedAbility Install(Permanent source, Player controller, string line)
    {
        var ability = Read(line, source.Name).Bind(source, controller, line);
        source.AddAbility(ability);
        return ability;
    }

    private static async Task Refused(TestGame game, Player player, ActivatedAbility ability)
    {
        var mana = player.ManaPool.Total;
        var source = Assert.IsAssignableFrom<Permanent>(ability.Source);
        var tapped = source.IsTapped;
        var stack = game.Services.Stack.GetAll().ToArray();
        Assert.False(await game.ActivateAsync(player, ability));
        Assert.Equal(mana, player.ManaPool.Total);
        Assert.Equal(tapped, source.IsTapped);
        Assert.Equal(stack, game.Services.Stack.GetAll().ToArray());
    }
}
