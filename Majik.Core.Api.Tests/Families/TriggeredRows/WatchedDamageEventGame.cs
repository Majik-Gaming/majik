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
    private const string AuraHurtWhenever = "Whenever enchanted creature is dealt damage";
    private const string AuraHurtOrTapped = "When enchanted creature becomes tapped or is dealt damage";
    private const string AnyCreatureHurt = "Whenever a creature is dealt damage";
    private const string CreatureHitsYou = "Whenever a creature deals damage to you";
    private const string SourceHitsSelf = "Whenever a source deals damage to this creature";
    private const string NoncreatureDealt = "Whenever a noncreature source you control deals damage";
    private const string SourceHitsForFive = "Whenever a source you control deals 5 or more damage to a player";
    private const string OpponentsHurt = "Whenever one or more opponents are dealt noncombat damage";

    internal override string Id => "watched-damage";
    internal override IReadOnlyList<string> Heads => [CreatureHurt, CreatureDealt, PlayerHurt, SourceHit];
    internal override IReadOnlyList<string> HostedHeads => [AuraHurt, AuraDealt];

    internal override bool PlaysPrintedHead(string head) => head is AuraHurtWhenever or AuraHurtOrTapped
        or AnyCreatureHurt or CreatureHitsYou or SourceHitsSelf or NoncreatureDealt or SourceHitsForFive or OpponentsHurt
        || base.PlaysPrintedHead(head);

    internal override bool NamesPlayer(string head) => head is PlayerHurt or SourceHit or SourceHitsForFive or CreatureHitsYou;
    internal override string? NoCombatDamageAmount(string head) => head == CreatureDealt
        ? null : base.NoCombatDamageAmount(head);
    internal override string? NoDamageAmount(string head) => null;
    internal override string? CannotChangeSource => "CR 201.5: a damage occurrence identifies the dealer or recipient.";

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Players.Last(seat => seat != you);
        var dealerOwner = head == CreatureHitsYou ? opponent : you;
        var dealer = head == NoncreatureDealt
            ? (Permanent)game.Place(dealerOwner, DefinitionBuild.Build(CardDefinition.Artifact("Damage dealer", "").Build(), dealerOwner))
            : game.Place(dealerOwner, new Creature("Damage dealer", "", 1, 9));
        var recipient = head == SourceHitsSelf ? source : game.Place(opponent, new Creature("Damage recipient", "", 1, 9));
        var combat = head == CreatureDealt;
        if (head == AuraDealt) source.AttachTo(dealer);
        if (head is AuraHurt or AuraHurtWhenever or AuraHurtOrTapped) source.AttachTo(recipient);
        object hurt = head == CreatureHitsYou ? you : NamesPlayer(head) || head == OpponentsHurt ? opponent : recipient;
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(hurt, 2, dealer, combat);
            DamageFunnel.Deal(hurt, 3, dealer, combat);
        }
        if (head is PlayerHurt or SourceHit or OpponentsHurt) DamageFunnel.Deal(opponent, 1, dealer, combat: true);
        if (head == CreatureDealt) DamageFunnel.Deal(recipient, 1, dealer);
        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>(), item => item.Source == source);
        Assert.Equal(5, firing.TriggeringAmount);
        var check = watch();
        await game.ResolveAsync();
        check(1);
    }
}
