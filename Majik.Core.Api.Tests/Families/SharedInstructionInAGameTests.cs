using System.Reflection;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SharedInstructionInAGameTests
{
    private static CardDefinition Generated(string card)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(card)!;
        var registration = GeneratedCardInventory.HandWrittenTypes.FirstOrDefault(type =>
            type.GetCustomAttributes<CardNameAttribute>(false).Any(attribute => attribute.Name == card));
        var result = registration is null ? DefinitionGenerator.Generate(row) : DefinitionGenerator.GenerateReplacing(row, registration);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        return result.Card!.Definition;
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, false, true)]
    [ProvesFamily("line.simple-activation", Scenario.Replacement, Partition = "lose-life")]
    public async Task AcolyteCanMakeAnyChosenPlayerLoseLife(int seats, bool targetSelf, bool prevent)
    {
        const string name = "Acolyte of Xathrid";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition>
        {
            [name] = Generated(name),
        });
        var acolyte = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, name));
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "1B");
        var target = targetSelf ? game.Alice : seats == 4 ? game.Carol : game.Bob;
        if (prevent)
            game.Services.Replacements.Register(new LambdaReplacement<LifeLossIntent>(
                (intent, _) => intent.Target == target, (_, _) => null));
        var life = game.Record<LifeChangedEvent>();
        var damage = game.Record<DamageDealtEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(acolyte.Abilities.OfType<ActivatedAbility>()), target));
        Assert.True(acolyte.IsTapped);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Empty(life);

        await game.ResolveAsync();
        if (prevent) Assert.Empty(life);
        else
        {
            var change = Assert.Single(life);
            Assert.Same(target, change.Player);
            Assert.Equal(20, change.PreviousLife);
            Assert.Equal(19, change.NewLife);
        }
        Assert.Empty(damage);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeathTriggerCanChooseAPlayerAfterLosingItsSource(int seats)
    {
        const string name = "Infectious Host";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var source = game.Place(game.Alice, name);
        var target = game.Players.Last();
        game.Script(game.Alice).QueueTargets([target]);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(18, target.LifeTotal);
        Assert.All(game.Players.Where(seat => seat != target), seat => Assert.Equal(20, seat.LifeTotal));
    }

    [Theory]
    [InlineData("Murder", "1BB", true)]
    [InlineData("Terror", "1B", false)]
    [ProvesFamily("line.simple-activation", Scenario.Replacement, Partition = "regenerate")]
    public async Task ARegenerationShieldSavesTheChosenTreefolkOnce(string removal, string mana, bool survives)
    {
        const string name = "Black Poplar Shaman";
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var source = game.Place(game.Alice, name);
        var treefolk = (Permanent)game.Place(game.Bob, DefinitionBuild.Build(
            CardDefinition.Creature("Treefolk fixture", "{2}{G}", 2, 3).WithSubtype(CardSubtype.Treefolk).Build(), game.Bob));
        var unrelated = game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2B");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), treefolk));
        Assert.DoesNotContain(unrelated, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        await game.ResolveAsync();
        Assert.Equal(1, treefolk.RegenerationShieldCount);

        treefolk.MarkDamage(1);
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, removal, mana, treefolk);
        await game.ResolveAsync();
        Assert.Equal(survives, treefolk.IsPresentOnBattlefield);
        if (!survives) return;
        Assert.True(treefolk.IsTapped);
        Assert.Equal(0, treefolk.MarkedDamage);
        Assert.False(treefolk.HasRegenerationShield);

        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", treefolk);
        await game.ResolveAsync();
        Assert.False(treefolk.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TheJarIsSacrificedOnAnnouncementWhetherItsTargetStaysOrLeaves(bool chooseJar, bool removeTarget)
    {
        const string name = "Welding Jar";
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Generated(name) });
        var jar = (Permanent)game.Place(game.Alice, name);
        var target = chooseJar ? jar : (Permanent)game.Place(game.Alice, "Ornithopter");
        var decoy = game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        var sacrificed = game.Record<PermanentSacrificedEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(jar.Abilities.OfType<ActivatedAbility>()), target));
        Assert.Equal(ZoneType.Graveyard, jar.Zone);
        Assert.Same(jar, Assert.Single(sacrificed).SacrificedCard);
        Assert.DoesNotContain(decoy, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.False(target.HasRegenerationShield);

        if (removeTarget) game.Leave(target, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Single(sacrificed);
        Assert.Equal(!chooseJar && !removeTarget, target.HasRegenerationShield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily("line.simple-activation", Scenario.Replacement, Partition = "opponent-damage")]
    public async Task ADepartedSourceDealsSimultaneousDamageToEachOpponent(bool preventOne)
    {
        const string name = "Ramunap Ruins";
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new SimpleActivationFamily();
        var reading = Assert.Single(PrintedLines.Of(printed)
            .Select(line => family.Read(printed, line)).OfType<LineReading>());
        var land = CardDefinition.Land(name).WithSubtype(CardSubtype.Desert)
            .WithAbility(Assert.Single(family.Define(reading)!.Value)).Build();
        using var game = new TestGame(carol: new(), dave: new(),
            definitions: new Dictionary<string, CardDefinition> { [name] = land });
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        if (preventOne)
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (hit, _) => hit.TargetPlayer == game.Bob, (_, _) => null));

        game.AddMana(game.Alice, "2RR");
        var damage = game.Record<DamageDealtEvent>();
        var first = Array.Empty<int>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ =>
        {
            if (first.Length == 0) first = [game.Bob.LifeTotal, game.Carol.LifeTotal, game.Players[3].LifeTotal];
        });
        game.Script(game.Alice).QueueChoice(_ => [source]);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.DealDamage })));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        await game.ResolveAsync();
        Assert.Equal(new[] { preventOne ? 20 : 18, 18, 18 }, first);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(preventOne ? 2 : 3, damage.Count);
        Assert.All(damage, hit => { Assert.Equal(2, hit.Amount); Assert.Same(source, hit.SourceCard); });
    }

    [Theory]
    [InlineData("Sacrifice this creature: Regenerate this creature.")]
    [InlineData("Sacrifice this creature: Regenerate it.")]
    [InlineData("{T}: Regenerate it.")]
    [InlineData("Remove a +1/+1 counter from this creature, Sacrifice a creature: Regenerate it.")]
    [InlineData("{T}: It deals 2 damage to each opponent.")]
    [InlineData("Sacrifice a creature: It deals 2 damage to each opponent.")]
    [InlineData("{T}: Regenerate enchanted creature.")]
    [InlineData("{T}: Target opponent loses 2 life. Draw a card.")]
    [InlineData("{T}: This creature deals X damage to each opponent.")]
    [InlineData("{T}: Another Fixture deals 2 damage to each opponent.")]
    public void AHostCannotSupplyMissingObjectsOrAnUnprovedInstruction(string line)
    {
        var row = new CardEntity { Name = "Fresh Fixture", TypeLine = "Creature", OracleText = line };
        Assert.Null(new SimpleActivationFamily().Read(row, line));
    }

    /// <summary>CR 201.5 — "it" is the source when the cost names it and no other object.</summary>
    [Theory]
    [InlineData("Remove two +1/+1 counters from this creature: Regenerate it.")]
    [InlineData("{T}, Remove an oil counter from this creature: It deals 1 damage to each opponent.")]
    [InlineData("Sacrifice this creature: It deals 1 damage to each opponent.")]
    public void ACostThatNamesTheSourceMakesItTheSource(string line)
    {
        var row = new CardEntity { Name = "Fresh Fixture", TypeLine = "Creature", OracleText = line };
        var family = new SimpleActivationFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        Assert.Equal(line, family.TryRender(reading));
    }
}
