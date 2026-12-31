using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Exercises the printed host, defender, and recipients independently of the definition installed.</summary>
internal static class WatchedAttachmentPrintedGame
{
    private const string Enchanted = "Whenever enchanted creature attacks, ";
    private const string Equipped = "Whenever equipped creature attacks, ";
    private const string Vehicle = "When a Vehicle you control attacks, exile enchanted creature.";
    private const string OneCounter = "put a +1/+1 counter on it.";
    private const string FourCounters = "put four +1/+1 counters on it.";
    private const string DoubleCounters = "double the number of +1/+1 counters on it.";
    private const string BowDamage = "~ deals 1 damage to target creature defending player controls.";
    private const string HostDamage = "it deals 2 damage to any target.";
    private const string Tap = "tap target creature defending player controls.";
    private const string Hold = "it doesn't untap during its controller's next untap step.";
    private const string Scry = "you scry 2.";
    private const string Drain = "its controller loses 2 life and you gain 2 life.";
    private const string ForestPayment = "you may sacrifice a Forest. If you do, that creature gains trample until end of turn.";
    private const string Devotion = "it gets +X/+0 until end of turn, where X is your devotion to red.";

    internal static bool Knows(string line) => line == Vehicle
        || line.StartsWith(Enchanted, StringComparison.Ordinal) && Plays(line[Enchanted.Length..])
        || line.StartsWith(Equipped, StringComparison.Ordinal) && Plays(line[Equipped.Length..]);

    private static bool Plays(string words) => words is OneCounter or FourCounters or DoubleCounters or BowDamage
        or HostDamage or Tap or Hold or Scry or Drain or ForestPayment or Devotion || ChangesHost(words);

    private static bool ChangesHost(string words) => words.EndsWith(" until end of turn.", StringComparison.Ordinal)
        && (words.StartsWith("it gains ", StringComparison.Ordinal) || words.StartsWith("it gets ", StringComparison.Ordinal));

    private static bool IsAura(string line) => line == Vehicle || line.StartsWith(Enchanted, StringComparison.Ordinal);

    internal static Task PlayReading(TestGame game, string line, TriggeredAbilityDef? frame, bool sourceLeaves, bool doubled)
    {
        var you = game.Alice;
        return Play(game, you, line, host =>
        {
            var aura = IsAura(line);
            var fixture = aura
                ? CardDefinition.Enchantment("Fixture Aura", "").WithSubtype(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
                : CardDefinition.Artifact("Fixture Equipment", "").WithSubtype(CardSubtype.Equipment);
            if (frame is not null) fixture.WithAbility(frame);
            var source = game.Place(you, (Permanent)DefinitionBuild.Build(fixture.Build(), you));
            if (aura) source.AttachAura(host);
            return source;
        }, sourceLeaves, doubled);
    }

    internal static Task PlayCard(TestGame game, Table at, string card, string line) => Play(game, at.You, line,
        host => IsAura(line)
            ? AttachedCombatRestrictionInAGameTests.PlaceAura(game, at, card, host, textRoute: false)
            : at.Put(card));

    private static async Task Play(TestGame game, Player you, string line, Func<Permanent, Permanent> put,
        bool sourceLeaves = false, bool doubled = false)
    {
        var aura = IsAura(line);
        var foe = game.Players.Last(seat => seat != you);
        var host = Bear(game, aura ? foe : you);
        var source = put(host);
        if (!aura) source.AttachTo(host);
        var actor = line == Vehicle ? you : host.Controller!;
        var defender = game.Players.FirstOrDefault(seat => seat != actor && seat != you) ?? (actor == you ? foe : you);
        var attacker = line == Vehicle ? new WatchedCreatureFixtures.Creature(Type: CardSubtype.Vehicle).Place(game, actor) : host;
        var other = Bear(game, actor);
        var words = line[(line.IndexOf(", ", StringComparison.Ordinal) + 2)..];
        if (words == DoubleCounters) host.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var hits = game.Record<DamageDealtEvent>();
        var actions = game.Record<KeywordActionEvent>();
        var life = you.LifeTotal;
        var hostLife = host.Controller!.LifeTotal;
        var power = host.GetEffectivePower();
        var change = ChangesHost(words) ? TurnChangeWords.Of(words) : null;
        var checkHost = change?.Watch(host);
        var checkOther = change?.Watch(other);
        Permanent? target = null;
        if (words is BowDamage or HostDamage or Tap)
        {
            target = Bear(game, defender);
            game.Script(you).OtherTargets = request => request.LegalCandidates.Contains(target) ? [target] : [];
        }
        var forest = words == ForestPayment ? game.Place(you, "Forest") : null;
        if (forest is not null) game.Script(you).QueueYesNo(true);
        var red = 0;
        if (words == Devotion)
        {
            var redPermanent = new WatchedCreatureFixtures.Creature(Mana: "{R}{R}{R}");
            redPermanent.Place(game, you);
            redPermanent.Place(game, foe);
            red = 3 + (sourceLeaves ? 0 : source.CopiableManaCost.Red);
        }

        await Declare(game, actor, (attacker, defender), (other, defender));
        Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>(), trigger => trigger.Source == source);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        switch (words)
        {
            case OneCounter or FourCounters:
                Assert.Equal((words == OneCounter ? 1 : 4) * (doubled ? 2 : 1), host.Counters.Count(CounterType.PlusOnePlusOne));
                Assert.Equal(0, other.Counters.Count(CounterType.PlusOnePlusOne));
                break;
            case DoubleCounters:
                Assert.Equal(doubled && host.Controller == you ? 3 : 2, host.Counters.Count(CounterType.PlusOnePlusOne));
                Assert.Equal(0, other.Counters.Count(CounterType.PlusOnePlusOne));
                break;
            case BowDamage or HostDamage:
                var hit = Assert.Single(hits);
                Assert.Same(target, hit.TargetCard);
                Assert.Same(words == BowDamage ? source : host, hit.SourceCard);
                Assert.Equal(words == BowDamage ? 1 : 2, hit.Amount);
                break;
            case Tap:
                Assert.True(target!.IsTapped);
                break;
            case Hold:
                Assert.True(UntapStepRestrictions.ShouldSkipUntap(host, host.Controller!));
                Assert.False(UntapStepRestrictions.ShouldSkipUntap(other, actor));
                break;
            case Scry:
                var scry = Assert.Single(actions, action => action.Action == KeywordActionFamilies.Scry);
                Assert.Same(you, scry.Player);
                Assert.Equal(2, scry.Amount);
                break;
            case Drain:
                Assert.Equal(life + 2, you.LifeTotal);
                Assert.Equal(hostLife - 2, host.Controller!.LifeTotal);
                break;
            case ForestPayment:
                Assert.Equal(ZoneType.Graveyard, forest!.Zone);
                Assert.True(host.HasEffectiveKeyword("Trample"));
                Assert.False(other.HasEffectiveKeyword("Trample"));
                break;
            case Devotion:
                Assert.Equal(power + red, host.GetEffectivePower());
                break;
            case "exile enchanted creature.":
                Assert.Equal(ZoneType.Exile, host.Zone);
                Assert.Equal(ZoneType.Battlefield, other.Zone);
                break;
            default:
                Assert.NotNull(checkHost);
                Assert.NotNull(checkOther);
                checkHost(1);
                checkOther(0);
                break;
        }
    }
}
