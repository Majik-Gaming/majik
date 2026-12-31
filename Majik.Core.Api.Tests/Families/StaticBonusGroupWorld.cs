using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The permanents that show which ones a printed group holds. For each term of the group's filter there is a permanent
/// that lacks it alone (and, when the terms are few, every other combination), so a reading that drops, widens or
/// replaces a term changes some permanent it should not (CR 109.5, 611.3a). Each is a 3/5 before the group's source is
/// there, with the terms given to it by effects, counters, attachments, a token copy or an attack.
/// </summary>
internal sealed class StaticBonusGroupWorld
{
    private readonly TestGame _game;
    private readonly Player _you;
    private readonly Player _foe;
    private readonly IReadOnlyList<Line> _lines;
    private readonly List<ObjectFilter> _terms = [];
    private readonly List<Member> _members = [];
    private static int _hosts;

    /// <summary>One printed line of the source: its group and what it gives.</summary>
    internal sealed record Line(ZoneSelector Group, (int Power, int Toughness)? Change, IReadOnlyList<string> Keywords,
        ObjectFilter? Condition = null);

    internal Permanent? Source { get; set; }

    internal static StaticClause.GroupBonus? Continuation(string parameters) =>
        parameters.StartsWith(StaticBonusFamily.LiveGroupPrefix, StringComparison.Ordinal)
            ? StaticClause.ReadChosenContinuation(StaticBonusFamily.LiveGroupWords(parameters))?.Second : null;

    internal static IEnumerable<Line> Lines(StaticBonusFamily.Parts parts, string parameters, ZoneSelector group)
    {
        yield return new(group, parts.Change, parts.Keywords, parts.GroupCondition);
        if (Continuation(parameters) is { } continuation)
            yield return new(continuation.Members, null, continuation.Keywords, continuation.Condition);
    }

    // CR 607.2d — what a source that chooses as it enters is answered with in these games.
    private const ManaColor ChosenColor = ManaColor.Black;
    private const CardSubtype ChosenType = CardSubtype.Goblin;
    private static readonly ObjectFilter OfChosenColor = new ObjectFilter.HasChosenColor();
    private static readonly ObjectFilter OfChosenType = new ObjectFilter.HasChosenCreatureType();

    /// <summary>The choice lines a group of these words needs on its card: the printed line and the definition.</summary>
    internal static IReadOnlyList<(string Words, AbilityDef Setter)> Choices(IEnumerable<ObjectFilter> filters)
    {
        var all = filters.ToList();
        var choices = new List<(string, AbilityDef)>();
        if (all.Any(filter => StaticBonusFamily.GroupTerms.Has(filter, OfChosenColor)))
            choices.Add(("a color", AsEntersChoiceDef.OfColor()));
        if (all.Any(filter => StaticBonusFamily.GroupTerms.Has(filter, OfChosenType)))
            choices.Add(("a creature type", new AsEntersChoiceDef()));
        return choices;
    }

    /// <summary>Queues <paramref name="chooser"/>'s answer to the source's next as-enters choice (CR 614.12).</summary>
    internal static void Choose(TestGame game, Player chooser) => game.Script(chooser).QueueChoice(options =>
        options.Any(option => option is ManaColor) ? [ChosenColor]
            : [options.Single(option => option.ToString() == ChosenType.ToString())]);

    internal IReadOnlyList<ObjectFilter> Conditions => [.. _lines.Select(line => line.Condition).OfType<ObjectFilter>().Distinct()];

    private sealed record Member(Permanent Permanent, Dictionary<ObjectFilter, bool> Terms,
        (int Power, int Toughness) Stats, string[] Keywords);

    internal StaticBonusGroupWorld(TestGame game, Player you, Player foe, IReadOnlyList<Line> lines)
    {
        (_game, _you, _foe, _lines) = (game, you, foe, lines);
        foreach (var line in lines) Collect(line.Group.Filter);
        foreach (var terms in Assignments())
            _members.Add(Build(terms));
    }

    private bool Has(ObjectFilter term) => _lines.Any(l => StaticBonusFamily.GroupTerms.Has(l.Group.Filter, term));

    internal bool ReadsEntryHistory => _lines.Any(line => line.Group.Filter.ReadsEntryHistory);

