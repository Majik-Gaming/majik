using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Abilities;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfBecomesTargetEventGame : TriggerEventGame
{
    internal const string Friendly = "Whenever this creature becomes the target of a spell or ability you control for the first time each turn";
    internal const string Either = "Whenever this creature becomes the target of a spell or ability for the first time each turn";
    internal const string OpposingSpell = "Whenever this creature becomes the target of a spell an opponent controls";
    internal const string Unrestricted = "When this creature becomes the target of a spell or ability";
    internal const string AnySpell = "When this creature becomes the target of a spell";
    internal const string Enchanted = "When enchanted creature becomes the target of a spell or ability";
    internal const string EnchantedSpell = "When enchanted creature becomes the target of a spell";

    // The source's own event with the other endings cards print. Only printed lines are played on them, as for the watched.
    private const string ByOpponents = "Whenever this creature becomes the target of a spell or ability an opponent controls";
    private const string ByYourSpell = "Whenever this creature becomes the target of a spell you control";
    private const string ByAnAura = "Whenever this creature becomes the target of an Aura spell";
    private const string Whenever = "Whenever this creature becomes the target of a spell or ability";
    private static readonly string[] Own = [ByOpponents, ByYourSpell, ByAnAura, Whenever];

    // The watched heads as cards print them. Only printed lines are played on them: they stay out of the product.
    internal const string OpposingCreature = "Whenever a creature an opponent controls becomes the target of a spell or ability you control";
    private const string AnyCreature = "Whenever a creature becomes the target of a spell or ability";
    private const string Another = "Whenever another permanent you control becomes the target of a spell or ability an opponent controls";
    private const string Cleric = "Whenever a Cleric creature you control becomes the target of a spell or ability";
    private const string CreatureOrWalker =
        "Whenever a creature or planeswalker you control becomes the target of a spell or ability an opponent controls";
    private const string YouAndYours =
        "Whenever you and/or at least one permanent you control becomes the target of a spell or ability an opponent controls";
    private const string YourAbility = "Whenever a player or permanent becomes the target of an ability you control";
    private const string YourCreature = "Whenever a creature you control becomes the target of a spell or ability an opponent controls";
    private const string Wolf = "Whenever a Wolf or Werewolf you control becomes the target of an instant or sorcery spell";
    private const string Countered =
        "Whenever a creature you control with a +1/+1 counter on it becomes the target of a spell an opponent controls";
    private const string CounteredByAnything =
        "Whenever a creature you control with a +1/+1 counter on it becomes the target of a spell or ability an opponent controls";
    private const string YourPermanent =
        "Whenever a permanent you control becomes the target of a spell or ability an opponent controls";
    private const string YourCreatureBySpell = "Whenever a creature you control becomes the target of a spell";
    private const string YourCreatureByInstant = "Whenever a creature you control becomes the target of an instant or sorcery spell";
    private const string Dragon = "Whenever a Dragon you control becomes the target of a spell or ability an opponent controls";
    private const string Sliver = "Whenever a Sliver creature you control becomes the target of a spell or ability an opponent controls";

    private static readonly string[] Watched =
    [
        AnyCreature, Another, Cleric, CreatureOrWalker, YouAndYours, YourAbility, YourCreature, Wolf, Countered,
        CounteredByAnything, YourPermanent, YourCreatureBySpell, YourCreatureByInstant, Dragon,
        Sliver, OpposingCreature,
    ];

    internal static bool IsWatched(string head) => Watched.Contains(head, StringComparer.Ordinal);

    /// <summary>The creature type a head's noun asks for: the witness has it, and so does the source, so that "another" has
    /// a permanent of the noun to leave out.</summary>
    internal static CardSubtype[] SubtypesOf(string head) => head switch
    {
        Cleric => [CardSubtype.Cleric],
        Wolf => [CardSubtype.Wolf],
        Dragon => [CardSubtype.Dragon],
        Sliver => [CardSubtype.Sliver],
        _ => [],
    };

    /// <summary>The permanent the watched heads' spell or ability is aimed at, which is never the source.</summary>
    internal const string Witness = "Fixture Named";

    /// <summary>Whether "that creature" after this head is one permanent other than the source.</summary>
    internal static bool NamesCreature(string head) =>
        head is Enchanted or EnchantedSpell || head != YourAbility && Watched.Contains(head, StringComparer.Ordinal);

    /// <summary>The permanent the waiting firing names (CR 603.2).</summary>
    internal static Permanent Named(TestGame game, Permanent source) => Assert.IsAssignableFrom<Permanent>(
        Assert.Single(game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed).OfType<TriggeredAbility>()
            .Where(firing => firing.Source == source).Distinct()).TriggeringObject?.Card);

    internal override bool PlaysPrintedHead(string head) =>
        base.PlaysPrintedHead(head) || Own.Contains(head, StringComparer.Ordinal)
            || Watched.Contains(head, StringComparer.Ordinal);

    // CR 603.2: "that player" is whoever aimed; after "you control" that is you, whom a card names "you".
    internal override bool NamesPlayer(string head) =>
        head is YouAndYours or Either or OpposingSpell or Unrestricted or AnySpell or ByOpponents or ByAnAura or Whenever;

    internal override string Id => "self-becomes-target";
    internal override IReadOnlyList<string> Heads => [Friendly, Either, OpposingSpell, Unrestricted, AnySpell];
    internal override IReadOnlyList<string> HostedHeads => [Enchanted, EnchantedSpell];
    internal override bool ItNamesSource => true;
    internal override bool ItNamesSourceFor(string head) => !NamesCreature(head);

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        head is Enchanted or EnchantedSpell && words.StartsWith("tap enchanted ", StringComparison.Ordinal)
            ? "CR 303.4f: tapping the Aura's host is proved as the Aura enters." : null;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        if (Watched.Contains(head, StringComparer.Ordinal))
        {
            await CauseWatched(game, you, head, watch);
            return;
        }
        if (Own.Contains(head, StringComparer.Ordinal))
        {
            await CauseOwn(game, you, source, head, watch);
            return;
        }

        var actor = head == Friendly ? you : game.Players.Last(seat => seat != you);
        var target = source;
        if (head is Enchanted or EnchantedSpell)
        {
            target = source.AttachedTo ?? Creature(game, actor);
            if (source.AttachedTo is null) source.AttachTo(target);
        }
        var spell = Hold(game, actor, targetSpec: TargetSpec.Permanent());
        await AimAt(game, actor, spell, target);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
        // "For the first time each turn": the next aim of the same turn fires nothing (CR 603.2).
        if (head is not (Friendly or Either) || !source.IsPresentOnBattlefield) return;
        var again = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(you).OtherTargets = request => [.. request.LegalCandidates.Take(Math.Max(request.MinTargets, 1))];
        await AimAt(game, actor, Hold(game, actor, targetSpec: TargetSpec.Permanent()), target);
        // Before it resolves, so that a wrong reading fails here and not at a question nobody answers.
        Assert.DoesNotContain(again, e => ReferenceEquals(e.Ability.Source, source) && e.TriggeringEvent is TargetsChosenEvent);
        await game.ResolveAsync();
    }

    private static async Task CauseOwn(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foe = game.Players.Last(seat => seat != you);
        var actor = head == ByYourSpell ? you : foe;
        // First one aim the head's words leave out: it must not fire (CR 603.2).
        if (head != Whenever)
        {
            var other = head == ByOpponents ? you : head == ByYourSpell ? foe : actor;
            var fired = game.Record<TriggeredAbilityTriggeredEvent>();
            await AimAt(game, other, Hold(game, other, targetSpec: TargetSpec.Permanent()), source);
            await game.ResolveAsync();
            // A card's own cast trigger is another matter: only a firing for the targeting counts.
            Assert.DoesNotContain(fired, e => ReferenceEquals(e.Ability.Source, source) && e.TriggeringEvent is TargetsChosenEvent);
        }

        Card spell;
        if (head == ByAnAura)
        {
            // An Aura spell is cast at sorcery speed (CR 303.1), so in its caster's turn.
            game.SetTurn(actor);
            spell = game.Place(actor, "Pacifism", ZoneType.Hand);
            game.AddMana(actor, "1W");
        }
        else
            spell = Hold(game, actor, targetSpec: TargetSpec.Permanent());

        await AimAt(game, actor, spell, source);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }

    private static async Task AimAt(TestGame game, Player actor, Card spell, Permanent target)
    {
        game.Script(actor).QueueNextTargets([target]);
        Assert.True(await game.ActAsync(actor, new PriorityAction.CastSpell(spell, [])));
    }

    private static async Task CauseWatched(TestGame game, Player you, string head, Func<Action<int>> watch)
    {
        var foe = game.Players.Last(seat => seat != you);
        var witness = Matching(game, head == OpposingCreature ? foe : you, head, Witness, SubtypesOf(head));

        if (head == YourAbility)
        {
            var icy = (Permanent)game.Place(you, "Icy Manipulator");
            game.AddMana(you, "1");
            Assert.True(await game.ActivateAsync(you, icy.Abilities.OfType<IActivatedAbility>().Single(), [witness]));
        }
        else
        {
            var actor = head == OpposingCreature ? you : foe;
            var spell = Hold(game, actor, targetSpec: TargetSpec.Permanent());
            game.Script(actor).QueueNextTargets([witness]);
            Assert.True(await game.ActAsync(actor, new PriorityAction.CastSpell(spell, [])));
        }
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }

    private static Permanent Matching(TestGame game, Player owner, string head, string name, params CardSubtype[] subtypes)
    {
        var definition = CardDefinition.Creature(name, "", 1, 4);
        if (subtypes.Length > 0) definition.WithSubtypes(subtypes);
        var made = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner));
        if (head is Countered or CounteredByAnything) made.Counters.Add(CounterType.PlusOnePlusOne, 1);
        return made;
    }

    private enum With { Instant, Aura, Ability }

    /// <summary>One more aim for each word of a printed watched head, and one for "only once each turn": whether the source
    /// fires for it (CR 603.2). The words are read here from the head itself, not from the ability under test.</summary>
    internal async Task Probe(TestGame game, Player you, Permanent source, string head, string words, bool limited)
    {
        // The instruction was checked on the first firing. Later ones only fire: a "may" is declined and any target will do.
        var may = words.StartsWith(TriggerProductGame.May, StringComparison.Ordinal);
        game.Script(you).OtherTargets = request => [.. request.LegalCandidates.Take(Math.Max(request.MinTargets, 1))];
        const string becomes = " becomes the target of ";
        var at = head.IndexOf(becomes, StringComparison.Ordinal);
        var noun = head["Whenever ".Length..at];
        var of = head[(at + becomes.Length)..];
        var abilities = of.Contains("ability", StringComparison.Ordinal);
        var spells = of.Contains("spell", StringComparison.Ordinal);
        var instantsOnly = of.Contains("instant or sorcery", StringComparison.Ordinal);
        var byYou = !of.EndsWith("an opponent controls", StringComparison.Ordinal);
        var byOpponents = !of.EndsWith("you control", StringComparison.Ordinal);
        var another = noun.StartsWith("another ", StringComparison.Ordinal);
        var theirsToo = !noun.Contains("you control", StringComparison.Ordinal)
            && !noun.StartsWith("you ", StringComparison.Ordinal);
        var anyPermanent = noun.Contains("permanent", StringComparison.Ordinal);
        var yourPlayer = noun.StartsWith("you and/or ", StringComparison.Ordinal)
            || noun.StartsWith("a player or ", StringComparison.Ordinal);
        var otherPlayer = noun.StartsWith("a player or ", StringComparison.Ordinal);
        var walkers = anyPermanent || noun.Contains("planeswalker", StringComparison.Ordinal);
        var subtypes = SubtypesOf(head);
        var countered = head is Countered or CounteredByAnything;

        var foe = game.Players.Last(seat => seat != you);
        var main = head is YourAbility or OpposingCreature ? you : foe;
        var how = head == YourAbility ? With.Ability : With.Instant;
        bool Fires(Player actor, With with) => (actor == you ? byYou : byOpponents)
            && (with == With.Ability ? abilities : spells && (with == With.Instant || !instantsOnly));

        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        var turn = 1;
        async Task Aim(Player actor, With with, object target, bool expected, string what, bool sameTurn = false)
        {
            foreach (var seat in game.Players)
            {
                seat.LifeTotal = 20;
                game.Place(seat, "Forest", ZoneType.Library);
            }

            if (!sameTurn) game.SetTurn(actor, turn: ++turn);
            // Queued for a firing that is not expected too, so that a wrong reading fails the count and not the prompt.
            if (may) game.Script(you).QueueYesNo(false);
            var before = fired.Count(e => ReferenceEquals(e.Ability.Source, source));
            if (with == With.Ability)
            {
                // The Icy taps a permanent; the Rod is what can be aimed at a player.
                var tool = (Permanent)game.Place(actor, target is Player ? "Rod of Ruin" : "Icy Manipulator");
                game.AddMana(actor, target is Player ? "3" : "1");
                Assert.True(await game.ActivateAsync(actor, tool.Abilities.OfType<IActivatedAbility>().Single(), [target]),
                    $"{head}: {what}");
            }
            else
            {
                var spell = with == With.Aura ? game.Place(actor, "Pacifism", ZoneType.Hand)
                    : Hold(game, actor, targetSpec: target is Player ? TargetSpec.AnyTarget() : TargetSpec.Permanent());
                if (with == With.Aura) game.AddMana(actor, "1W");
                game.Script(actor).QueueNextTargets([target]);
                Assert.True(await game.ActAsync(actor, new PriorityAction.CastSpell(spell, [])), $"{head}: {what}");
            }

            await game.ResolveAsync();
            var count = fired.Count(e => ReferenceEquals(e.Ability.Source, source)) - before;
            Assert.True(count == (expected ? 1 : 0), $"{head}: {what} fired {count} times");
        }

        Permanent Fresh(Player owner) => Matching(game, owner, head, "Fixture Match", subtypes);

        // Still in the turn of the first aim.
        var targetSeat = head == OpposingCreature ? foe : you;
        await Aim(main, how, Fresh(targetSeat), !limited, "a second aim in one turn", sameTurn: true);
        foreach (var actor in new[] { foe, you })
            foreach (var with in new[] { With.Instant, With.Aura, With.Ability })
                await Aim(actor, with, Fresh(targetSeat), Fires(actor, with), $"{with} of {(actor == you ? "yours" : "theirs")}");
        await Aim(main, how, Fresh(head == OpposingCreature ? you : foe), theirsToo && head != OpposingCreature,
            "the other controller's permanent");
        await Aim(main, how, game.Place(you, "Forest"), anyPermanent, "a land");
        if (subtypes.Length > 0)
            await Aim(main, how, Matching(game, you, head, "Fixture Typeless"), false, "a creature of no such type");
        if (head == Wolf)
            await Aim(main, how, Matching(game, you, head, "Fixture Werewolf", CardSubtype.Werewolf), true, "a Werewolf");
        if (countered)
            await Aim(main, how, Creature(game, you), false, "a creature with no counter");
        if (how != With.Ability)
        {
            var walker = (Permanent)game.Place(you, "Jace Beleren");
            walker.Counters.Add(CounterType.Loyalty, 3);
            await Aim(main, how, walker, walkers, "a planeswalker");
        }

        await Aim(main, how, you, yourPlayer, "you");
        await Aim(main, how, foe, otherPlayer, "another player");
        // Last: the instruction may take the source with it.
        if (!source.IsPresentOnBattlefield) return;
        if (countered) source.Counters.Add(CounterType.PlusOnePlusOne, 1);
        // A watcher that is not of the noun, an enchantment that watches creatures, is not one of them (CR 109.2).
        var ofTheNoun = anyPermanent || source.IsEffectivelyCreature()
            && (subtypes.Length == 0 || subtypes.Any(source.HasSubtype)
                || head == Wolf && source.HasSubtype(CardSubtype.Werewolf));
        await Aim(main, how, source, ofTheNoun && !another && head != OpposingCreature, "the source itself");
    }

    internal static Card Hold(TestGame game, Player owner, bool uncounterable = false, bool twice = false,
        TargetSpec? targetSpec = null)
    {
        var target = targetSpec ?? TargetSpec.AnyTarget();
        var targets = twice ? Seq.Of(target, target) : Seq.Of(target);
        var definition = CardDefinition.Instant("Fixture Targeting Spell", "{0}").WithSpell(
            new SpellDef(targets, new EffectDef.GainLife(QuantityDef.Of(0))));
        if (uncounterable) definition.WithKeyword(KeywordMarkers.Uncounterable);
        return game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner), ZoneType.Hand);
    }
}
