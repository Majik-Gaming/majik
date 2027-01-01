using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CreateRoleSpellGame : BoardSpellGame
{
    internal const string Partition = "create-role";
    private const string Joint = " Role token attached to ";
    internal override string Row => Partition;
    internal override string Words => "create a Young Hero Role token attached to up to one target creature you control";
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords =>
    [
        "create a Wicked Role token attached to up to one target creature you control",
        "create a Young Hero Role token attached to target creature you control",
        "create a Young Hero Role token attached to up to one target creature",
    ];

    internal override Task PlayCard(string name, Variant variant, int seats = 2) =>
        variant == Variant.Plain && RoleAndIncubateInstructionInAGameTests.HasComposedRole(name)
            ? RoleAndIncubateInstructionInAGameTests.PlaySpell(name, seats)
            : base.PlayCard(name, variant, seats);

    internal override Board ArrangeFixture(Scene scene, string words)
    {
        var board = base.ArrangeFixture(scene, words);
        var minimum = words.Contains("up to one", StringComparison.Ordinal) ? 0 : 1;
        return board with
        {
            Then = () =>
            {
                var request = Assert.Single(scene.Game.Script(scene.You).TargetRequestsSeen);
                Assert.Equal((minimum, 1), (request.MinTargets, request.MaxTargets));
                return Task.CompletedTask;
            },
        };
    }

    // CR 303.4i and 111.2: the Role enters already attached, under the caster's control.
    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        foreach (var caster in casters)
            game.Script(caster).OtherDeclarativeYesNoAnswer = _ => false;
        var split = words.IndexOf(Joint, StringComparison.Ordinal);
        var role = words["create a ".Length..split];
        var restricted = words.EndsWith("you control", StringComparison.Ordinal);
        var host = (Permanent)Put(game, casters[0], "Grizzly Bears");
        var other = Put(game, foe, "Hill Giant");
        var owners = new List<Player?>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true } token
                && token.AttachedTo == host && token.Name == role) owners.Add(token.Owner);
        });
        string Show(IEnumerable<Player?> players) => string.Join("|", players.Select(seat => seat?.Id).Order());
        return new(() => Show(owners), Show(casters.Where(seat => !restricted || seat == host.Controller)))
        {
            Slots = [new TargetSlot([host], restricted ? [host] : [host, other])],
        };
    }
}

[Trait("Category", "Guard")]
public sealed class CreateRoleSpellProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = CreateRoleSpellGame.Partition;
    private const string Spell = "Witch's Mark";
    private static readonly BoardSpellGame Game = new CreateRoleSpellGame();

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task ASpellCreatesThePrintedRoleAlreadyAttached() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task TheRoleBelongsToTheCasterOfSomeoneElsesSpell() => Game.Play(Spell, Variant.ControlChange, 2);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task TheCasterGetsTheRoleAtThreeSeats() => Game.Play(Spell, Variant.ThreeSeats, 3);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task TheCopyRechecksTheCreaturesController() => Game.Play(Spell, Variant.Copy, 2);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task ACounteredSpellCanBeCastAgain() => Game.CounteredThenCastAgain(Spell, Variant.Plain);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task TheRoleIsCreatedWhenTheSpellGoesToExile() => Game.Play(Spell, Variant.Plain, 2, restInPeace: true);
}