    // What a member of those terms gets from the source's lines together.
    private ((int Power, int Toughness) Change, string[] Keywords) Given(
        Dictionary<ObjectFilter, bool> terms, IEnumerable<Line> activeLines)
    {
        var held = activeLines.Where(l => Eval(l.Group.Filter, terms)).ToList();
        return ((held.Sum(l => l.Change?.Power ?? 0), held.Sum(l => l.Change?.Toughness ?? 0)),
            [.. held.SelectMany(l => l.Keywords).Select(k => k.ToLowerInvariant()).Distinct()]);
    }

    private Line[] ActiveLines() => [.. _lines.Where(line => line.Condition is null || Source is null
        || StaticGroupConditionGame.Holds(_game, Source, line.Condition))];

    private void Collect(ObjectFilter filter)
    {
        switch (filter)
        {
            case ObjectFilter.And(var a, var b): Collect(a); Collect(b); break;
            case ObjectFilter.Or(var a, var b): Collect(a); Collect(b); break;
            case ObjectFilter.Not(var a): Collect(a); break;
            case ObjectFilter.NotTheSource or ObjectFilter.AnyObject: break;
            default: if (!_terms.Contains(filter)) _terms.Add(filter); break;
        }
    }

    // Every combination of up to five terms; past that, all of them and all of them but one.
    private IEnumerable<Dictionary<ObjectFilter, bool>> Assignments()
    {
        var all = _terms.Count <= 5
            ? Enumerable.Range(0, 1 << _terms.Count).Select(mask => _terms.Select((t, i) => (t, on: (mask & (1 << i)) == 0))
                .ToDictionary(x => x.t, x => x.on))
            : Enumerable.Range(-1, _terms.Count + 1).Select(off => _terms.Select((t, i) => (t, on: i != off))
                .ToDictionary(x => x.t, x => x.on));
        return all.Concat(IndividualSubtypes()).Where(Buildable);
    }

    // In a long subtype list, exercise each arm on its own as well as the overlap.
    private IEnumerable<Dictionary<ObjectFilter, bool>> IndividualSubtypes()
    {
        if (_terms.Count <= 5) yield break;
        foreach (var subtype in _terms.OfType<ObjectFilter.HasCardSubtype>())
            yield return _terms.ToDictionary(term => term, term => term is not ObjectFilter.HasCardSubtype || term.Equals(subtype));
    }

    // This fixture uses the source's controller and an opponent. Their controller terms are complementary.
    // Nothing is attached to a permanent that is no creature (CR 704.5m, 704.5n).
    private static bool Buildable(Dictionary<ObjectFilter, bool> terms) =>
        !(terms.TryGetValue(ObjectFilter.YouControl, out var yours)
            && terms.TryGetValue(ObjectFilter.AnOpponentControls, out var theirs) && yours == theirs)
        && !(terms.Any(t => t.Key is ObjectFilter.HasCardType { Type: CardType.Creature } && !t.Value)
            && terms.Any(t => t.Key is ObjectFilter.WithAttached && t.Value));

    private bool Eval(ObjectFilter filter, Dictionary<ObjectFilter, bool> terms) => filter switch
    {
        ObjectFilter.And(var a, var b) => Eval(a, terms) && Eval(b, terms),
        ObjectFilter.Or(var a, var b) => Eval(a, terms) || Eval(b, terms),
        ObjectFilter.Not(var a) => !Eval(a, terms),
        ObjectFilter.NotTheSource or ObjectFilter.AnyObject => true,
        _ => terms[filter],
    };

