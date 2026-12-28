using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("The distinct printed attacker, token, ownership, and timing of each attack-triggered card")]
public sealed partial class CreatedTokenFateInAGameTests
{
    private const string Geist = "Geist of Saint Traft";
    private const string Kari = "Kari Zev, Skyship Raider";
    private const string Navy = "Fire Navy Trebuchet";
    private const string War = "War Effort";
    private const string Kavaron = "Kavaron Harrier";

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(Geist, 2, "Angel Token", 4, 4, "W", true, false)]
    [InlineData(Geist, 4, "Angel Token", 4, 4, "W", true, false)]
    [InlineData(Kari, 2, "Ragavan", 2, 1, "R", false, true)]
    [InlineData(Kari, 4, "Ragavan", 2, 1, "R", false, true)]
    [InlineData(Navy, 2, "Ballistic Boulder", 2, 1, "", true, false)]
    [InlineData(Navy, 4, "Ballistic Boulder", 2, 1, "", true, false)]
    [InlineData(War, 2, "Warrior Token", 1, 1, "R", false, false)]
    [InlineData(War, 4, "Warrior Token", 1, 1, "R", false, false)]
    [InlineData(Kavaron, 2, "Robot Token", 2, 2, "", false, false)]
    [InlineData(Kavaron, 4, "Robot Token", 2, 2, "", false, false)]
    public async Task AttackTokensHaveTheirPrintedCharacteristicsAndLeaveAtThePrintedStep(
        string name, int seats, string tokenName, int power, int toughness, string color, bool flies, bool legendary)
    {
        using var game = TableWithDeck(seats);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, name);
        var separateAttacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var byItself = name is Geist or Kari or Kavaron;
        if (byItself)
        {
            AttackWith(game, separateAttacker);
            await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
            Assert.Empty(Tokens(game));
        }
        if (name == Geist) Assert.True(source.HasEffectiveKeyword("Hexproof"));
        if (name == Kari)
        {
            Assert.True(source.HasEffectiveKeyword("First strike"));
            Assert.True(source.HasEffectiveKeyword("Menace"));
        }
        if (name == Navy)
        {
            Assert.True(source.HasEffectiveKeyword("Defender"));
            Assert.True(source.HasEffectiveKeyword("Reach"));
        }
        if (name == War) Assert.Equal(3, separateAttacker.GetEffectivePower());
        AttackWith(game, byItself ? source : separateAttacker);
        if (seats == 4) game.Script(game.Alice).QueueChoice(_ => [game.Carol]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            if (name == Kavaron) game.AddMana(game.Alice, "2");
            if (name is Geist or Kari) game.Leave(source, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        if (name == Kavaron) game.Script(game.Alice).QueueYesNo(true);

        Permanent? created = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            created = Assert.Single(Tokens(game));
            Assert.Equal(tokenName, created.Name);
            Assert.Equal((power, toughness), created.PrintedPowerToughness);
            Assert.Equal(color switch { "R" => [ManaColor.Red], "W" => [ManaColor.White], _ => Array.Empty<ManaColor>() },
                created.GetEffectiveColors());
            Assert.Equal(flies, created.HasEffectiveKeyword("Flying"));
            Assert.Equal(name is Navy or Kavaron, created.CardTypes.Contains(CardType.Artifact));
            Assert.Equal(legendary, CurrentCharacteristics.HasSupertype(created, CardSupertype.Legendary));
            Assert.Equal(name switch
            {
                Geist => CardSubtype.Angel,
                Kari => CardSubtype.Monkey,
                Navy => CardSubtype.Construct,
                War => CardSubtype.Warrior,
                _ => CardSubtype.Robot,
            }, Assert.Single(created.GetEffectiveSubtypes()));
            Assert.True(created.IsTapped);
            Assert.Equal(name == War ? power + 1 : power, created.GetEffectivePower());
            Assert.False(Assert.IsType<Attack>(game.Game.Combat!.AttackOf(created)).Declared);
            Assert.Same(game.Alice, created.Owner);
            Assert.Same(game.Alice, created.Controller);
            Assert.Same(source, Assert.Single(Waiting(game)).Source);
            return PriorityAction.Pass;
        });
        var leavesAt = new List<(ZoneType Destination, StepStateType? Step)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (created is not null && ReferenceEquals(move.Card, created) && move.FromZone == ZoneType.Battlefield)
                leavesAt.Add((move.ToZone, game.Game.CurrentStep));
        });
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        Assert.NotNull(created);
        Assert.Equal((name is Geist or Kari ? ZoneType.Exile : ZoneType.Graveyard,
            name is Navy or War ? StepStateType.End : StepStateType.EndOfCombat), Assert.Single(leavesAt));
    }
}
