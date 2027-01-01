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
    internal const string CreatureHurt = "Whenever a creature an opponent controls is dealt combat damage";
    internal const string CreatureDealt = "Whenever a creature you control deals combat damage";
    internal const string PlayerHurt = "Whenever an opponent is dealt combat damage";
    internal const string SourceHit = "Whenever a source an opponent controls deals noncombat damage to an opponent";
    internal const string AuraHurt = "When enchanted creature is dealt damage";
    internal const string AuraDealt = "Whenever enchanted creature deals damage";
    private const string AuraHurtWhenever = "Whenever enchanted creature is dealt damage";
    private const string AuraHurtOrTapped = "When enchanted creature becomes tapped or is dealt damage";
    internal const string SelfHitsPlayer = "Whenever this creature deals damage to a player";
    private const string AnyCreatureHurt = "Whenever a creature is dealt damage";
    private const string CreatureHitsYou = "Whenever a creature deals damage to you";
    private const string SourceHitsSelf = "Whenever a source deals damage to this creature";
    private const string NoncreatureDealt = "Whenever a noncreature source you control deals damage";
    private const string SourceHitsForFive = "Whenever a source you control deals 5 or more damage to a player";
    private const string OpponentsHurt = "Whenever one or more opponents are dealt noncombat damage";

    internal override string Id => "watched-damage";

    // The product measures one instruction. A combat hit or an opposing source keeps the fixture's
    // noncombat instruction from producing another match (CR 603.2). Printed cards have their own boards.
    internal override IReadOnlyList<string> Heads => [CreatureHurt, CreatureDealt, PlayerHurt, SourceHit];
    internal override IReadOnlyList<string> HostedHeads => [AuraHurt, AuraDealt];

    internal override bool PlaysPrintedHead(string head) => head is AuraHurtWhenever or AuraHurtOrTapped
        or SelfHitsPlayer or AnyCreatureHurt or CreatureHitsYou or SourceHitsSelf or NoncreatureDealt or SourceHitsForFive or OpponentsHurt
        || base.PlaysPrintedHead(head);

    internal override bool NamesPlayer(string head) => head is PlayerHurt or SourceHit or SourceHitsForFive or CreatureHitsYou or SelfHitsPlayer;
    internal static bool NamesCreature(string head) => head is CreatureHurt or CreatureDealt;
    internal static Permanent NamedCreature(TestGame game, Permanent source) =>
        Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Services.Triggers.WaitingOrDelayed
            .OfType<TriggeredAbility>(), firing => firing.Source == source).TriggeringObject?.Card);

    internal override string? NoCombatDamageAmount(string head) => head is CreatureDealt or CreatureHurt or PlayerHurt
        ? null : base.NoCombatDamageAmount(head);
    internal override string? NoDamageAmount(string head) => null;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        head == PlayerHurt && then is DamageInstructionGame && words.EndsWith("that player controls", StringComparison.Ordinal)
            ? "CR 120.7, 603.2: this recipient event supplies the damaged player and total, without identifying one dealer as it."
            : words.StartsWith("tap enchanted ", StringComparison.Ordinal)
            ? "CR 603.2, 608.2h: a damage occurrence supplies its original participant, without supplying the Aura's current host."
            : null;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Players.Last(seat => seat != you);
        var dealerOwner = head is CreatureHitsYou or SourceHit ? opponent : you;
        var dealer = head == SelfHitsPlayer ? source : head == NoncreatureDealt
            ? (Permanent)game.Place(dealerOwner, DefinitionBuild.Build(CardDefinition.Artifact("Damage dealer", "").Build(), dealerOwner))
            : game.Place(dealerOwner, new Creature("Fixture Grunt", "", 1, 9));
        var recipient = head == SourceHitsSelf ? source : game.Place(opponent, new Creature("Fixture Grunt", "", 1, 9));
        var combat = head is CreatureDealt or CreatureHurt or PlayerHurt;
        if (head == AuraDealt) source.AttachTo(dealer);
        if (head is AuraHurt or AuraHurtWhenever or AuraHurtOrTapped) source.AttachTo(recipient);
        object hurt = head == CreatureHitsYou ? you : NamesPlayer(head) || head == OpponentsHurt ? opponent : recipient;
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(hurt, 2, dealer, combat);
            DamageFunnel.Deal(hurt, 3, dealer, combat);
        }
        if (combat || head is SourceHit or OpponentsHurt) DamageFunnel.Deal(hurt, 1, dealer, !combat);
        if (head == SourceHit) DamageFunnel.Deal(hurt, 1, source);
        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>(), item => item.Source == source);
        Assert.Equal(5, firing.TriggeringAmount);
        var check = watch();
        await game.ResolveAsync();
        check(1);
    }
}
