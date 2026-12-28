using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using AttackerPhrase = Majik.Core.Definitions.EffectDef.ForbidAttack.AttackerPhrase;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.1c, 611.2b–c. A shield specifies the attackers, protected objects and duration in words.</summary>
public sealed class ForbidAttackEffectFamily : INodeFamily<EffectDef.ForbidAttack>
{
    internal const string Ban = " can't attack ";
    internal const string UntilNext = "until your next turn, ";
    private const string ThisTurn = " this turn";
    private const string ThisCombat = " this combat";
    private const string UntilNextSuffix = " until your next turn";
    private const string TheirNextTurn = " during their next turn";
    private const string While = " for as long as it has ";
    private const string OnIt = " counter on it";

    public string Id => "effect.forbid-attack";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.ForbidAttack);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 508.1c", "CR 611.2b", "CR 611.2c", "CR 800.4m"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349015682",
        Form = ProofForm.PerCardGames,
    };

    internal static bool Candidate(string words) => words.Contains(Ban, StringComparison.Ordinal);

    internal static AttackedKinds Kinds(string words) => words switch
    {
        "you" => AttackedKinds.Player,
        "you or planeswalkers you control" => AttackedKinds.Player | AttackedKinds.Planeswalker,
        "you or permanents you control" => AttackedKinds.Any,
        _ => 0,
    };

    internal static string? ProtectedWords(AttackedKinds kinds) => kinds switch
    {
        AttackedKinds.Player => "you",
        AttackedKinds.Player | AttackedKinds.Planeswalker => "you or planeswalkers you control",
        AttackedKinds.Any => "you or permanents you control",
        _ => null,
    };

    public EffectDef.ForbidAttack? Read(Phrase phrase, IGrammar grammar) => Read(phrase, grammar, eventPlayer: false);

    internal static EffectDef.ForbidAttack? Read(Phrase phrase, IGrammar grammar, bool eventPlayer)
    {
        var words = phrase.Text;
        var split = words.IndexOf(Ban, StringComparison.Ordinal);
        if (split <= 0) return null;
        var subject = words[..split];
        var protectedWords = words[(split + Ban.Length)..];
        var duration = ReadDuration(ref subject, ref protectedWords);
        var actor = SliceInfo.Lower(subject);
        var kinds = Kinds(protectedWords);
        if (duration is null || kinds == 0) return null;

        if (eventPlayer && ReadNamedController(actor) is { } attackerWords)
            return duration is DurationDef.Conditional ? null
                : new(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature))), kinds, duration,
                    AttackingPlayer: new Affected.TriggeringPlayer(), AttackerWords: attackerWords);
        if (duration == DurationDef.DuringTheirNextTurn) return null;
        if (actor == "target creature")
            return new(new Affected.Target(grammar.DeclareTarget(TargetSpec.CreaturePermanent)), kinds, duration, Exact: true);
        if (SelfReference.IsWholeReference(subject, phrase.Card))
            return new(new Affected.ThisObject(subject), kinds, duration, Exact: true);
        return duration is not DurationDef.Conditional
            && AffectedGroupFamily.ReadDeclarationGroup(subject, modifiers: true) is { } group
            ? new(new Affected.Each(group), kinds, duration) : null;
    }

    private static AttackerPhrase? ReadNamedController(string words) => words switch
    {
        "that player" => AttackerPhrase.ThatPlayer,
        "they" => AttackerPhrase.They,
        "creatures that player controls" => AttackerPhrase.CreaturesThatPlayerControls,
        "creatures they control" => AttackerPhrase.CreaturesTheyControl,
        _ => null,
    };

    private static DurationDef? ReadDuration(ref string subject, ref string protectedWords)
    {
        if (subject.StartsWith(UntilNext, StringComparison.OrdinalIgnoreCase))
        {
            subject = subject[UntilNext.Length..];
            return DurationDef.UntilYourNextTurn;
        }
        if (protectedWords.EndsWith(UntilNextSuffix, StringComparison.Ordinal))
        {
            protectedWords = protectedWords[..^UntilNextSuffix.Length];
            return DurationDef.UntilYourNextTurn;
        }
        if (protectedWords.EndsWith(TheirNextTurn, StringComparison.Ordinal))
        {
            protectedWords = protectedWords[..^TheirNextTurn.Length];
            return DurationDef.DuringTheirNextTurn;
        }
        if (protectedWords.EndsWith(ThisTurn, StringComparison.Ordinal))
        {
            protectedWords = protectedWords[..^ThisTurn.Length];
            return DurationDef.UntilEndOfTurn;
        }
        if (protectedWords.EndsWith(ThisCombat, StringComparison.Ordinal))
        {
            protectedWords = protectedWords[..^ThisCombat.Length];
            return DurationDef.UntilEndOfCombat;
        }
        var at = protectedWords.IndexOf(While, StringComparison.Ordinal);
        if (at < 0 || !protectedWords.EndsWith(OnIt, StringComparison.Ordinal)) return null;
        var named = protectedWords[(at + While.Length)..^OnIt.Length];
        var name = named.StartsWith("an ", StringComparison.Ordinal) ? named[3..]
            : named.StartsWith("a ", StringComparison.Ordinal) ? named[2..] : "";
        var known = CounterWords.Of(name);
        if (name.Length == 0 || (known is null && name.Any(c => !char.IsAsciiLetterLower(c)))
            || named != $"{CounterWords.Article(name)} {name}") return null;
        protectedWords = protectedWords[..at];
        var counter = known?.Counter ?? new CounterType(SliceInfo.Sentence(name));
        return new DurationDef.Conditional([new(DurationObject.Affected, DurationState.HasCounter) { Counter = counter }]);
    }

    public string Render(EffectDef.ForbidAttack node, IRenderer renderer) => Words(node, renderer)
        ?? throw new InvalidOperationException("The attack restriction has no printed wording.");

    internal static string? Words(EffectDef.ForbidAttack node, IRenderer? renderer = null)
    {
        if (node.ProtectedPlayer is not null || ProtectedWords(node.Attacked) is not { } defender) return null;
        var subject = SubjectWords(node, renderer);
        if (subject is null) return null;
        var clause = subject + Ban + defender;
        if (node.Duration == DurationDef.UntilYourNextTurn)
            return node.AttackingPlayer is null ? UntilNext + clause : clause + UntilNextSuffix;
        if (node.Duration == DurationDef.UntilEndOfTurn) return clause + ThisTurn;
        if (node.Duration == DurationDef.UntilEndOfCombat) return clause + ThisCombat;
        if (node.Duration == DurationDef.DuringTheirNextTurn && node.AttackingPlayer is not null) return clause + TheirNextTurn;
        if (node.Exact && node.Duration is DurationDef.Conditional
            { Conditions: [{ Object: DurationObject.Affected, State: DurationState.HasCounter, Counter: { } counter }] })
        {
            var name = SliceInfo.Lower(counter.Name);
            return $"{clause}{While}{CounterWords.Article(name)} {name}{OnIt}";
        }
        return null;
    }

    private static string? SubjectWords(EffectDef.ForbidAttack node, IRenderer? renderer)
    {
        if (node.IsLiveGroup && node.Who is Affected.Each { Filter: ZoneSelector { Filter: var filter } })
        {
            if (node.AttackingPlayer is null) return AffectedGroupFamily.PrintDeclarationGroup(filter, modifiers: true);
            return filter is ObjectFilter.HasCardType { Type: CardType.Creature }
                && node.AttackingPlayer is Affected.TriggeringPlayer
                ? node.AttackerWords switch
                {
                    AttackerPhrase.ThatPlayer => "that player",
                    AttackerPhrase.They => "they",
                    AttackerPhrase.CreaturesThatPlayerControls => "creatures that player controls",
                    AttackerPhrase.CreaturesTheyControl => "creatures they control",
                    _ => null,
                }
                : null;
        }
        if (!node.Exact) return null;
        if (node.Who is Affected.Target { Slot: var slot, Distributive: false, JoinedSource: null, NoEach: false }
            && renderer?.Target(slot) == TargetSpec.CreaturePermanent) return "target creature";
        return (node.Who as Affected.ThisObject)?.PrintedReference;
    }
}
