using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StormAuraCopyInAGameTests
{
    private const string Aura = "Tempest Technique";

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AuraCopiesResolveAsTokensOnlyForTheirOwnLegalHosts(int seats, bool blink)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        var a = (Creature)game.Place(alice, "Hill Giant");
        var b = (Creature)game.Place(alice, "Graceblade Artisan");
        var theirs = game.Place(game.Bob, "Hill Giant");
        var oldB = b.Ref;

        await ScenarioKit.PutReplacement(game, alice, "Doubling Season");
        await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, alice, "Mishra's Bauble", "");
        await game.ResolveAsync();

        var copying = game.Record<SpellCopiedEvent>();
        var casts = game.Record<SpellCastEvent>();
        if (blink)
        {
            var flicker = game.Place(alice, "Flicker of Fate", ZoneType.Hand);
            game.AddMana(alice, "1W");
            game.Services.EventBus.Subscribe<SpellCopiedEvent>(_ =>
            {
                if (copying.Count == 2)
                    game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
                    {
                        game.Script(alice).QueueTargets([b]);
                        return new PriorityAction.CastSpell(flicker, []);
                    });
            });
        }

        var original = (Permanent)await ScenarioKit.Cast(game, alice, Aura, "3W", a);
        var betweenResolutions = new List<(ZoneType Zone, object? OriginalHost, Permanent[] Attachments)>();
        int? artisanPower = null;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is Spell { IsCopy: true } copy && ReferenceEquals(copy.Card, original)
                && copy.ChosenTargets.SingleOrDefault() is Permanent host)
            {
                betweenResolutions.Add((original.Zone, original.Enchanted, host.Attachments.ToArray()));
                if (host == b) artisanPower = b.Power;
            }
        });
        Assert.DoesNotContain(theirs, game.Script(alice).TargetRequestsSeen[^1].LegalCandidates);
        game.Script(alice).QueueTargets([]);
        game.Script(alice).QueueTargets([b]);
        await game.ResolveAsync();

        Assert.Equal(blink ? 1 : 2, betweenResolutions.Count);
        Assert.All(betweenResolutions, state =>
        {
            Assert.Equal(ZoneType.Stack, state.Zone);
            Assert.Null(state.OriginalHost);
            var attachment = Assert.Single(state.Attachments);
            Assert.True(attachment.IsToken);
            Assert.Equal(Aura, attachment.Name);
        });

        Assert.Equal(2, copying.Count);
        Assert.Single(casts, cast => cast.Spell.Card.Name == Aura);
        var copies = alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken && p.Name == Aura).ToArray();
        Assert.Equal(blink ? 1 : 2, copies.Length);
        Assert.Same(a, original.AttachedTo);
        Assert.Single(copies, copy => copy.AttachedTo == a);
        if (blink)
        {
            Assert.NotEqual(oldB, b.Ref);
            Assert.Null(artisanPower);
            Assert.Equal((2, 3), (b.Power, b.Toughness));
            Assert.Equal((9, 9), (a.Power, a.Toughness));
        }
        else
        {
            Assert.Single(copies, copy => copy.AttachedTo == b);
            Assert.Equal(6, artisanPower);
            Assert.Equal((8, 9), (b.Power, b.Toughness));
            Assert.Equal((11, 11), (a.Power, a.Toughness));
        }
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task AResolvedCopySurvivesWhenTheOriginalIsCounteredOrLosesItsTarget(int seats, bool counter)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var originalHost = game.Place(you, "Hill Giant");
        var copyHost = (Permanent)game.Place(you, "Grizzly Bears");
        var answer = game.Place(game.Bob, counter ? "Counterspell" : "Unsummon", ZoneType.Hand);
        game.AddMana(game.Bob, counter ? "UU" : "U");
        await ScenarioKit.Cast(game, you, "Mishra's Bauble", "");
        await game.ResolveAsync();

        var aura = (Permanent)await ScenarioKit.Cast(game, you, Aura, "3W", originalHost);
        var original = game.Services.Stack.Top;
        game.Script(you).QueueTargets([copyHost]);
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(item =>
        {
            if (item.StackObject is not Spell { IsCopy: true } copy || copy.Card != aura) return;
            game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.Script(game.Bob).QueueTargets([counter ? original! : originalHost]);
                return new PriorityAction.CastSpell(answer, []);
            });
        });

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, answer.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Null(aura.Enchanted);
        Assert.True(Assert.Single(copyHost.Attachments).IsToken);
        Assert.Equal(counter ? ZoneType.Battlefield : ZoneType.Hand, originalHost.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    public async Task FlurryCopiesAnAuraAndOnlyTheCopiesAttachUntilItResolves(int seats, bool withInstruction)
    {
        const string auraName = "Rancor";
        var overrides = withInstruction
            ? new Dictionary<string, CardDefinition>
            {
                [auraName] = CardDefinition.Enchantment(auraName, "{G}")
                    .WithSubtypes(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef(EnchantCreatureFamily.Host.Creature))
                    .Spell(static targets => targets.Target(TargetSpec.Creature()), new EffectDef.GainLife(new QuantityDef.Fixed(1))),
            }
            : null;
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: overrides);
        var you = game.Alice;
        game.SetTurn(you);
        var originalHost = (Permanent)game.Place(you, "Hill Giant");
        var firstHost = (Permanent)game.Place(you, "Grizzly Bears");
        var secondHost = (Permanent)game.Place(you, "Wind Drake");
        var copier = game.Place(you, "Shiko and Narset, Unified");
        await ScenarioKit.Cast(game, you, "Irenicus's Vile Duplication", "3U", copier);
        await game.ResolveAsync();

        var life = you.LifeTotal;
        var aura = (Permanent)await ScenarioKit.Cast(game, you, auraName, "G", originalHost);
        var copying = game.Record<SpellCopiedEvent>();
        var observed = new List<(ZoneType Zone, object? OriginalHost, Permanent[] Attached)>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(item =>
        {
            if (item.StackObject is Spell { IsCopy: true } copy && copy.Card.Name == auraName
                && copy.ChosenTargets.SingleOrDefault() is Permanent host)
                observed.Add((aura.Zone, aura.Enchanted, host.Attachments.ToArray()));
        });

        game.Script(you).QueueTargets([firstHost]);
        game.Script(you).QueueTargets([secondHost]);
        await game.ResolveAsync();

        Assert.Equal(2, copying.Count);
        Assert.Equal(2, observed.Count);
        Assert.All(observed, state =>
        {
            Assert.Equal(ZoneType.Stack, state.Zone);
            Assert.Null(state.OriginalHost);
            Assert.True(Assert.Single(state.Attached).IsToken);
        });
        Assert.Same(originalHost, aura.Enchanted);
        Assert.Same(firstHost, observed[0].Attached[0].Enchanted);
        Assert.Same(secondHost, observed[1].Attached[0].Enchanted);
        Assert.Equal(life + (withInstruction ? 3 : 0), you.LifeTotal);
    }

    [Fact]
    public async Task AFactoryAuraCarriesItsHostThroughReplacementAndAttachesDuringEntry()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        var aura = (Permanent)await ScenarioKit.Cast(game, you, "Rancor", "G", host);
        var onStack = aura.Timestamp;
        var replacing = new List<(object? PendingHost, object? LiveHost, Timestamp StackStamp)>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == aura && move.ToZone == ZoneType.Battlefield,
            (move, _) =>
            {
                replacing.Add(((move.AuraEntry as AuraEntry.Attached)?.Host?.Current, aura.Enchanted, aura.Timestamp));
                return move with { EntersTapped = true };
            }));
        var entered = new List<(object? Host, DateTime EventStamp)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == aura && move.ToZone == ZoneType.Battlefield)
                entered.Add((aura.Enchanted, move.Timestamp));
        });

        await game.ResolveAsync();

        var entry = Assert.Single(replacing);
        Assert.Same(host, entry.PendingHost);
        Assert.Null(entry.LiveHost);
        Assert.Equal(onStack, entry.StackStamp);
        var arrival = Assert.Single(entered);
        Assert.Same(host, arrival.Host);
        Assert.True(aura.IsTapped);
        // CR 613.7d/e. After the move event is prepared, the zone change and attachment each stamp the Aura once.
        Assert.Equal((arrival.EventStamp - LogicalClock.Epoch).Ticks + 2, aura.Timestamp.Order);

        var later = (Permanent)await ScenarioKit.Cast(game, you, "Rancor", "G", host);
        await game.ResolveAsync();
        Assert.Same(host, later.Enchanted);
        Assert.True(later.Timestamp > aura.Timestamp);
    }
}
