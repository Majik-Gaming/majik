using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WatchedDamageEventGame : TriggerEventGame
{
    internal const string CreatureHurt = "Whenever a creature an opponent controls is dealt damage";
    internal const string CreatureDealt = "Whenever a creature you control deals combat damage";
    internal const string PlayerHurt = "Whenever an opponent is dealt noncombat damage";
    internal const string SourceHit = "Whenever a source you control deals noncombat damage to an opponent";
    internal const string AuraHurt = "When enchanted creature is dealt damage";
    internal const string AuraDealt = "Whenever enchanted creature deals damage";

    internal override string Id => "watched-damage";
    internal override IReadOnlyList<string> Heads => [CreatureHurt, CreatureDealt, PlayerHurt, SourceHit];
    internal override IReadOnlyList<string> HostedHeads => [AuraHurt, AuraDealt];

    internal override bool NamesPlayer(string head) => head is PlayerHurt or SourceHit;
    internal override string? NoCombatDamageAmount(string head) => head == CreatureDealt
        ? null : base.NoCombatDamageAmount(head);
    internal override string? NoDamageAmount(string head) => null;
    internal override string? CannotChangeSource => "CR 201.5: a damage occurrence identifies the dealer or recipient.";

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Players.Last(seat => seat != you);
        var dealer = game.Place(you, new Creature("Damage dealer", "", 1, 9));
        var recipient = game.Place(opponent, new Creature("Damage recipient", "", 1, 9));
        var combat = head == CreatureDealt;
        if (head is AuraHurt or AuraDealt) source.AttachTo(head == AuraHurt ? recipient : dealer);
        object hurt = NamesPlayer(head) ? opponent : recipient;
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(hurt, 2, dealer, combat);
            DamageFunnel.Deal(hurt, 3, dealer, combat);
        }
        if (head is PlayerHurt or SourceHit) DamageFunnel.Deal(opponent, 1, dealer, combat: true);
        if (head == CreatureDealt) DamageFunnel.Deal(recipient, 1, dealer);
        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>(), item => item.Source == source);
        Assert.Equal(5, firing.TriggeringAmount);
        var check = watch();
        await game.ResolveAsync();
        check(1);
    }
}