    private Member Build(Dictionary<ObjectFilter, bool> terms)
    {
        var belongsToOpponent = terms.TryGetValue(ObjectFilter.AnOpponentControls, out var theirs) && theirs
            || terms.TryGetValue(ObjectFilter.YouControl, out var yours) && !yours;
        var controller = belongsToOpponent ? _foe : _you;
        var effects = _game.Services.Effects;
        // An Aura is built as one, on a creature of its own: an Aura that is on nothing leaves (CR 704.5m).
        if (terms.TryGetValue(ObjectFilter.Is(CardSubtype.Aura), out var isAura) && isAura)
        {
            var bearer = _game.Place(controller, (Permanent)DefinitionBuild.Build(
                CardDefinition.Creature($"Fixture Bearer {++_hosts}", "{1}", 3, 5).Build(), controller));
            var worn = Attach(bearer, controller, CardSubtype.Aura);
            return new Member(worn, terms, StaticBonusProof.Stats(worn), [.. StaticBonusProof.GrantFacts(worn)]);
        }
        // A white 3/5 with a name of its own, so two legendary ones both stay (CR 704.5j).
        var mana = terms.Keys.OfType<ObjectFilter.PermanentManaValue>().SingleOrDefault();
        var cost = mana is null ? 5 : terms[mana] ? mana.Value : Math.Max(0, mana.Value + (mana.AtLeast == true ? -1 : 1));
        var host = CardDefinition.Creature($"Fixture Host {++_hosts}", $"{{{cost}}}", 3, 5);
        var commander = terms.Any(term => term is { Key: ObjectFilter.IsCommander, Value: true });
        if (commander) host.WithSupertype(CardSupertype.Legendary);
        var card = (Permanent)DefinitionBuild.Build(host.Build(), controller);
        // CR 903.3. The card is already designated when it enters and the layers first see it.
        if (commander) _game.Game.Commanders.Designate(card, controller, null);
        var permanent = _game.Place(controller, card);
        if (terms.Any(term => term is { Key: ObjectFilter.EnteredThisTurn, Value: true }))
        {
            _game.Leave(permanent, ZoneType.Hand);
            _game.MoveOntoBattlefield(controller, permanent);
        }
        if (terms.TryGetValue(ObjectFilter.Token, out var token) && token)
        {
            var copy = TokenFactory.CreateCopies(permanent, controller, 1, _game.Services.Zones).Single();
            ScenarioKit.Leave(_game, permanent, ZoneType.Exile);
            permanent = copy;
        }

        var colours = terms.Where(t => t.Value).Select(t => t.Key).OfType<ObjectFilter.HasColor>().Select(c => c.Color).ToList();
        if (terms.TryGetValue(ObjectFilter.Multicolored, out var multicolored) && multicolored)
            colours.AddRange([ManaColor.White, ManaColor.Blue]);
        if (terms.TryGetValue(OfChosenColor, out var chosen) && chosen)
            colours.Add(ChosenColor);
        if (terms.Keys.OfType<ObjectFilter.HasColor>().Any() || terms.ContainsKey(ObjectFilter.Multicolored)
            || terms.ContainsKey(OfChosenColor))
        {
            if (colours.Count == 0)
                colours.Add(new[] { ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green }
                    .First(c => !terms.ContainsKey(ObjectFilter.Is(c))));
            effects.Register(ColorEffects.BecomesColors(permanent, colours, untilEndOfTurn: false));
        }

        // A permanent that is no creature keeps a creature type as a kindred one (CR 205.3d, 308.2).
        if (terms.Any(t => t.Key is ObjectFilter.HasCardType { Type: CardType.Creature } && !t.Value)
            && terms.Any(t => (t.Key is ObjectFilter.HasCardSubtype || t.Key == OfChosenType) && t.Value))
            effects.Register(TypeEffects.AddType(permanent, CardType.Kindred));
        foreach (var (term, on) in terms)
        {
            if (term is ObjectFilter.EnteredThisTurn) continue;
            if (term is ObjectFilter.HasCardType { Type: CardType.Creature })
            {
                if (!on) effects.Register(TypeEffects.NotACreature(permanent));
                continue;
            }
            if (!on) continue;
            if (term == OfChosenType) effects.Register(TypeEffects.AddSubtype(permanent, ChosenType));
            switch (term)
            {
                case ObjectFilter.HasCardType t: effects.Register(TypeEffects.AddType(permanent, t.Type)); break;
                case ObjectFilter.HasCardSubtype s:
                    if (SubtypeClasses.PermanentType(s.Subtype) is { } type && type != CardType.Creature)
                        effects.Register(TypeEffects.AddType(permanent, type));
                    effects.Register(TypeEffects.AddSubtype(permanent, s.Subtype));
                    break;
                case ObjectFilter.IsHistoricObject: effects.Register(TypeEffects.AddType(permanent, CardType.Artifact)); break;
                case ObjectFilter.HasCardSupertype s: effects.Register(TypeEffects.AddSupertype(permanent, s.Supertype)); break;
                case ObjectFilter.WithKeyword k:
                    effects.Register(AbilityEffects.AnimatedKeyword(permanent, k.Keyword, untilEndOfTurn: false));
                    break;
                case ObjectFilter.WithCounters c:
                    permanent.Counters.Add(c.Kind ?? CounterType.Charge, c.AtLeast);
                    break;
                case ObjectFilter.IsTappedNow: permanent.Tap(); break;
                case ObjectFilter.IsModified: permanent.Counters.Add(CounterType.Charge, 1); break;
                case ObjectFilter.WithAttached { Attachment: ObjectFilter.HasCardSubtype a }:
                    Attach(permanent, controller, a.Subtype);
                    break;
            }
        }

        return new Member(permanent, terms, StaticBonusProof.Stats(permanent),
            [.. StaticBonusProof.GrantFacts(permanent)]);
    }

