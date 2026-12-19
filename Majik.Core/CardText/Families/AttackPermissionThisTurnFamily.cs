using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>An activation paid with mana or by tapping permanents (CR 602.2b) that lets its source attack as though it lacked defender, alone or beside a pump.</summary>
public sealed class AttackPermissionThisTurnFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "attack-permission-this-turn";
    internal const string Activated = "activated";
    internal const string Beside = "beside";

    public AttackPermissionThisTurnFamily() : base(FamilyName, "CR 602.2", "CR 602.5b", "CR 608.2c", "CR 702.3b", "CR 514.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#6283", Partitions = [Activated, Beside] };

    private static bool Candidate(string text) =>
        text.Contains(AttackPermissionEffectFamily.Words, StringComparison.Ordinal) && text.Contains(':');

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !Candidate(text)) return null;
        if (LineText.UnconditionalParagraph(card, LineText.Bare(text)) is not { } paragraph
            || LineText.FaceEntity(card, paragraph.Face) is not { } face
            || ReadFrame(face, paragraph.Text, out var activation) is null)
            return null;
        return new LineReading(Name, activation.Parameters, activation.Self.PrintedReference, paragraph.Face);
    }

    internal static ActivatedAbilityDef? ReadFrame(CardEntity card, string line) => ReadFrame(card, line, out _);

    private static ActivatedAbilityDef? ReadFrame(CardEntity card, string line, out Activation activation)
    {
        activation = default;
        if (!Candidate(line) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        var frame = Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(line, card, out _);
        if (frame is null || Activation.Of(frame) is not { } match || Render(frame) != line) return null;
        activation = match;
        return frame;
    }

    private static string Render(ActivatedAbilityDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    protected override string? SelfOf(CardEntity? card) => Affected.ThisObject.ThisCreature.PrintedReference;

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (card is null) return base.UnciteCore(citation);
        var matches = ReadDistinctPrintedLines(card).Where(read => Cite(read) == citation).Distinct().Take(2).ToArray();
        return matches is [var only] ? only : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (FrameOf(reading) is not { } frame) return null;
        var line = Render(frame);
        return reading.Rest is { } face ? $"{face}: {line}" : line;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        FrameOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static ActivatedAbilityDef? FrameOf(LineReading reading)
    {
        if (reading.Family != FamilyName || reading.Self is not { Length: > 0 } self
            || reading.Parameters.Split(';') is not [var partition, var cost, var pump, var keywords, var rider]) return null;

        const string permission = AttackPermissionEffectFamily.Words;
        var effect = (partition, pump, keywords) switch
        {
            (Activated, "", "") => $"{self} {permission}",
            (Beside, not "", "") => $"{self} gets {pump} until end of turn and {permission}",
            (Beside, not "", not "") => $"{self} gets {pump} and gains {keywords} until end of turn. It {permission}",
            _ => null,
        };
        if (effect is null) return null;
        // The citation keeps the self words even when they are the card's printed name (CR 201.5).
        var host = new CardEntity { Name = self, TypeLine = "Creature" };
        var line = $"{cost}: {effect}." + (rider.Length == 0 ? "" : " " + rider);
        var frame = ReadFrame(host, line, out var activation);
        return frame is not null && activation.Parameters == reading.Parameters ? frame : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && Activation.Of(frame) is { } activation
            ? activation.Write(cardName) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && Activation.Of(frame) is not null ? Render(frame) : null;

    private readonly record struct Activation(CostDef Cost, Affected.ThisObject Self, TimingDef Timing,
        EffectDef.ModifyPt? Pump = null, EffectDef.GrantKeywords? Grant = null)
    {
        internal string Parameters
        {
            get
            {
                var renderer = Grammar.Engine.Start();
                var pump = Pump is null ? "" : EffectPhrases.Pair(renderer, Pump.Power, Pump.Toughness);
                var keywords = Grant is null ? "" : EffectPhrases.KeywordList(renderer, Grant.Keywords);
                return $"{(Pump is null ? Activated : Beside)};{renderer.Render(NodeKind.Cost, Cost)};{pump};{keywords};{ActivationRestrictionText.Print(Timing)}";
            }
        }

        internal static Activation? Of(ActivatedAbilityDef frame)
        {
            if (frame is not { Costs: [CostDef.Mana or CostDef.TapPermanents], Targets.Count: 0, FlavorWord: null,
                Boast: false, MaxSpeed: false, ActivatedFrom: null }
                || (frame.Timing != TimingDef.AnyTime && frame.Timing != TimingDef.OncePerTurn))
                return null;
            var permission = frame.Effect as EffectDef.AttackAsThoughNoDefender;
            EffectDef.ModifyPt? pump = null;
            EffectDef.GrantKeywords? grant = null;
            if (frame.Effect is EffectDef.Sequence sequence)
            {
                if (sequence.Steps is [EffectDef.ModifyPt change, EffectDef.AttackAsThoughNoDefender afterPump])
                    (pump, permission) = (change, afterPump);
                else if (sequence.Steps is [EffectDef.ModifyPt first, EffectDef.GrantKeywords keywords,
                    EffectDef.AttackAsThoughNoDefender afterGrant])
                    (pump, grant, permission) = (first, keywords, afterGrant);
            }
            if (permission?.Who is not Affected.ThisObject { PrintedReference: { Length: > 0 } reference } self
                || reference == OwnName || reference.AsSpan().IndexOfAny("\r\n:\"“”;") >= 0
                || (pump is not null && (pump.Who != self || pump.Duration != DurationDef.UntilEndOfTurn
                    || CombatRestrictionThisTurnFamily.WriteQuantity(pump.Power) is null
                    || CombatRestrictionThisTurnFamily.WriteQuantity(pump.Toughness) is null))
                || (grant is not null && (grant.Who != self || grant.Duration != DurationDef.UntilEndOfTurn
                    || grant.Keywords.Count is < 1 or > 2
                    || grant.Keywords.Any(keyword => keyword != new AbilityDef.Keyword(keyword.Name)))))
                return null;
            return new Activation(frame.Costs[0], self, frame.Timing, pump, grant);
        }

        // The subject and the numbers are written as the other this-turn combat effects write them.
        internal AbilitySourceCall? Write(string cardName)
        {
            const string duration = "DurationDef.UntilEndOfTurn";
            var namespaces = new SortedSet<string>(StringComparer.Ordinal);
            if (CombatRestrictionThisTurnFamily.WriteSubject(Self, cardName) is not { } who
                || ActivationCostSource.Write(Cost, cardName, namespaces) is not { } cost) return null;
            var effect = $"new EffectDef.AttackAsThoughNoDefender({who})";
            if (Pump is not null)
            {
                var first = $"new EffectDef.ModifyPt({who}, {CombatRestrictionThisTurnFamily.WriteQuantity(Pump.Power)}, "
                    + $"{CombatRestrictionThisTurnFamily.WriteQuantity(Pump.Toughness)}, {duration})";
                var middle = "";
                if (Grant is not null)
                {
                    var words = string.Join(", ", Grant.Keywords.Select(k => $"new AbilityDef.Keyword({DefinitionLiterals.Literal(k.Name)})"));
                    middle = $"new EffectDef.GrantKeywords({who}, Seq.Of({words}), {duration}), ";
                }
                effect = $"new EffectDef.Sequence(Seq.Of<EffectDef>({first}, {middle}{effect}))";
            }
            var timing = Timing == TimingDef.OncePerTurn ? "TimingDef.OncePerTurn" : "TimingDef.AnyTime";
            var call = $"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({cost}), default,\n"
                + $"            {effect}, {timing}))";
            if (Pump is not null) namespaces.Add("Majik.Core.Layers");
            return AbilitySourceCall.Needing(call, [.. namespaces]);
        }
    }
}
