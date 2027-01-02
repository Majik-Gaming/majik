using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Two qualifying casts, one nonmatching spell and, where restricted, one cast by the wrong seat (CR 603.2).</summary>
internal sealed class YourCastEventGame : TriggerEventGame
{
    internal override string Id => "your-cast";

    internal override bool NamesPlayer(string head) => !NormalHead(head).StartsWith("Whenever you cast ", StringComparison.Ordinal);

    private static string NormalHead(string head) => head.StartsWith("When ", StringComparison.Ordinal)
        ? "Whenever " + head["When ".Length..] : head;

    private const string OpponentNoncreature = "Whenever an opponent casts a noncreature spell";

    internal const string PlayerCastsArtifact = "Whenever a player casts an artifact spell";

    internal const string TargetsOpposingCreature = "Whenever you cast a spell that targets a creature you don't control";
    private const string BothColors = "Whenever you cast a spell that's both ";
    private static readonly IReadOnlyDictionary<string, string> Hybrid = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["red and white"] = "{R/W}", ["white and black"] = "{W/B}", ["blue and red"] = "{U/R}",
        ["green and blue"] = "{G/U}", ["black and green"] = "{B/G}",
    };

    private const string TargetsSource = "Whenever you cast a spell that targets this creature";

    internal override bool PlaysPrintedHead(string head) =>
        head is OpponentNoncreature or TargetsOpposingCreature or TargetsSource or "Whenever a player casts a spell"
        || head.StartsWith(BothColors, StringComparison.Ordinal) && Hybrid.ContainsKey(head[BothColors.Length..])
        || base.PlaysPrintedHead(head);

    internal static bool CountsSpellTargets(string head) => head == CastWithTargetsInAGameTests.Head;

    // An Aura spell has a target of its own, which would take the one queued for the ability: its line game plays it.
    internal override IReadOnlyList<string> Heads =>
        [.. CastSpells.Kinds.Keys.Where(kind => kind != "an Aura").Select(kind => $"Whenever you cast {kind} spell"),
            "Whenever an opponent casts a creature spell", "Whenever an opponent casts a spell",
            "Whenever a player casts a noncreature spell", PlayerCastsArtifact,
            "When you cast a spell", "When you cast a creature spell", "When an opponent casts a creature spell",
            CastWithTargetsInAGameTests.Head, "Whenever you cast an instant or sorcery spell that targets a creature",
            CopyTriggeringCastInAGameTests.Head,
            "Whenever a player casts a spell with mana value 3 or less",
            "Whenever you cast a spell with mana value 5 or greater",
            "Whenever you cast a colorless spell with mana value 7 or greater",
            "Whenever a player casts a spell with mana value equal to the number of charge counters on this creature",
            .. OrdinalCastGame.Heads];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        head = NormalHead(head);
        var ownCast = head.StartsWith("Whenever you cast ", StringComparison.Ordinal);
        var caster = ownCast ? you : game.Players.Last(seat => seat != you);
        var other = ownCast ? game.Players.First(seat => seat != you) : you;
        game.SetTurn(caster, StepStateType.PreCombatMain);
        if (head.StartsWith(BothColors, StringComparison.Ordinal) && Hybrid.TryGetValue(head[BothColors.Length..], out var hybrid))
        {
            var colors = new CastSpells.Spell(hybrid, CardType.Instant, []);
            var single = colors with { Cost = "{" + hybrid[1] + "}" };
            var check = watch();
            await CastSpells.Cast(game, caster, CastSpells.Hold(game, caster, single));
            game.AddMana(other, single.Cost);
            Assert.True(await game.CastAsync(other, CastSpells.Hold(game, other, colors)));
            var secondColor = single with { Cost = "{" + hybrid[3] + "}" };
            await CastSpells.Cast(game, caster, CastSpells.Hold(game, caster, secondColor));
            await game.ResolveAsync();
            check(0);
            var matchingCast = CastSpells.Hold(game, caster, colors);
            game.AddMana(caster, "{" + hybrid[3] + "}");
            Assert.True(await game.CastAsync(caster, matchingCast));
            await game.ResolveAsync();
            check(1);
            return;
        }
        if (OrdinalCastGame.IsOrdinal(head))
        {
            await OrdinalCastGame.Cause(game, caster, other, source, head, watch);
            return;
        }

        // CR 603.2: the number of counters is the one the source has as each spell is cast.
        if (head.EndsWith("counters on this creature", StringComparison.Ordinal))
            source.Counters.Add(CounterType.Charge, CastSpells.CountersForManaValue);
        var (matching, miss) = CastSpells.Of(head);
        var wrongCaster = head.StartsWith("Whenever a player casts ", StringComparison.Ordinal) ? null : matching;
        var aimed = CastAtTargetGame.IsTargetingHead(head);
        var target = aimed ? CastAtTargetGame.Target(game, you, source, head) : null;
        var casts = new[] { (caster, matching, target), (caster, matching, target), (caster, miss, null), (other, wrongCaster, target) }
            .Where(cast => cast.Item2 is not null)
            .Select((cast, index) => (cast.Item1, Card: CastSpells.Hold(game, cast.Item1, cast.Item2!, index), cast.Item3)).ToArray();
        foreach (var (player, card, aimedAt) in casts)
            await CastSpells.Cast(game, player, card, aimedAt);
        if (head == TargetsOpposingCreature)
        {
            var yours = Creature(game, you);
            await CastSpells.Cast(game, caster, CastSpells.Hold(game, caster, matching!), yours);
        }
        // CR 115.9a: one target each. The spell's mana value is two, so it cannot stand in for the count.
        if (matching is { TargetsPlayer: true })
            Assert.Equal([1, 1], game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
                .OfType<TriggeredAbility>().Where(firing => firing.Source == source).Select(firing => firing.TriggeringAmount));
        var happened = watch();
        await game.ResolveAsync();
        happened(2);
    }
}

