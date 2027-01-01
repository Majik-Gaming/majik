using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Effects;

public sealed class WatchedDamageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheRecipientSeesTheTotalAndTheSourceWatcherSeesEachDealer(bool preventFirst)
    {
        using var game = new TestGame();
        var bob = game.Bob;
        var alice = game.Alice;
        var victim = Install("Recipient", "Creature", "Whenever a source deals damage to this creature");
        var aura = Install("Attached Watcher", "Enchantment", "When enchanted creature is dealt damage");
        var repercussion = Install("Recipient Watcher", "Enchantment", "Whenever a creature is dealt damage");
        aura.AttachTo(victim);
        var first = game.Place(alice, new Creature("First dealer", "", 2, 2));
        var second = game.Place(alice, new Creature("Second dealer", "", 3, 3));
        if (preventFirst)
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (hit, _) => ReferenceEquals(hit.Source, first), (_, _) => null));

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(victim, 2, first);
            DamageFunnel.Deal(victim, 3, second);
        }

        var firings = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        Assert.Equal(preventFirst ? 3 : 5, victim.MarkedDamage);
        Assert.Equal(preventFirst ? 3 : 5, Assert.Single(firings, item => item.Source == aura).TriggeringAmount);
        Assert.Equal(preventFirst ? 3 : 5, Assert.Single(firings, item => item.Source == repercussion).TriggeringAmount);
        Assert.Equal(preventFirst ? new int?[] { 3 } : [2, 3],
            firings.Where(item => item.Source == victim).Select(item => item.TriggeringAmount));

        Permanent Install(string name, string type, string head)
        {
            var card = new CardEntity { Name = name, TypeLine = type };
            var grammar = Grammar.Engine.Start(card);
            var definition = type == "Creature" ? CardDefinition.Creature(name, "", 1, 8)
                : CardDefinition.Enchantment(name, "");
            if (grammar.Read<TriggerDef>(NodeKind.Trigger, new Phrase(head, card)) is { } trigger)
                definition.WithAbility(new TriggeredAbilityDef(trigger, new EffectDef.GainLife(new QuantityDef.Fixed(1))));
            return game.Place(type == "Creature" ? bob : alice, (Permanent)DefinitionBuild.Build(definition.Build(), alice));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void AllocationBaselineWithoutWatchers(int objects)
    {
        using var game = new TestGame();
        var dealer = game.Place(game.Alice, new Creature("Dealer", "", 1, 1));
        var recipients = Enumerable.Range(0, objects).Select(i =>
            game.Place(game.Bob, new Creature($"Recipient {i}", "", 1, 100))).ToArray();
        var triggers = game.Services.Triggers;
        Deal();
        var expected = StateFingerprint.Of(game.Players, game.Services.Stack, triggers.PendingCount);
        var samples = AllocationMeasurement.MeasureBytes(Deal, () =>
        {
            foreach (var recipient in recipients) recipient.ClearMarkedDamage();
        });

        Assert.Equal(expected, StateFingerprint.Of(game.Players, game.Services.Stack, triggers.PendingCount));
        Assert.False(triggers.HasWatchedDamage);
        Assert.All(recipients, recipient => Assert.Equal(1, recipient.MarkedDamage));
        output.WriteLine($"Objects: {objects}. Damage per object and pass: 1. Allocated bytes: {samples.RequireClean()}.");

        void Deal()
        {
            using var together = DamageFunnel.Simultaneously();
            foreach (var recipient in recipients) DamageFunnel.Deal(recipient, 1, dealer);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(20)]
    public void FortyDealersHaveTheSameBoardAndFiringsOnEachMeasurement(int watchers)
    {
        using var game = new TestGame();
        var dealers = Enumerable.Range(0, 40).Select(i => game.Place(game.Alice, new Creature($"Dealer {i}", "", 1, 1))).ToArray();
        var recipient = game.Place(game.Bob, new Creature("Recipient", "", 1, 100));
        for (var i = 0; i < watchers; i++)
        {
            var when = new TriggerDef.WatchedDamage(new(DamageSubjectKind.Any),
                new(DamageSubjectKind.Permanent), DamageFrequency.Recipient, Receiving: true);
            var definition = CardDefinition.Enchantment($"Watcher {i}", "")
                .WithAbility(new TriggeredAbilityDef(when, new EffectDef.GainLife(new QuantityDef.Fixed(1)))).Build();
            game.Place(game.Bob, (Permanent)DefinitionBuild.Build(definition, game.Bob));
        }
        var triggers = game.Services.Triggers;
        Deal();
        var expected = StateFingerprint.Of(game.Players, game.Services.Stack, triggers.PendingCount);
        var samples = AllocationMeasurement.MeasureBytes(Deal, () =>
        {
            recipient.ClearMarkedDamage();
            triggers.Withdraw(triggers.WaitingOrDelayed.ToArray());
        });
        Assert.Equal(expected, StateFingerprint.Of(game.Players, game.Services.Stack, triggers.PendingCount));
        Assert.Equal(40, recipient.MarkedDamage);
        Assert.Equal(watchers, triggers.PendingCount);
        Assert.All(triggers.WaitingOrDelayed.OfType<TriggeredAbility>(), firing => Assert.Equal(40, firing.TriggeringAmount));
        output.WriteLine($"Watchers: {watchers}. Dealers: 40. Allocated bytes: {samples.RequireClean()}.");

        void Deal()
        {
            using var together = DamageFunnel.Simultaneously();
            foreach (var dealer in dealers) DamageFunnel.Deal(recipient, 1, dealer, combat: true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(20)]
    public void FortyDealersMatchOnlyTheSelfWatchesOfTheirOwnSources(int watchers)
    {
        using var game = new TestGame(bob: new TestSeat(Life: 200));
        var when = new TriggerDef.WatchedDamage(new(DamageSubjectKind.Self, Self: "this creature"),
            new(DamageSubjectKind.Player, TriggerPlayer.AnOpponent), DamageFrequency.Pair);
        var dealers = new Permanent[40];
        for (var i = 0; i < dealers.Length; i++)
        {
            var definition = CardDefinition.Creature($"Dealer {i}", "", 1, 1);
            if (i < watchers) definition.WithAbility(new TriggeredAbilityDef(when, new EffectDef.Draw(QuantityDef.Of(1))));
            dealers[i] = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
        }
        var triggers = game.Services.Triggers;
        Deal();
        var fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, triggers.PendingCount);
        var samples = AllocationMeasurement.MeasureBytes(Deal, () =>
        {
            game.Bob.GainLife(40);
            triggers.Withdraw(triggers.WaitingOrDelayed.ToArray());
        });

        Assert.Equal(fingerprint, StateFingerprint.Of(game.Players, game.Services.Stack, triggers.PendingCount));
        Assert.Equal(160, game.Bob.LifeTotal);
        var queued = triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        Assert.Equal(dealers.Take(watchers), queued.Select(trigger => trigger.Source).Cast<Permanent>());
        Assert.All(queued, trigger =>
        {
            Assert.Same(game.Bob, trigger.TriggeringPlayer);
            Assert.Equal(1, trigger.TriggeringAmount);
        });
        output.WriteLine($"Dealers: {dealers.Length}. Self watches: {watchers}. Allocated bytes: {samples.RequireClean()}.");

        void Deal()
        {
            using var together = DamageFunnel.Simultaneously();
            foreach (var dealer in dealers) DamageFunnel.Deal(game.Bob, 1, dealer, combat: true);
        }
    }

    // CR 114.5, 120.7. Two emblems controlled by one player remain distinct sources.
    [Fact]
    public void EachEmblemTriggersForTheDamageItDealt()
    {
        using var game = new TestGame();
        var first = new Emblem(game.Alice, "First emblem", []);
        var second = new Emblem(game.Alice, "Second emblem", []);
        game.Alice.AddEmblem(first);
        game.Alice.AddEmblem(second);
        var when = new TriggerDef.WatchedDamage(new(DamageSubjectKind.Source, TriggerPlayer.You),
            new(DamageSubjectKind.Player, TriggerPlayer.AnOpponent), DamageFrequency.Pair);
        var definition = CardDefinition.Enchantment("Watcher", "")
            .WithAbility(new TriggeredAbilityDef(when, new EffectDef.GainLife(new QuantityDef.Fixed(1)))).Build();
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Bob, 2, first);
            DamageFunnel.Deal(game.Bob, 3, second);
        }

        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.Equal(new int?[] { 2, 3 }, game.Services.Triggers.WaitingOrDelayed
            .OfType<TriggeredAbility>().Select(trigger => trigger.TriggeringAmount));
    }
}
