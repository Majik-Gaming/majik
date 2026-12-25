using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Whose use is counted, and when (CR 602.5b, 602.5c, 601.2i, 732.1).</summary>
public sealed partial class ActivatedRestrictionTests
{
    /// <summary>CR 732.1: a cost that stops being payable once <paramref name="land"/> is tapped for the mana.</summary>
    private sealed class WhileUntapped(Permanent land) : ICost
    {
        public bool SpendsOtherPermanent(object source) => false;
        public string Description => "while the land is untapped";
        public bool CanPay(Player player) => !land.IsTapped;
        public void Pay(Player player) { }
    }

    [Fact]
    public async Task AnActivationReversedAfterItsManaWasMadeKeepsTheUse()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Mountain", "Forest"]), new Seat());
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var mountain = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Mountain");
        var forest = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Forest");
        var line = Line(YourTurnOnce);
        var bound = Read(line, source.Name).Bind(source, table.Alice, line);
        var ability = new ActivatedAbility(source, table.Alice, costs: [.. bound.Costs, new WhileUntapped(mountain)],
            effects: bound.Effects, canActivateCheckCtx: bound.CanActivateCheckCtx) { OnceEachTurn = bound.OnceEachTurn, Label = line };
        source.AddAbility(ability);
        var payments = 0;
        table.ManaAnswer = _ => new ChooseManaCommand([payments++ == 0 ? mountain.InstanceId : forest.InstanceId]);

        ActivateAbilityCommand Command() => new(source.InstanceId, ability.Id);
        await table.RunAsync(table.InMain(() => Command(), () =>
        {
            Assert.Equal(1, payments);
            Assert.False(mountain.IsTapped);
            Assert.Equal(0, table.Alice.ManaPool.Total);
            Assert.Equal(0, table.StackCount);
            Assert.False(ability.IsUsedUpOnTurn(1));
            return Command();
        }));
        Assert.Equal(2, payments);
        Assert.True(forest.IsTapped);
        Assert.True(ability.IsUsedUpOnTurn(1));
    }

    [Fact]
    public async Task CancellingAtTheManaPaymentKeepsTheUse()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Forest"]), new Seat());
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var forest = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Forest");
        var ability = Install(source, table.Alice, Line(SorceryOnce));
        var cancelled = false;
        table.CancelAt = p => !cancelled && p.ExpectedKinds.Contains(nameof(ChooseManaCommand)) && (cancelled = true);

        ActivateAbilityCommand Command() => new(source.InstanceId, ability.Id);
        await table.RunAsync(table.InMain(() => Command(), () =>
        {
            Assert.True(cancelled);
            Assert.False(forest.IsTapped);
            Assert.False(ability.IsUsedUpOnTurn(1));
            return Command();
        }));
        Assert.Empty(table.Problems);
        Assert.True(ability.IsUsedUpOnTurn(1));
    }

    [Fact]
    public async Task TwoLimitedAbilitiesOfOnePermanentKeepSeparateUses()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var first = Install(source, game.Alice, Line(YourTurnOnce));
        var second = Install(source, game.Alice, Line(YourTurnOnce, "{2}: Creatures you control get +1/+1 until end of turn."));
        game.AddMana(game.Alice, "6");
        Assert.True(await game.ActivateAsync(game.Alice, first));
        await Refused(game, game.Alice, first);
        Assert.False(second.IsUsedUpOnTurn(1));
        Assert.True(await game.ActivateAsync(game.Alice, second));
        await Refused(game, game.Alice, second);
        await game.ResolveAsync();
        Assert.Equal(10, source.GetEffectivePower());
    }

    [Fact]
    public async Task AGrantedLimitStaysWithThatGrantWhenTheAbilityIsMadeAgain()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        var line = Line(YourTurnOnce);
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var granting = (Permanent)game.Place(game.Alice, "Wastes");
        Grant(granting);
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(Held())));
        await game.ResolveAsync();

        // CR 602.5b: the same grant's ability, made again for another controller, is still used.
        game.Services.Effects.Register(ControlEffects.Gain(granting, game.Carol));
        game.Services.Effects.Register(ControlEffects.Gain(bearer, game.Carol));
        game.AddMana(game.Carol, "1");
        game.SetTurn(game.Carol);
        await Refused(game, game.Carol, Assert.Single(Held()));

        List<ActivatedAbility> Held() => [.. bearer.EffectiveAbilities.OfType<ActivatedAbility>()];
        void Grant(Permanent source) => game.Services.Effects.Register(AbilityEffects.PermanentsHave(source,
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl,
            GrantedAbility.Activated(line, it => Read(line, it.Name).Bind(it, it.Controller!, line)),
            candidates: BattlefieldGroupGatherer.WholeBattlefield(() => game.Players)));
    }

    [Fact]
    public async Task ACopiedPermanentKeepsItsUseWhenItsAbilitiesAreReadAgain()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        const string name = "Copy Probe";
        var definition = CardDefinition.Creature(name, "{1}{G}", 2, 2).WithAbility(Read(Line(YourTurnOnce), name)).Build();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        var copy = TokenFactory.CreateCopies(source, game.Carol, 1, game.Services.Zones).Single();
        game.AddMana(game.Carol, "1");
        game.SetTurn(game.Carol);
        Assert.True(await game.ActivateAsync(game.Carol, Held()));
        await game.ResolveAsync();
        Assert.False(Assert.Single(source.Abilities.OfType<ActivatedAbility>()).IsUsedUpOnTurn(1));
        game.Services.Effects.Register(ControlEffects.Gain(copy, game.Bob));
        game.AddMana(game.Bob, "1");
        game.SetTurn(game.Bob);
        await Refused(game, game.Bob, Held());

        ActivatedAbility Held() => Assert.Single(copy.EffectiveAbilities.OfType<ActivatedAbility>());
    }
}