/// <summary>A kind of spell and one that is not of it, written out beside each wording and read by nothing of the engine.
/// Every spell has flash, so that several wait on the stack together.</summary>
internal static class CastSpells
{
    internal sealed record Spell(string Cost, CardType Type, CardSubtype[] Subtypes, bool Legendary = false,
        CardType? Also = null, string? Pool = null, bool TargetsPlayer = false, bool TargetsAny = false, bool? Kicked = null);

    private const string TargetedInstant = "Fixture Targeted Instant";

    private static Spell Of(string cost, CardType type, params CardSubtype[] subtypes) => new(cost, type, subtypes);

    private static readonly Spell Bear = Of("{1}{G}", CardType.Creature, CardSubtype.Bear);
    private static readonly Spell Trick = Of("{R}", CardType.Instant);
    private static readonly Spell Rite = Of("{U}", CardType.Sorcery);
    private static readonly Spell Relic = Of("{1}", CardType.Artifact);

    internal static readonly IReadOnlyDictionary<string, (Spell Match, Spell? Miss)> Kinds =
        new Dictionary<string, (Spell, Spell?)>(StringComparer.Ordinal)
        {
            ["a"] = (Trick, null),
            ["a creature"] = (Bear, Trick),
            ["a noncreature"] = (Relic, Bear with { Also = CardType.Artifact }),
            ["an artifact"] = (Relic, Trick),
            ["an enchantment"] = (Of("{W}", CardType.Enchantment), Relic),
            ["an instant"] = (Trick, Rite),
            ["an instant or sorcery"] = (Rite, Bear),
            ["a multicolored"] = (Of("{W}{U}", CardType.Instant), Rite),
            ["a monocolored"] = (Trick, Of("{W}{U}", CardType.Instant)),
            ["a historic"] = (Bear with { Legendary = true }, Bear),
            ["a legendary"] = (Bear with { Legendary = true }, Bear),
            ["a nonlegendary creature"] = (Bear, Bear with { Legendary = true }),
            ["a blue"] = (Rite, Trick),
            ["a colorless"] = (Relic, Rite),
            ["a Spirit or Arcane"] = (Of("{1}{W}", CardType.Creature, CardSubtype.Spirit), Bear),
            ["a Wizard"] = (Of("{1}{U}", CardType.Creature, CardSubtype.Wizard), Bear),
            ["a nonred"] = (Rite, Trick),
            ["a noncreature or Dragon"] = (Of("{2}{R}", CardType.Creature, CardSubtype.Dragon), Bear),
            ["a blue creature"] = (Of("{1}{U}", CardType.Creature, CardSubtype.Bear), Rite),
            ["a green creature"] = (Bear, Of("{1}{U}", CardType.Creature, CardSubtype.Bear)),
            ["an artifact or enchantment"] = (Relic, Trick),
            ["a black"] = (Of("{B}", CardType.Instant), Trick),
            ["a white"] = (Of("{W}", CardType.Instant), Trick),
            ["a red"] = (Trick, Rite),
            ["a green"] = (Bear, Trick),
            ["a blue, black, or red"] = (Of("{B}", CardType.Instant), Bear),
            ["a Lizard"] = (Of("{R}", CardType.Creature, CardSubtype.Lizard), Bear),
            ["a red permanent"] = (Of("{R}", CardType.Creature, CardSubtype.Goblin), Trick),
            ["an Elf"] = (Of("{G}", CardType.Creature, CardSubtype.Elf), Bear),
            ["a Treefolk"] = (Of("{1}{G}", CardType.Creature, CardSubtype.Treefolk), Bear),
            ["an Adventure"] = (Of("{1}{G}", CardType.Instant, CardSubtype.Adventure), Trick),
            // A pool Aura with flash: an Aura spell is cast with a target (CR 303.4a).
            ["an Aura"] = (Of("{1}{U}", CardType.Enchantment, CardSubtype.Aura) with { Pool = "Alexi's Cloak" },
                Of("{W}", CardType.Enchantment)),
            ["an instant, sorcery, or Wizard"] = (Of("{1}{U}", CardType.Creature, CardSubtype.Wizard), Bear),
            ["an Aura, Equipment, or Vehicle"] = (Of("{2}", CardType.Artifact, CardSubtype.Equipment), Relic),
        };

