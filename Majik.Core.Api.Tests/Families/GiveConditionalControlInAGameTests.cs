using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GiveConditionalControlInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [Validates("Shield Broker", 1)]
    public async Task TheLastShieldEndsControlEvenAfterTheBrokerLeaves(int seats, bool leaveBeforeResolution)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var target = (Permanent)game.Place(foe, "Grizzly Bears");
        var commander = game.Place(foe, "Isamaru, Hound of Konda");
        var yours = game.Place(you, "Grizzly Bears");
        var land = game.Place(foe, "Forest");
        game.Game.Commanders.Designate(commander, foe, cards: null);
        if (!leaveBeforeResolution) CountersService.Add(target, CounterType.Shield);
        game.Script(you).QueueTargetChoice(request =>
        {
            Assert.Same(target, Assert.Single(request.LegalCandidates));
            return [target];
        });

        var broker = (Permanent)await game.EnterAsync(you, "Shield Broker");
        if (leaveBeforeResolution) game.Leave(broker, ZoneType.Exile);
        await game.ResolveAsync();
        if (!leaveBeforeResolution) game.Leave(broker, ZoneType.Exile);

        Assert.Equal(leaveBeforeResolution ? 1 : 2, target.Counters.Count(CounterType.Shield));
        Assert.Same(you, target.Controller);
        Assert.Same(foe, commander.Controller);
        Assert.Same(foe, land.Controller);
        Assert.Same(you, yours.Controller);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(you, target.Controller);

        if (!leaveBeforeResolution)
        {
            Assert.Equal(0, DamageFunnel.Deal(target, 1, yours));
            Assert.Equal(1, target.Counters.Count(CounterType.Shield));
            Assert.Same(you, target.Controller);
        }
        var context = ResolutionContext.For(you, null, game.Context(), [], CancellationToken.None);
        await Fx.DestroyAndReportAsync([target], context);
        Assert.True(target.IsPresentOnBattlefield);
        Assert.Equal(0, target.Counters.Count(CounterType.Shield));
        Assert.Same(foe, target.Controller);
        CountersService.Add(target, CounterType.Shield);
        Assert.Same(foe, target.Controller);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [Validates("Rootwater Matriarch", 1)]
    public async Task ControlEndsAsTheLastAuraStopsEnchantingTheCreature(int seats, bool phase)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = game.Place(you, "Rootwater Matriarch");
        var target = (Permanent)game.Place(foe, "Grizzly Bears");
        var bare = (Permanent)game.Place(foe, "Grizzly Bears");
        var equipment = (Permanent)game.Place(foe, "Bonesplitter");
        var aura = (Permanent)game.Place(foe, "Kjeldoran Pride");
        var otherAura = (Permanent)game.Place(foe, "Pacifism");
        equipment.AttachTo(target);
        aura.AttachTo(target);
        otherAura.AttachTo(target);
        var activate = Assert.Single(source.Abilities.OfType<ActivatedAbility>());

        game.Script(you).QueueTargetChoice(request =>
        {
            Assert.Contains(bare, request.LegalCandidates);
            Assert.Contains(target, request.LegalCandidates);
            return [bare];
        });
        Assert.True(await game.ActivateAsync(you, activate));
        await game.ResolveAsync();
        Assert.Same(foe, bare.Controller);
        ((Permanent)source).Untap();

        Assert.True(await game.ActivateAsync(you, activate, target));
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Same(you, target.Controller);
        Assert.Same(foe, aura.Controller);
        Assert.Same(foe, equipment.Controller);

        otherAura.AttachTo(bare);
        Assert.Same(you, target.Controller);
        if (phase) PhaseGroups.Apply([aura], []);
        else aura.AttachTo(bare);
        Assert.Same(foe, target.Controller);
        Assert.Same(target, equipment.AttachedTo);

        if (phase) PhaseGroups.Apply([], [aura]);
        else aura.AttachTo(target);
        Assert.Same(target, aura.AttachedTo);
        Assert.Same(foe, target.Controller);
    }
}
