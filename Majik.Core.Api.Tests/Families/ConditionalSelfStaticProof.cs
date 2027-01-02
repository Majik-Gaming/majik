using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="ConditionalSelfStaticFamily"/>: the reading as the family's definition on a 3/5 with no other
/// text. The condition of the reading under test is made false, true and false again, and the creature has exactly the
/// printed change, keywords and quoted ability only while it is true. The quotes played are those of the pool lines that
/// are read (a death draws a card, an attack deals 7 damage, a mana activation pumps Dragons) and the combat-damage draw of
/// two fixture readings. An animation also replaces the creature types (CR 205.1a).
/// </summary>
public class ConditionalSelfStaticProof : WholeLineProof<ConditionalSelfStaticFamily>
{
    private const string Bearer = "Fixture Bearer";
    private const string Original = "original";
    private const string Observed = "observed";
    private const string Played = "played";

    internal const string Draws = "Whenever this creature deals combat damage to a player, draw a card.";

    private const string Attacks = "Whenever this creature attacks, it deals 7 damage to target creature defending player controls.";

    internal static readonly LineReading Quoted = new(ConditionalSelfStaticFamily.FamilyName,
        $"first;;;you control an artifact;{Draws}", Self: "this creature");

    internal static readonly LineReading PtQuoted = new(ConditionalSelfStaticFamily.FamilyName,
        $"first;+2/+2;flying;you control an artifact;{Draws}", Self: "this creature");

    private sealed record Seen(bool Arranged, (int, int, string) Before, (int, int, string) While, (int, int, string) After,
        IReadOnlySet<CardSubtype> TypesWhile, int Statics, int Triggers, int Drawn);

    public override IEnumerable<LineReading> PoolReadings => [.. PrintedReadings, Quoted, PtQuoted];