    // Kinds only pool lines name, for the line games. The product's pairs need one of each shape, which Kinds has.
    private static readonly IReadOnlyDictionary<string, Spell> LineKinds = new Dictionary<string, Spell>(StringComparer.Ordinal)
    {
        ["a planeswalker"] = new("{1}{U}{U}", CardType.Planeswalker, [], Pool: "Jace Beleren"),
        ["a Bolas planeswalker"] = new("{4}{U}{B}{B}{R}", CardType.Planeswalker, [CardSubtype.Bolas], Pool: "Nicol Bolas, Planeswalker"),
        ["a black permanent"] = Of("{1}{B}", CardType.Creature, CardSubtype.Bear),
        ["a blue permanent"] = Of("{1}{U}", CardType.Creature, CardSubtype.Bear),
        ["a green permanent"] = Bear,
        ["a Druid"] = Of("{1}{G}", CardType.Creature, CardSubtype.Druid),
        ["a Giant"] = Of("{1}{R}", CardType.Creature, CardSubtype.Giant),
        ["a Goblin"] = Of("{R}", CardType.Creature, CardSubtype.Goblin),
        ["a nonblack"] = Rite,
        ["a Hero"] = Of("{1}{W}", CardType.Creature, CardSubtype.Hero),
        ["a Lesson"] = Of("{U}", CardType.Sorcery, CardSubtype.Lesson),
        ["a Lesson, Saga, or Shrine"] = Of("{U}", CardType.Sorcery, CardSubtype.Lesson),
        ["a Cat, Dog, or Hero"] = Of("{1}{W}", CardType.Creature, CardSubtype.Cat),
        ["an Aura or Equipment"] = Of("{2}", CardType.Artifact, CardSubtype.Equipment),
        ["a Cat"] = Of("{1}{W}", CardType.Creature, CardSubtype.Cat),
        ["a Dog"] = Of("{1}{W}", CardType.Creature, CardSubtype.Dog),
        ["a Knight"] = Of("{1}{W}", CardType.Creature, CardSubtype.Knight),
        ["a Kobold"] = Of("{R}", CardType.Creature, CardSubtype.Kobold),
        ["a Merfolk"] = Of("{1}{U}", CardType.Creature, CardSubtype.Merfolk),
        ["an Artificer or artifact"] = Of("{1}{U}", CardType.Creature, CardSubtype.Artificer),
        ["a Myr"] = Of("{2}", CardType.Creature, CardSubtype.Myr),
        ["a Pirate"] = Of("{1}{U}", CardType.Creature, CardSubtype.Pirate),
        ["a Turtle"] = Of("{1}{U}", CardType.Creature, CardSubtype.Turtle),
        ["a Villain"] = Of("{1}{B}", CardType.Creature, CardSubtype.Villain),
        ["a white permanent"] = Of("{1}{W}", CardType.Creature, CardSubtype.Bear),
        ["a blue or black"] = Of("{U}", CardType.Instant),
        ["a green or white"] = Of("{G}", CardType.Instant),
        ["a Spacecraft"] = Of("{2}", CardType.Artifact, CardSubtype.Spacecraft),
        ["a creature or Spacecraft"] = Of("{1}{G}", CardType.Creature, CardSubtype.Bear),
        ["an artifact or creature"] = Relic,
        ["an artifact or Lesson"] = Of("{U}", CardType.Sorcery, CardSubtype.Lesson),
    };

