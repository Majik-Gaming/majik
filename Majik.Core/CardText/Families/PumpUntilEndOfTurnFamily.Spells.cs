using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class PumpUntilEndOfTurnFamily
{
    internal const string SpellTeam = "spell-team";
    internal const string SpellTrample = "spell-trample";
    internal const string SpellFirstStrike = "spell-first-strike";
    internal const string SpellGrant = "spell-grant";

    private const string SpellTeamStart = "Creatures you control get +";
    private const string SpellTargetStart = "Target creature gets +";

    private static bool MaySpell(string text) => text.Contains(End, StringComparison.Ordinal)
        && (text.Contains(SpellTeamStart, StringComparison.Ordinal)
            || (text.Contains(SpellTargetStart, StringComparison.Ordinal) && text.Contains(" and gains ", StringComparison.Ordinal)));

    // CR 113.3a, 601.2c, 608.2b, 611.2c: a team spell chooses its group on resolution;
    // a pump and grant share the one announced creature target. A second printed
    // paragraph needs its own reading and the generator checks that it composes.
    private static LineReading? ReadSpell(string text, string? label)
    {
        if (!text.EndsWith(End, StringComparison.Ordinal) || text.Contains('\n')) return null;
        var session = Grammar.Engine.Start();
        var phrase = new Phrase(SliceInfo.Lower(text[..^1]));
        EffectDef? effect;
        if (text.StartsWith(SpellTeamStart, StringComparison.Ordinal))
            effect = session.Read<EffectDef.ModifyPt>(NodeKind.Effect, phrase);
        else if (text.StartsWith(SpellTargetStart, StringComparison.Ordinal))
            effect = session.Read<EffectDef.Sequence>(NodeKind.Effect, phrase);
        else return null;

        if (effect is null || SpellPump.From(new SpellDef(new Seq<TargetSpec>(session.Targets), effect)) is not { } pump
            || pump.Render() != text) return null;
        return new LineReading(FamilyName, pump.Parameters, Rest: label);
    }

    public override SpellDef? DefineSpell(LineReading reading) => SpellPump.From(reading)?.ToFrame();

    // The spell beside another paragraph: a team names no target, and a pumped creature takes the next slot (CR 601.2c).
    EffectDef? ISpellParagraph.ReadIn(LineReading reading, CardEntity face, IGrammar session)
    {
        if (SpellPump.From(reading)?.ToFrame() is not
            { Effect: EffectDef.Sequence { Steps: [EffectDef.ModifyPt pump, EffectDef.GrantKeywords grant] } }) return null;
        var who = new Affected.Target(session.DeclareTarget(TargetSpec.CreaturePermanent));
        return new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.ModifyPt(who, pump.Power, pump.Toughness, pump.Duration),
            new EffectDef.GrantKeywords(who, grant.Keywords, grant.Duration)));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (SpellPump.From(spell) is not { } pump) return null;
        var p = DefinitionLiterals.Number(pump.Power);
        var t = DefinitionLiterals.Number(pump.Toughness);
        if (pump.Keyword is null)
            return new AbilitySourceCall($"Spell(static _ => {{ }}, EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn({p}, {t}))");

        var keyword = DefinitionLiterals.Literal(pump.Keyword);
        return AbilitySourceCall.Needing("Spell(static targets => targets.Target(TargetSpec.CreaturePermanent),\n"
            + $"            new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed({p}), "
            + $"new QuantityDef.Fixed({t}), DurationDef.UntilEndOfTurn),\n"
            + $"                EffectDef.Grant(new Affected.Target(0), {keyword}))))", "Majik.Core.Layers", "Majik.Core.Targeting");
    }

    private readonly record struct SpellPump(int Power, int Toughness, string? Keyword)
    {
        private string Partition => Keyword switch
        {
            null => SpellTeam,
            "Trample" => SpellTrample,
            "First strike" => SpellFirstStrike,
            _ => SpellGrant,
        };

        internal string Parameters => Keyword is null
            ? FormattableString.Invariant($"{Partition};{Power};{Toughness}")
            : FormattableString.Invariant($"{Partition};{Power};{Toughness};{Keyword}");

        internal SpellDef ToFrame() => Keyword is null
            ? new SpellDef(default, EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn(Power, Toughness))
            : new SpellDef(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.Sequence(Seq.Of<EffectDef>(
                Pump(Power, Toughness), EffectDef.Grant(new Affected.Target(0), Keyword))));

        internal string Render()
        {
            var frame = ToFrame();
            var renderer = Grammar.Engine.Start();
            renderer.UseTargets(frame.Targets);
            return SliceInfo.Sentence(renderer.Render(NodeKind.Effect, frame.Effect)) + ".";
        }

        internal static SpellPump? From(LineReading reading)
        {
            if (reading.Family != FamilyName || reading.Self is not null) return null;
            var parts = reading.Parameters.Split(';');
            if (parts.Length is not (3 or 4) || !CanonicalNumber(parts[1], out var p) || !CanonicalNumber(parts[2], out var t))
                return null;
            var keyword = parts.Length == 4 ? parts[3] : null;
            if (keyword is not null && !IsPlainGrant(keyword)) return null;
            var pump = new SpellPump(p, t, keyword);
            return reading.Parameters == pump.Parameters ? pump : null;
        }

        internal static SpellPump? From(SpellDef spell)
        {
            var pump = spell.Effect as EffectDef.ModifyPt;
            string? keyword = null;
            if (spell.Effect is EffectDef.Sequence
                { Steps: [EffectDef.ModifyPt target, EffectDef.GrantKeywords { Keywords: [var grant] }] }
                && IsPlainGrant(grant.Name))
            {
                pump = target;
                keyword = grant.Name;
            }
            if (pump is not { Power: QuantityDef.Fixed { Value: >= 0 } p, Toughness: QuantityDef.Fixed { Value: >= 0 } t })
                return null;
            var read = new SpellPump(p.Value, t.Value, keyword);
            return read.ToFrame() == spell ? read : null;
        }

        private static bool IsPlainGrant(string keyword) =>
            GrantedKeywordFamily.IsPlain(SliceInfo.Lower(keyword)) && SliceInfo.Sentence(SliceInfo.Lower(keyword)) == keyword;
    }
}
