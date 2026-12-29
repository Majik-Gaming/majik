using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SourceAndTurnGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily("line.simple-activation", Scenario.LastKnownInformation, Partition = TurnChangeActivationRow.Partition)]
    public async Task AnAttackingGroupIsPickedOnResolutionAndChangesThroughCleanup(int seats)
    {
        const string name = "Blood Age General";
        using var table = TestGame.AtLeastSeats(seats);
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck, definitions: new Dictionary<string, CardDefinition>
        {
            [name] = Definition(name),
        });
        var general = (Permanent)game.Place(game.Alice, name);
        general.ClearSummoningSickness();
        var early = TurnChangeWords.Put(game, game.Alice, CardSubtype.Spirit);
        var entrant = TurnChangeWords.Put(game, game.Alice, CardSubtype.Spirit);
        var late = TurnChangeWords.Put(game, game.Alice, CardSubtype.Spirit);
        var other = TurnChangeWords.Put(game, game.Alice, CardSubtype.Bear);
        game.SetTurn(game.Alice);
        LiveAttack.Declare(game.Alice, game.Bob, early, other);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(general.Abilities.OfType<ActivatedAbility>())));
        LiveAttack.Declare(game.Alice, game.Bob, entrant);
        Assert.Equal(1, entrant.GetEffectivePower());

        await game.ResolveAsync();
        LiveAttack.Declare(game.Alice, game.Bob, late);
        Assert.Equal((2, 2, 1, 1), (early.GetEffectivePower(), entrant.GetEffectivePower(), late.GetEffectivePower(), other.GetEffectivePower()));
        LiveAttack.End(game.Alice);
        Assert.Equal(2, entrant.GetEffectivePower());
        await game.RunTurnAsync(game.Alice);
        Assert.Equal((1, 1), (early.GetEffectivePower(), entrant.GetEffectivePower()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABlockingTargetThatLeavesCombatIsIllegal(int seats)
    {
        const string name = "Kithkin Shielddare";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Definition(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var idle = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Bob);
        LiveAttack.Declare(game.Bob, game.Alice, attacker);
        LiveAttack.Block(target, attacker);
        game.AddMana(game.Alice, "W");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), target));
        Assert.Equal([target], game.Script(game.Alice).TargetRequestsSeen.Single().LegalCandidates);
        LiveAttack.End(game.Bob);
        await game.ResolveAsync();
        Assert.Equal(2, target.GetEffectivePower());
        Assert.Equal(2, idle.GetEffectivePower());
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task TheRemainingTargetGetsTheChangeAfterTheOtherLeaves(int seats, bool concession)
    {
        const string name = "Twigwalker";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Definition(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        var gone = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var survivor = (Permanent)game.Place(game.Players.Last(), "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1G");
        game.Script(game.Alice).QueueTargets([gone, survivor]);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(2, survivor.GetEffectivePower());
        if (concession) game.Game.Leave(game.Bob, LeaveReason.Conceded);
        else game.Leave(gone, ZoneType.Exile);

        await game.ResolveAsync();

        Assert.Equal((4, 4), (survivor.GetEffectivePower(), survivor.GetEffectiveToughness()));
        Assert.Equal(2, gone.GetEffectivePower());
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [ProvesFamily("line.simple-activation", Scenario.LastKnownInformation, Partition = "restrict-combat")]
    public async Task AnUnblockableCreatureKeepsTheRestrictionOnlyOnItsOwnObject(int seats, bool blink)
    {
        const string name = "Blockade Runner";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Definition(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        var neighbor = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        if (blink)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile, game.Alice);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }
        else source.ChangeController(game.Bob);
        await game.ResolveAsync();
        Assert.Equal(!blink, game.Services.Effects.HasRestriction(source, CombatRestriction.CannotBeBlocked));
        Assert.False(game.Services.Effects.HasRestriction(neighbor, CombatRestriction.CannotBeBlocked));
    }
}
