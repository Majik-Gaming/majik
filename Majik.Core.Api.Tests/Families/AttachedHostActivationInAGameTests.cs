using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttachedHostActivationInAGameTests
{
    [Theory]
    [InlineData(2, false), InlineData(4, true)]
    public async Task SerpentSkinRegeneratesItsCreature(int seats, bool changedController)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Serpent Skin");
        aura.AttachTo(host);
        if (changedController) host.ChangeController(game.Bob);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, KeywordLines.Mana("{G}"));

        var activation = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, activation));
        await game.ResolveAsync();

        Assert.Equal(1, host.RegenerationShieldCount);
        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", host);
        await game.ResolveAsync();
        Assert.True(host.IsTapped);
        Assert.True(host.IsPresentOnBattlefield);
        Assert.Equal(0, host.RegenerationShieldCount);
    }

    [Theory]
    [InlineData(2, false), InlineData(4, true)]
    public async Task CarapaceCanBeThePrice(int seats, bool blink)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = PlaceAttached(game, "Carapace", host);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        if (blink)
        {
            game.Services.Zones.MoveCard(host, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(host, ZoneType.Exile, ZoneType.Battlefield);
        }
        await game.ResolveAsync();

        Assert.Equal(blink ? 0 : 1, host.RegenerationShieldCount);
    }

    [Theory]
    [InlineData(2, false), InlineData(4, true)]
    public async Task CoopedUpUsesTheCurrentHostOrItsLastKnownHost(int seats, bool moveAura)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Hill Giant");
        var aura = PlaceAttached(game, "Cooped Up", first);
        game.AddMana(game.Alice, "2W");
        var ability = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());

        Assert.Empty(ability.TargetRequests);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        var host = moveAura ? second : first;
        if (moveAura)
        {
            aura.AttachTo(host);
            game.Services.Effects.Register(AbilityEffects.Grant(host, "Hexproof"));
        }
        else
        {
            using (game.Game.EnterScope()) host.AddAbility(new ProtectionAbility("white"));
            Assert.True(Majik.Core.Rules.Protection.IsProtectedFrom(host, aura));
            game.CheckStateBasedActions();
            Assert.Equal(ZoneType.Graveyard, aura.Zone);
        }
        await game.ResolveAsync();

        Assert.Contains(host, game.Bob.Zones.Exile.CardsView);
        Assert.True((moveAura ? first : second).IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    [Theory]
    [ProvesFamily("line." + SimpleActivationFamily.FamilyName, Scenario.Replacement, Partition = UntapHostRow.Partition)]
    [InlineData(2, false), InlineData(4, true)]
    public async Task SecondWindCanTapImmediatelyAndAnUntapConsumesStun(int seats, bool untap)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(untap ? game.Alice : game.Bob, "Grizzly Bears");
        var aura = PlaceAttached(game, "Second Wind", host);
        if (untap)
        {
            host.Tap();
            using var scope = game.Game.EnterScope();
            Majik.Core.Services.CountersService.Add(host, CounterType.Stun, 1);
        }
        var ability = Assert.Single(aura.Abilities.OfType<ActivatedAbility>(), activation =>
            activation.Definition is ActivatedAbilityDef frame
            && (untap ? frame.Effect is EffectDef.Untap : frame.Effect is EffectDef.Tap));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.True(aura.IsTapped);
        Assert.True(host.IsTapped);
        Assert.Equal(0, host.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(2, "Phantom Wings"), InlineData(4, "Disappear")]
    public async Task ReturnUsesTheOwnersHands(int seats, string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        host.ChangeController(game.Alice);
        var aura = PlaceAttached(game, name, host);
        if (name == "Disappear") game.AddMana(game.Alice, "U");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Contains(host, game.Bob.Zones.Hand.CardsView);
        Assert.DoesNotContain(host, game.Alice.Zones.Hand.CardsView);
        Assert.Equal(name == "Disappear" ? ZoneType.Hand : ZoneType.Graveyard, aura.Zone);
    }

    [Theory]
    [InlineData(2, "Dramatic Accusation", "UU"), InlineData(4, "Shattered Ego", "3UU")]
    public async Task TheCreatureGoesIntoItsOwnersLibrary(int seats, string name, string mana)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        host.ChangeController(game.Alice);
        var aura = PlaceAttached(game, name, host);
        game.AddMana(game.Alice, mana);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Contains(host, game.Bob.Zones.Library.GetCards());
        Assert.DoesNotContain(host, game.Alice.Zones.Library.GetCards());
        if (name == "Shattered Ego") Assert.Same(host, game.Bob.Zones.Library.GetCards().ElementAt(2));
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    [Theory]
    [ProvesFamily("line." + SimpleActivationFamily.FamilyName, Scenario.Replacement, Partition = ExileHostRow.Partition)]
    [ProvesFamily("line." + SimpleActivationFamily.FamilyName, Scenario.Replacement, Partition = ReturnHostRow.Partition)]
    [InlineData("Cooped Up", ZoneType.Exile, "2W")]
    [InlineData("Disappear", ZoneType.Hand, "U")]
    public async Task TheHostsMoveCanBeReplaced(string name, ZoneType destination, string mana)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = PlaceAttached(game, name, host);
        game.AddMana(game.Alice, mana);
        var calls = 0;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.Card == host && intent.ToZone == destination,
            (intent, _) => { calls++; return intent with { ToZone = ZoneType.Graveyard }; }));

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(1, calls);
        Assert.Contains(host, game.Bob.Zones.Graveyard.CardsView);
        Assert.Equal(name == "Disappear" ? ZoneType.Hand : ZoneType.Graveyard, aura.Zone);
    }

    [Fact]
    public async Task RegenerationSurvivesLethalCombatDamage()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var aura = PlaceAttached(game, "Serpent Skin", attacker);
        game.Place(game.Alice, "Forest");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
            new PriorityAction.ActivateAbility(Assert.Single(aura.Abilities.OfType<ActivatedAbility>()), []));
        var removedFromCombat = false;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.EndOfCombat)
                removedFromCombat = game.Game.Combat?.IsAttacking(attacker) == false;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(attacker.IsPresentOnBattlefield);
        Assert.True(attacker.IsTapped);
        Assert.True(removedFromCombat);
        Assert.Equal(0, attacker.MarkedDamage);
    }

    // CR 701.19c, 701.21a, 704.5f. Each of these moves the creature past its regeneration shield.
    [Theory]
    [InlineData(2, "Terminate", "BR"), InlineData(4, "Diabolic Edict", "1B"), InlineData(4, "Languish", "2BB")]
    public async Task AShieldIsBypassedWhenRegenerationCannotApply(int seats, string spell, string mana)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var aura = PlaceAttached(game, "Serpent Skin", host);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(1, host.RegenerationShieldCount);

        object[] targets = spell switch
        {
            "Terminate" => [host],
            "Diabolic Edict" => [game.Alice],
            _ => [],
        };
        if (spell == "Languish") game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, spell, mana, targets);
        await game.ResolveAsync();

        Assert.Contains(host, game.Alice.Zones.Graveyard.CardsView);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    [Theory]
    [InlineData(2), InlineData(4)]
    public async Task TheCrownFindsCreatureTypesAtResolution(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var elf = (Permanent)game.Place(game.Players[^1], "Llanowar Elves");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        var crown = PlaceAttached(game, "Crown of Vigor", host);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(crown.Abilities.OfType<ActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, crown.Zone);
        using (game.Game.EnterScope()) host.AddSubtype(CardSubtype.Elf);
        await game.ResolveAsync();

        Assert.Equal(3, host.GetEffectivePower());
        Assert.Equal(3, bear.GetEffectivePower());
        Assert.Equal(2, elf.GetEffectivePower());
        Assert.Equal(3, giant.GetEffectivePower());
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(1, elf.GetEffectivePower());
    }

    /// <summary>CR 602.2. The ability is the Aura's: whoever controls the creature may not activate it, whoever took the Aura may.</summary>
    [Theory]
    [InlineData(2, "Phantom Wings"), InlineData(4, "Blessing of Leeches"), InlineData(4, "Carapace")]
    public async Task OnlyTheAurasControllerMayActivate(int seats, string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var aura = PlaceAttached(game, name, (Permanent)game.Place(game.Bob, "Grizzly Bears"));
        var ability = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());

        Assert.False(await game.ActivateAsync(game.Bob, ability));
        Assert.True(aura.IsPresentOnBattlefield);
        Assert.Empty(game.Services.Stack.GetAll());

        var thief = game.Players[^1];
        using (game.Game.EnterScope()) aura.ChangeController(thief);
        if (thief != game.Alice) Assert.False(await game.ActivateAsync(game.Alice, ability));
        Assert.True(await game.ActivateAsync(thief, ability));
        Assert.Same(thief, Assert.Single(game.Services.Stack.GetAll()).Controller);
    }

    /// <summary>CR 608.2h. The Crown and its creature are both gone when the ability resolves: the types the creature last had
    /// count, one it gained in between included.</summary>
    [Theory]
    [InlineData(2, "Grizzly Bears"), InlineData(4, "Grizzly Bears"), InlineData(4, "Woodland Changeling")]
    public async Task TheCrownRemembersTheTypesOfACreatureThatLeft(int seats, string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Bob, name);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var thopter = (Permanent)game.Place(game.Alice, "Ornithopter");
        var crown = PlaceAttached(game, "Crown of Vigor", host);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(crown.Abilities.OfType<ActivatedAbility>())));
        if (name == "Grizzly Bears") using (game.Game.EnterScope()) host.AddSubtype(CardSubtype.Giant);
        ScenarioKit.Leave(game, host, ZoneType.Hand);
        await game.ResolveAsync();

        // A creature with every creature type shared one with the Thopter too.
        Assert.Equal((3, 4, name == "Woodland Changeling" ? 1 : 0),
            (bear.GetEffectivePower(), giant.GetEffectivePower(), thopter.GetEffectivePower()));
    }

    [Theory]
    [InlineData(2, "Aura of Dominion"), InlineData(4, "Dark Privilege")]
    public async Task TheEnchantedCreatureCanPayTheCost(int seats, string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var aura = PlaceAttached(game, name, host);
        if (name == "Aura of Dominion") game.AddMana(game.Alice, "1");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        if (name == "Aura of Dominion") Assert.True(host.IsTapped);
        else Assert.Equal(ZoneType.Graveyard, host.Zone);
        await game.ResolveAsync();

        Assert.False(host.IsTapped);
        Assert.Equal(0, host.RegenerationShieldCount);
    }

    [Fact]
    public async Task AnExiledTokenLeavesNoCardInExile()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var token = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1, [CardSubtype.Soldier]),
            game.Bob, game.Services.Zones);
        var aura = PlaceAttached(game, "Cooped Up", token);
        game.AddMana(game.Alice, "2W");
        var moves = game.Record<CardMovedEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(aura.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Single(moves, move => move.Card == token && move.ToZone == ZoneType.Exile);
        Assert.DoesNotContain(token, game.Bob.Zones.Exile.CardsView);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    private static Permanent PlaceAttached(TestGame game, string name, Permanent host)
    {
        var source = (Permanent)game.Place(game.Alice, name);
        source.AttachTo(host);
        game.SetTurn(game.Alice);
        return source;
    }
}