    private Permanent Attach(Permanent creature, Player controller, CardSubtype kind)
    {
        var definition = kind == CardSubtype.Aura
            ? CardDefinition.Enchantment("Fixture Charm", "{1}").WithSubtypes(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
            : CardDefinition.Artifact("Fixture Blade", "{1}").WithSubtypes(CardSubtype.Equipment);
        var attachment = _game.Place(controller, (Permanent)DefinitionBuild.Build(definition.Build(), controller));
        using var scope = _game.Game.EnterScope();
        attachment.AttachTo(creature);
        return attachment;
    }

    /// <summary>Each permanent has exactly the change and the keywords of the lines whose group holds it.</summary>
    internal void Expect(bool there, string because)
    {
        var active = there ? ActiveLines() : [];
        foreach (var member in _members)
        {
            var attacks = member.Terms.TryGetValue(ObjectFilter.Attacking, out var attacking) && attacking;
            var attacker = member.Permanent.Controller!;
            if (attacks) LiveAttack.Announce(LiveAttack.Declare(attacker, attacker == _you ? _foe : _you, member.Permanent));
            var (change, keywords) = Given(member.Terms, active);
            var why = $"{because}: {string.Join(", ", member.Terms.Select(t => $"{(t.Value ? "" : "not ")}{t.Key}"))}";
            if (member.Permanent.IsEffectivelyCreature())
                StaticBonusProof.Stats(member.Permanent).Should().Be(
                    (member.Stats.Power + change.Power, member.Stats.Toughness + change.Toughness), why);
            StaticBonusProof.GrantFacts(member.Permanent).Should().Equal(
                member.Keywords.Union(StaticBonusProof.GrantFacts(keywords)).Order(StringComparer.Ordinal), why);
            if (attacks) LiveAttack.End(attacker);
        }
    }

    /// <summary>A creature of the world whose groups give it <paramref name="keyword"/> and which did not have it before the
    /// source, the source's controller's where there is one; null when no group of the lines gives it to one.</summary>
    internal Permanent? Holder(string keyword) => _members
        .Where(m => (keyword is "hexproof" or "shroud" or "exalted" || m.Permanent.IsEffectivelyCreature())
            && !m.Keywords.Contains(keyword) && Given(m.Terms, _lines).Keywords.Contains(keyword))
        .OrderBy(m => m.Permanent.Controller == _you ? 0 : 1)
        .Select(m => m.Permanent).FirstOrDefault();

    /// <summary>A permanent that comes after the source is affected by the same terms (CR 611.3a).</summary>
    internal void Later(string because)
    {
        var terms = Assignments().First();
        var member = Build(terms);
        // It was measured with the source already there, so it may hold the bonus in what was measured: it did not attack.
        var (change, keywords) = Given(terms.ToDictionary(t => t.Key, t => t.Value && t.Key is not ObjectFilter.IsAttackingNow), ActiveLines());
        _members.Add(member with
        {
            Stats = (member.Stats.Power - change.Power, member.Stats.Toughness - change.Toughness),
            Keywords = [.. member.Keywords.Except(StaticBonusProof.GrantFacts(keywords))],
        });
        Expect(true, because);
    }

    /// <summary>The source holds nothing of the words against itself: "other" leaves it out (CR 109.5).</summary>
    internal void ExpectSource(Permanent source)
    {
        if (!_lines.All(l => l.Group.Filter is not ObjectFilter.Or && StaticBonusFamily.GroupTerms.Has(l.Group.Filter, ObjectFilter.Other))
            || source is not Creature creature) return;
        // CR 604.3, 613.4a/c: a star has its defined value before the group's modifier applies.
        var size = (creature.BasePower, creature.BaseToughness);
        if (creature.CharacteristicPowerToughness is { } defined && CharacteristicContext.For(creature) is { } context)
            size = (defined.Power?.Invoke(context) ?? creature.BasePower, defined.Toughness?.Invoke(context) ?? creature.BaseToughness);
        StaticBonusProof.Stats(source).Should().Be(size, "other permanents");
    }
}
