using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Api;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(StaticDamagePreventionFamily.FamilyName)]
public sealed class DamageBLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Plays(CardEntity card, PrintedLine line) => FrameOf(card.Name) is not null;
    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);
    private static WholeLineFamily Family => FamilyRegistry.LineFamily(StaticDamagePreventionFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task PreventsTheNamedDamageInAGame(string name) => Play(name);

    private static async Task Play(string name)
    {
        using var game = Table.New(deck: ["Forest", "Mountain"]);
        using var scope = game.Game.EnterScope();
        Assert.Empty(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, game.Players.Count));
        var owner = game.Alice;
        var foe = game.Players[^1];
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = Assert.Single(PrintedLines.Of(printed).Select(line => Family.Read(printed, line.Text)).OfType<LineReading>());
        var frame = Assert.IsType<StaticDamagePreventionDef>(Assert.Single(Family.Define(reading)!));
        var shield = (Permanent)game.Place(owner, name);
        var host = (Permanent)game.Place(foe, "Hill Giant");
        if (frame.Which.From.Kind == DamageEndpointKind.Attached || frame.Which.To.Kind == DamageEndpointKind.Attached)
            shield.AttachTo(host);
        if (frame.Condition is { } condition) ConditionArrangement.Satisfy(game, owner, shield, condition.AsFilter());

        var which = frame.Which;
        var combat = which.Kind == DamageKind.Combat;
        var amount = frame.MaximumDamage ?? 3;
        var expected = frame.Prevent switch
        {
            StandingPrevention.All => 0,
            StandingPrevention.UpTo => Math.Max(0, amount - frame.Amount),
            StandingPrevention.AllBut => Math.Min(amount, frame.Amount),
            _ => throw new ArgumentOutOfRangeException(nameof(frame)),
        };
        if (which.From.Kind is DamageEndpointKind.Spell or DamageEndpointKind.SpellTargetingSelf)
        {
            var target = which.From.Kind == DamageEndpointKind.SpellTargetingSelf ? (object)shield : owner;
            var hits = game.Record<Majik.Core.Domain.DomainEvents.DamageDealtEvent>();
            await ScenarioKit.Cast(game, foe, "Lightning Bolt", "R", target);
            await game.ResolveAsync();
            Assert.Equal(expected, hits.Sum(hit => hit.Amount));
            return;
        }

        var colored = which.Relation == DamagePairRelation.DifferentAndShareColor ? ObjectFilter.Is(ManaColor.Red) : ObjectFilter.Any;
        var dealer = From(which.From);
        var recipient = To(which.To);
        Check(which.EitherEnd ? Fixture(DamageEndpoint.Any, foe) : dealer, recipient);
        if (which.EitherEnd) Check(From(which.From), foe);
        if (which.To.Kind == DamageEndpointKind.YouAndFiltered)
            Check(dealer, Fixture(which.To, owner));

        Assert.All(game.Players.Where(seat => seat != owner && seat != foe), seat => Assert.Equal(20, seat.LifeTotal));

        void Check(Permanent source, object target)
        {
            if (which.From.Kind == DamageEndpointKind.BlockingSelf)
            {
                LiveAttack.Declare(owner, foe, shield);
                LiveAttack.Block(source, shield);
            }
            else if (which.From.Kind == DamageEndpointKind.BlockedBySelf)
            {
                LiveAttack.Declare(foe, owner, source);
                LiveAttack.Block(shield, source);
            }
            else if (target is Permanent attacker && which.To.Filter is { } filter && AsksAttacking(filter))
                LiveAttack.Declare(attacker.Controller!, foe, attacker);

            Assert.Equal(expected, DamageFunnel.Deal(target, amount, source, combat: combat));
            if (frame.MaximumDamage is { } threshold && threshold < int.MaxValue)
                Assert.Equal(threshold + 1, DamageFunnel.Deal(target, threshold + 1, source, combat: combat));
        }

        Permanent From(DamageEndpoint from) => from.Kind switch
        {
            DamageEndpointKind.Self => shield,
            DamageEndpointKind.Attached => host,
            _ => Fixture(from, DefaultController(from.Filter, foe)),
        };

        object To(DamageEndpoint to) => to.Kind switch
        {
            DamageEndpointKind.Self => shield,
            DamageEndpointKind.Attached => host,
            DamageEndpointKind.You or DamageEndpointKind.YouAndFiltered => owner,
            DamageEndpointKind.Any => foe,
            _ => Fixture(to, owner),
        };

        Permanent Fixture(DamageEndpoint endpoint, Player controller)
        {
            var filter = endpoint.Filter ?? ObjectFilter.Any;
            if (HasEnchanted(filter))
            {
                var bearer = (Permanent)game.Place(controller, "Hill Giant");
                ((Permanent)game.Place(controller, "Holy Strength")).AttachTo(bearer);
                return bearer;
            }
            if (filter == ObjectFilter.Is(Majik.Core.Cards.Types.CardSubtype.Desert))
                return (Permanent)game.Place(controller, "Desert");
            return ConditionArrangement.Make(game, controller, filter & colored);
        }

        Player DefaultController(ObjectFilter? filter, Player fallback) => filter switch
        {
            ObjectFilter.ControlledByYou => owner,
            ObjectFilter.ControlledByAnOpponent => owner, // Make arranges this filter relative to the given player.
            ObjectFilter.And(var left, var right) => DefaultController(left, DefaultController(right, fallback)),
            _ => fallback,
        };
    }

    private static StaticDamagePreventionDef? FrameOf(string name) => NamedCardFactory.DeclaredDefinitionOf(name)?
        .Faces.SelectMany(face => face.Abilities).OfType<StaticDamagePreventionDef>().SingleOrDefault();

    private static bool AsksAttacking(ObjectFilter filter) => filter switch
    {
        ObjectFilter.IsAttackingNow => true,
        ObjectFilter.And(var left, var right) => AsksAttacking(left) || AsksAttacking(right),
        _ => false,
    };

    private static bool HasEnchanted(ObjectFilter filter) => filter switch
    {
        ObjectFilter.WithAttached => true,
        ObjectFilter.And(var left, var right) => HasEnchanted(left) || HasEnchanted(right),
        _ => false,
    };
}
