using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CreateRoleSpellGame : BoardSpellGame
{
    private const string Joint = " Role token attached to ";
    internal override string Row => "create-role";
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

    // CR 303.4i and 111.2: the Role enters already attached, under the caster's control.
    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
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
