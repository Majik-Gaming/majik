using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>What the trigger phrase families (<c>Majik-Gaming/majik#6296</c>) say of themselves in common: one family
/// for each <see cref="TriggerDef"/> record, reading the words before the comma of "When/Whenever/At [event], [effect]"
/// (CR 603.1) whole or not at all. Their claims come through <see cref="TriggeredLineFamily"/>, the line family.</summary>
internal static class TriggerPhrases
{
    public const string Item = "Majik-Gaming/majik#6296";

    public static FamilyInfo Info(params string[] rules) => new()
    {
        Rules = rules,
        Item = Item,
        Form = ProofForm.PerCardGames,
    };
}

/// <summary>A trigger on the ability's own source: "[When|Whenever] [this creature | name] [verb]". The words that name
/// the source are kept on the record as printed (CR 201.5); the mark of the catalog is no printed word.</summary>
public abstract class SelfTriggerFamily<TTrigger> : INodeFamily<TTrigger>
    where TTrigger : TriggerDef, IEquatable<TTrigger>
{
    private readonly string _prefix;
    private readonly string _suffix;
    private readonly Func<string, TTrigger> _make;
    private readonly Func<TTrigger, string?> _self;

    protected SelfTriggerFamily(string id, string prefix, string verb, Func<string, TTrigger> make,
        Func<TTrigger, string?> self, params string[] rules)
    {
        Id = id;
        _prefix = prefix;
        _suffix = " " + verb;
        _make = make;
        _self = self;
        Info = TriggerPhrases.Info(rules);
    }

    public string Id { get; }

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TTrigger);

    public FamilyInfo Info { get; }

    public virtual TTrigger? Read(Phrase phrase, IGrammar grammar) =>
        ReadSelf(phrase, _prefix, _suffix) is { } self ? _make(self) : null;

    /// <summary>The words that name the source between <paramref name="prefix"/> and <paramref name="suffix"/>, or null.</summary>
    private protected static string? ReadSelf(Phrase phrase, string prefix, string suffix)
    {
        var text = phrase.Text;
        if (!text.StartsWith(prefix, StringComparison.Ordinal) || !text.EndsWith(suffix, StringComparison.Ordinal)
            || text.Length <= prefix.Length + suffix.Length) return null;
        var self = text[prefix.Length..^suffix.Length];
        return self != WholeLineFamily.OwnName && SelfReference.IsWholeReference(self, phrase.Card) ? self : null;
    }

    public virtual string Render(TTrigger node, IRenderer renderer) =>
        $"{_prefix}{_self(node) ?? SelfReference.Mark}{_suffix}";
}