    // Three: the counter instructions watch the permanents with two charge counters, which the source is not to be.
    internal const int CountersForManaValue = 3;
    private const string WithManaValue = " spell with mana value ";

    // CR 202.3: a spell at the head's last mana value that meets it, and one at the first that does not. The card types
    // the head asks for are on both.
    private static (Spell Match, Spell Miss) OfManaValue(string kind, string test)
    {
        var type = kind.EndsWith(" creature", StringComparison.Ordinal) ? CardType.Creature
            : kind.EndsWith("artifact", StringComparison.Ordinal) ? CardType.Artifact : CardType.Instant;
        CardSubtype[] subtypes = kind.Contains("Eldrazi", StringComparison.Ordinal) ? [CardSubtype.Eldrazi] : [];
        var words = test.Split(' ');
        var (match, miss) = words[0] == "equal" ? (CountersForManaValue, CountersForManaValue + 1)
            : words[^1] == "less" ? (Number(words[0]), Number(words[0]) + 1) : (Number(words[0]), Number(words[0]) - 1);
        return (new Spell($"{{{match}}}", type, subtypes), new Spell($"{{{miss}}}", type, subtypes));

        static int Number(string digits) => int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The spells of a cast head.</summary>
    internal static (Spell? Match, Spell? Miss) Of(string head)
    {
        if (head.EndsWith("spell with one or more targets", StringComparison.Ordinal))
            return (Trick with { Cost = "{1}{R}", TargetsPlayer = true }, Trick);
        var manaValue = head.IndexOf(WithManaValue, StringComparison.Ordinal);
        if (manaValue >= 0) return OfManaValue(head[..manaValue], head[(manaValue + WithManaValue.Length)..]);
        var start = head.IndexOf(" cast", StringComparison.Ordinal) + " cast".Length;
        var tail = CastAtTargetGame.IsTargetingHead(head) ? head.IndexOf(CastAtTargetGame.Targeting, StringComparison.Ordinal) : head.Length;
        var kind = head[(head.IndexOf(' ', start) + 1)..(tail - " spell".Length)];
        if (kind == "a kicked") return (Trick with { Kicked = true }, Trick with { Kicked = false });
        if (Kinds.TryGetValue(kind, out var spells))
            return tail == head.Length || spells.Match.Pool is not null ? spells
                : (spells.Match with { TargetsAny = true }, spells.Match);
        Assert.True(LineKinds.TryGetValue(kind, out var spell), "The games have no spells for: " + head);
        return tail == head.Length ? (spell, null) : (spell! with { TargetsAny = true }, spell);
    }

    internal static Card Hold(TestGame game, Player owner, Spell spell, int copy = 0)
    {
        if (spell.Pool is { } pool) return (Card)game.Place(owner, pool, ZoneType.Hand);
        // The legend rule must not change the watched zones as the cast triggers resolve (CR 704.5j).
        var name = spell.Legendary ? $"Fixture Legendary {spell.Type} {copy}"
            : spell.TargetsPlayer ? TargetedInstant : "Fixture " + spell.Type;
        var definition = spell.Type switch
        {
            CardType.Creature => CardDefinition.Creature(name, spell.Cost, 1, 4),
            CardType.Instant => CardDefinition.Instant(name, spell.Cost),
            CardType.Sorcery => CardDefinition.Sorcery(name, spell.Cost),
            CardType.Enchantment => CardDefinition.Enchantment(name, spell.Cost),
            _ => CardDefinition.Artifact(name, spell.Cost),
        };
        definition.WithKeyword("Flash");
        if (spell.Kicked.HasValue) definition.WithAbility(new KickerDef("{1}"));
        // An instant or sorcery does nothing: the game asks about its cast alone.
        if (spell.Type is CardType.Instant or CardType.Sorcery)
            definition.WithSpell(new SpellDef(spell.TargetsPlayer ? Seq.Of(TargetSpec.Player())
                : spell.TargetsAny ? Seq.Of(TargetSpec.AnyTarget()) : default, new EffectDef.GainLife(QuantityDef.Of(0))));
        if (spell.Subtypes.Length > 0) definition.WithSubtypes(spell.Subtypes);
        if (spell.Legendary) definition.WithSupertype(CardSupertype.Legendary);
        if (spell.Also is { } also) definition.WithType(also);
        return (Card)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner), ZoneType.Hand);
    }

    internal static async Task Cast(TestGame game, Player player, Card card, object? aimedAt = null, bool? kicked = null)
    {
        if (kicked is bool paid)
        {
            await KickedConditionGame.Cast(game, player, card, paid);
            return;
        }

        game.AddMana(player, card.ManaCost);
        if (card.Name == TargetedInstant || aimedAt is not null)
        {
            // An action puts earlier pending triggers on the stack before starting the new cast (CR 117.5).
            if (game.Services.Triggers.PendingCount > 0)
            {
                var context = game.Context(player);
                var agents = game.Players.ToDictionary(seat => seat, seat => AgentRegistry.Get(seat) ?? game.Script(seat));
                await game.Services.Triggers.PutPendingTriggersOnStackAsync(context.ActivePlayer, agents, context);
            }

            // CR 601.2c, 603.3d. The cast answers its own question before the trigger can use the instruction's script.
            // Its effect does nothing to the board that the instruction game checks.
            var instructionAgent = AgentRegistry.Registered(player) ?? throw new InvalidOperationException("No agent for the cast fixture.");
            var castAgent = new ScriptedAgent { PlainAnswers = true };
            castAgent.QueueTargets([aimedAt ?? game.Players.First(seat => seat != player)]);
            game.SetAgent(player, castAgent);
            try
            {
                Assert.True(await game.CastAsync(player, card), card.Name + " is cast (CR 601.2)");
            }
            finally
            {
                game.SetAgent(player, instructionAgent);
            }
            return;
        }

        // CR 303.4a: an Aura spell is cast with a target.
        object[] targets = card.HasSubtype(CardSubtype.Aura) ? [TriggerEventGame.Creature(game, player)] : [];
        Assert.True(await game.CastAsync(player, card, targets), card.Name + " is cast (CR 601.2)");
    }
}