    public override string PartitionOf(LineReading node) => ConditionalSelfStaticFamily.PartitionOf(node) ?? "";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = HostName(node),
        TypeLine = node.Self switch
        {
            "this enchantment" => "Enchantment Creature — Bird",
            "this artifact" => "Artifact Creature — Bird",
            _ => "Creature — Bird",
        },
        // An animation is read only off a card that says, as reminder text, that it loses its other creature types.
        OracleText = ConditionalSelfStaticFamily.PartitionOf(node) == ConditionalSelfStaticFamily.Animation
            ? Family.TryRender(node) + " (It loses all other creature types.)" : null,
    };

    private static string HostName(LineReading node)
    {
        if (ConditionalSelfStaticFamily.Parse(node.Parameters)?.Condition is { Length: > 0 } condition
            && char.IsUpper(condition[0]) && condition.IndexOf(" has ", StringComparison.Ordinal) is > 0 and var verb)
            return condition[..verb];
        return node.Self is { } self && !self.StartsWith("this ", StringComparison.OrdinalIgnoreCase) ? self : Bearer;
    }

    // "You control your commander" needs a Commander game (CR 903.3).
    public override Scene NewScene() => new([["Isamaru, Hound of Konda"], ["Isamaru, Hound of Konda"]]);

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts[Original] = node;
        for (var i = 0; i < 4; i++) scene.Game.Place(scene.You, "Forest", Core.Zones.ZoneType.Library);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        scene.Facts[Played] = node;
        var game = scene.Game;
        var host = Host(node);
        var printed = (LineReading)scene.Facts[Original]!;
        var parts = ConditionalSelfStaticFamily.Parse(printed.Parameters)!;
        var definition = CardDefinition.Creature(host.Name, "{4}", 3, 5);
        if (parts.Becomes is not null) definition.WithSubtype(CardSubtype.Bird);
        if (!omitLine)
        {
            var abilities = Family.DefineOn(host, node)
                ?? throw new NotSupportedException($"{node} has no definition form.");
            foreach (var ability in abilities) definition.WithAbility(ability);
        }
        var card = (Permanent)game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition.Build(), scene.You));
        using var scope = game.Game.EnterScope();

        var condition = ConditionalSelfStaticFamily.ReadCondition(parts.Condition, Host(printed));
        if (condition is ConditionDef.GraveyardCount graveyard)
            GraveyardCountArrangement.PrepareFalse(game, scene.You, graveyard);
        var filter = condition?.AsFilter() ?? StaticDeclarationGame.SelfCondition(parts.Condition, Host(printed));
        var playerFact = StaticPlayerConditionGame.Handles(filter);
        if (playerFact) await StaticPlayerConditionGame.PrepareFalse(game, scene.You, filter);
        else StaticSourceConditionGame.PrepareFalse(game, card, filter);
        var before = Read(card);
        CheckCombat(game, card, parts.Combat, enabled: false);
        Action? undo = null;
        Func<Task>? undoPlayerFact = null;
        if (filter is ObjectFilter.EnteredThisTurn)
        {
            game.Leave(card, Core.Zones.ZoneType.Exile);
            game.MoveOntoBattlefield(scene.You, card);
        }
        else if (playerFact) undoPlayerFact = await StaticPlayerConditionGame.Enable(game, scene.You, card, filter);
        else undo = parts.Combat.Length > 0
            ? StaticDeclarationGame.EnableSelf(game, scene.You, card, filter)
            : ConditionArrangement.Satisfy(game, scene.You, card, filter);
        game.CheckStateBasedActions();
        var during = filter is ObjectFilter.PowerCompared && parts.Size is null && parts.Keywords.IsEmpty ? before : Read(card);
        var typesDuring = card.GetEffectiveSubtypes().ToHashSet();
        if (!omitLine) CheckCombat(game, card, parts.Combat, enabled: true);
        var triggers = card.Abilities.OfType<ITriggeredAbility>().Count();
        if (undoPlayerFact is not null) await undoPlayerFact();
        else if (undo is null) await game.RunTurnAsync(scene.You);
        else undo();
        game.CheckStateBasedActions();
        var after = Read(card);
        CheckCombat(game, card, parts.Combat, enabled: false);
        var statics = card.Abilities.Count(a => a is not KeywordAbility && a is not ITriggeredAbility);
        var drawn = 0;
        if (parts is { Becomes: { } becomes, Quote: not null })
        {
            ConditionArrangement.Satisfy(game, scene.You, card, filter);
            game.CheckStateBasedActions();
            drawn = await PumpsItsDragons(game, scene.You, card, becomes.Types.Single()) ? 1 : 0;
        }
        else if (parts.Quote is { } quote)
        {
            var takeAway = ConditionArrangement.Satisfy(game, scene.You, card, filter);
            game.CheckStateBasedActions();
            if (QuotedAbility.ReadLiveTrigger(quote, host) is { } live && QuotedConditionalGrantGames.Plays(live))
                drawn = await QuotedConditionalGrantGames.Play(game, scene.You, card, live) ? 1 : 0;
            else if (condition is ConditionDef.GraveyardCount
                && Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(quote, host, out _) is { } graveyardTrigger)
            {
                drawn = await GraveyardGrantedTriggerGame.Play(game, scene.You, card, graveyardTrigger,
                    graveyardTrigger.When is TriggerDef.EntersSelf or TriggerDef.BecomesTarget ? takeAway : () => { }) ? 1 : 0;
            }
            else if (quote == Attacks)
            {
                var victim = game.Place(game.Bob, new Creature("Fixture Victim", "", 1, 9));
                game.Script(scene.You).OtherTargets = aim => [aim.LegalCandidates[0]];
                card.ClearSummoningSickness();
                await DefendingPlayerDamageInAGameTests.Attack(game, scene.You, (card, game.Bob));
                drawn = victim.MarkedDamage == 7 ? 1 : 0;
            }
            else
            {
                var hand = scene.You.Zones.Hand.Count;
                if (quote == Draws) DamageFunnel.Deal(game.Bob, 1, card, combat: true, events: game.Services.EventBus);
                else game.Leave(card, Core.Zones.ZoneType.Graveyard);
                await game.ResolveAsync();
                drawn = scene.You.Zones.Hand.Count - hand;
            }
        }
        scene.Facts[Observed] = new Seen(true, before, during, after, typesDuring, statics, triggers, drawn);
    }

    // It is the printed creature type and no longer the printed one, and its quoted activation gives a Dragon that is
    // yours, and itself, +1/+0 (CR 205.1a, 611.2c).
    private static async Task<bool> PumpsItsDragons(TestGame game, Core.Players.Player you, Permanent card,
        Core.Cards.Types.CardSubtype becomes)
    {
        if (!Core.Cards.CurrentCharacteristics.HasSubtype(card, becomes)
            || Core.Cards.CurrentCharacteristics.HasSubtype(card, Core.Cards.Types.CardSubtype.Bird)) return false;
        var ally = (Permanent)game.Place(you, (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture Drake", "{4}", 1, 1)
            .WithSubtype(Core.Cards.Types.CardSubtype.Dragon).Build(), you));
        var (mine, theirs) = (StaticBonusProof.Stats(card), StaticBonusProof.Stats(ally));
        game.AddMana(you, "R");
        if (!await game.ActivateAsync(you, card.Abilities.OfType<ActivatedAbility>().Single())) return false;
        await game.ResolveAsync();
        return StaticBonusProof.Stats(card) == (mine.Item1 + 1, mine.Item2)
            && StaticBonusProof.Stats(ally) == (theirs.Item1 + 1, theirs.Item2);
    }

    // The counters that meet a condition already change the creature's stats (CR 613.4c).
    // Measure the effect of the static ability separately from those counters.
    internal static (int Power, int Toughness) StatsAsideFromCounters(Permanent card)
    {
        var (power, toughness) = StaticBonusProof.Stats(card);
        var delta = card.Counters.Count(CounterType.PlusOnePlusOne) - card.Counters.Count(CounterType.MinusOneMinusOne);
        return (power - delta, toughness - delta);
    }

    private static (int, int, string) Read(Permanent card)
    {
        var (power, toughness) = StatsAsideFromCounters(card);
        return (power, toughness, string.Join(",", StaticBonusProof.GrantFacts(card)));
    }

    internal static void CheckCombat(TestGame game, Permanent card, string clause, bool enabled)
    {
        if (ConditionalSelfStaticFamily.CombatRules(clause) is not { } rules) return;
        var effects = game.Services.Effects;
        foreach (var rule in rules)
        {
            var applies = rule switch
            {
                RuleChange.CantBlock => effects.HasRestriction(card, CombatRestriction.CannotBlock),
                RuleChange.CantBeBlocked => effects.HasRestriction(card, CombatRestriction.CannotBeBlocked),
                RuleChange.MaxBlockers cap => CombatDeclarationRules.MaxBlockers(card, effects) == cap.Count,
                RuleChange.MustAttack => effects.UndirectedAttacksObeyed(card) > 0,
                RuleChange.AttacksAsThoughNoDefender => effects.CanIgnoreDefender(card),
                _ => throw new NotSupportedException($"{rule} is not a combat clause."),
            };
            applies.Should().Be(enabled, $"{clause} is checked under the same condition as the bonus");
        }
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var parts = ConditionalSelfStaticFamily.Parse(node.Parameters)!;
        var seen = (Seen)scene.Facts[Observed]!;
        ((LineReading)scene.Facts[Played]!).Rest.Should().Be(node.Rest, "the reading keeps the ability word printed before it (CR 207.2c)");
        var (power, toughness) = parts.Becomes is { } form ? (form.Power - 3, form.Toughness - 5) : parts.Change ?? (0, 0);
        var keywords = string.Join(",", StaticBonusProof.GrantFacts(parts.Keywords));
        seen.Before.Should().Be((3, 5, ""), "the condition is false (CR 611.3a)");
        seen.While.Should().Be((3 + power, 5 + toughness, keywords), "the creature has exactly the printed change while it is true");
        seen.TypesWhile.Should().BeEquivalentTo(parts.Becomes is { Types.IsEmpty: false } transformation
            ? transformation.Types : parts.Becomes is null ? [] : [CardSubtype.Bird],
            "only an explicit type change replaces the printed creature types (CR 205.1a)");
        seen.After.Should().Be((3, 5, ""), "and nothing once it is false again");
        seen.Statics.Should().Be(1, "the line is one static ability");
        var keywordTriggers = parts.Keywords.Count(word => StaticBonusProof.WardOf(word) is not null
            || KeywordTriggers.Has(SliceInfo.Sentence(word)));
        seen.Triggers.Should().Be(keywordTriggers + (parts.Quote is null || parts.Becomes is not null ? 0 : 1),
            "each printed trigger is given once");
        seen.Drawn.Should().Be(parts.Quote is null ? 0 : 1, "the quoted ability does what is printed, once");
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var terms = node.Parameters.Split(';', 5);
        LineReading With(int at, string value) =>
            node with { Parameters = string.Join(';', terms.Select((t, i) => i == at ? value : t)) };
        yield return With(1, ConditionalSelfStaticFamily.PartitionOf(node) == ConditionalSelfStaticFamily.Animation
            ? "Angel 5/5" : terms[1] == "+7/+7" ? "+6/+6" : "+7/+7");
        yield return With(2, terms[2].Contains("reach", StringComparison.Ordinal) ? "menace" : "reach");
        yield return With(3, terms[3] == "you control a Kithkin" ? "you control a Bird" : "you control a Kithkin");
        yield return With(4, terms[4] == Draws ? "Whenever this creature deals combat damage to a player, draw two cards."
            : ConditionalSelfStaticFamily.PartitionOf(node) == ConditionalSelfStaticFamily.Animation
                ? "{2}{R}: Dragons you control get +1/+0 until end of turn." : Draws);
    }
}
