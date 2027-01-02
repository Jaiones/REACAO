using System.Globalization;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    // Recusas do pilar que uma seção maior resolve.
    private static readonly HashSet<string> SectionRefusals = ["PILAR_FINO", "PILAR_ESBELTO", "PILAR_INSTAVEL", "PILAR_PAREDE_ESBELTO"];

    // O que uma seção maior não muda: o deslocamento do prédio e as ancoragens, que dependem da altura da viga e da fundação.
    private static bool BySection(string id) => !id.StartsWith("DESLOCAMENTO_", StringComparison.Ordinal) && !id.StartsWith("ANCORAGEM_", StringComparison.Ordinal);

    /// <summary>
    /// Nota do pilar retangular ou circular que não passa: a menor seção, de 5 em 5 cm, que atende às mesmas verificações com os mesmos
    /// esforços e armadura automática, e a menor que mantém um dos lados. Entram também os limites do
    /// detalhamento (bitola, armadura máxima e emenda); a ancoragem, não. Com armadura gravada, primeiro diz se a seção de hoje atende com
    /// a automática. Nulo quando o pilar passa ou o problema não é da seção (deslocamento do prédio, ancoragem, dados que faltam).
    /// shortcut: os esforços são os do cálculo feito; a seção maior atrai mais momento, e a nota manda calcular de novo.
    /// </summary>
    private static CriteriaIssue? LargerColumn(StructuralModel model, Member m, MemberCheckResult r, IDesignForces forces) =>
        r.Checks.Any(c => c.Utilization > 1 && BySection(c.Id)) || r.Notes.Any(n => SectionRefusals.Contains(n.Id)) ? SearchSection(model, m, r, forces, false).Note : null;

    /// <summary>A menor seção em que também as barras ancoram, para quem só reprova por isso; nulo sem nenhuma.</summary>
    private static string? LargerSection(StructuralModel model, Member m, MemberCheckResult r, IDesignForces forces) => SearchSection(model, m, r, forces, true).Found;

    private static (CriteriaIssue? Note, string? Found) SearchSection(StructuralModel model, Member m, MemberCheckResult r, IDesignForces forces, bool anchorage)
    {
        if (m.Section.Bounds is not { } box || !m.IsPrismatic || CoreOf(m) is not null)
            return default;
        var combinations = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var circle = CircleOf(m) is not null;
        var (b, h) = (box.YMax - box.YMin, box.ZMax - box.ZMin);
        // Pilar-parede só para quem já é.
        var wall = !circle && Math.Max(b, h) >= 5 * Math.Min(b, h) - 1e-9;
        static string Cm(double v) => (v * 100).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"));
        // Menor lado primeiro; quando os lados seguem X e Y, diz qual é qual.
        string Size(double y, double z) => circle ? $"Ø{Cm(y)} cm" : $"{Cm(Math.Min(y, z))} × {Cm(Math.Max(y, z))} cm";
        var axes = m.LocalAxes();
        var alongX = Math.Abs(axes[1, 0]) > 0.999 ? true : Math.Abs(axes[1, 1]) > 0.999 ? false : (bool?)null;
        string Name(double y, double z) => Size(y, z)
            + (!circle && alongX is { } x && Math.Abs(y - z) > 1e-6 ? $", com {Cm(x ? y : z)} cm em X" : "");

        bool Passes(double y, double z) => PassesAs(y, z, anchorage);
        bool PassesAs(double y, double z, bool anchored)
        {
            if (!wall && !circle && Math.Max(y, z) >= 5 * Math.Min(y, z) - 1e-9)
                return false;
            var (area, iy, iz) = circle ? (Math.PI * y * y / 4, Math.PI * Math.Pow(y, 4) / 64, Math.PI * Math.Pow(y, 4) / 64) : (y * z, y * z * z * z / 12, z * y * y * y / 12);
            var other = m.WithSection(new Section(Size(y, z), area, iy, iz, 0) { Bounds = new SectionBounds(-y / 2, y / 2, -z / 2, z / 2) });
            var trial = model.WithMember(other);
            return CheckMember(trial, other, forces, combinations).Status == CheckStatus.Ok
                && ColumnFrame(trial, m.Id, forces)?.Detail.Checks.All(c => c.Ok || !anchored && !BySection(c.Id)) != false;
        }

        (CriteriaIssue?, string?) Note(string text, string? least = null) => (new(CriteriaIssueKind.Note, "PILAR_SECAO_MINIMA", text), least);
        if (model.Reinforcements.Any(x => x.Member == m.Id) && Passes(b, h))
            return Note($"A seção de {Size(b, h)} atende com a armadura automática: o que não passa são as barras gravadas.");

        // O lado de hoje e os múltiplos de 5 cm acima dele, até o dobro do maior lado (60 cm no mínimo).
        var top = Math.Max(2 * Math.Max(b, h), 0.60);
        double[] Sides(double from) => [from, .. Enumerable.Range(1, (int)Math.Round(top / 0.05)).Select(i => i * 0.05).Where(v => v > from + 1e-6)];
        // Menor lado da lista que passa, por bissecção: a seção maior resiste mais com os mesmos esforços.
        static double? Least(double[] sides, Func<double, bool> passes)
        {
            var (from, to) = (0, sides.Length);
            while (from < to)
            {
                var middle = (from + to) / 2;
                if (passes(sides[middle]))
                    to = middle;
                else
                    from = middle + 1;
            }

            return from < sides.Length ? sides[from] : null;
        }

        string found;
        (double Y, double Z) chosen;
        if (circle)
        {
            if (Least(Sides(b), d => Passes(d, d)) is not { } d1)
                return Note(None());
            (found, chosen) = (Name(d1, d1), (d1, d1));
        }
        else
        {
            (double B, double H)? best = null, keepB = null, keepH = null;
            var heights = Sides(h);
            foreach (var y in Sides(b))
            {
                // Só interessa o que gasta menos concreto que o já achado.
                var limit = best is { } k ? k.B * k.H / y - 1e-9 : double.PositiveInfinity;
                if (Least([.. heights.Where(z => z < limit && (wall || z < 5 * y - 1e-9))], z => Passes(y, z)) is not { } z1)
                    continue;
                best = (y, z1);
                if (y == b)
                    keepB = best;
            }

            if (best is not { } least)
                return Note(None());
            if (Least([.. Sides(b).Where(y => wall || y < 5 * h - 1e-9)], y => Passes(y, h)) is { } y1)
                keepH = (y1, h);
            chosen = least;
            var others = new[] { keepB, keepH }.OfType<(double B, double H)>().Where(x => x != least).ToList();
            found = Name(least.B, least.H) + (others.Count == 0 ? "" : $"; mantendo um lado, {string.Join(" ou ", others.Select(x => Name(x.B, x.H)).Distinct())}");
        }

        var foot = m.Start.Z <= m.End.Z ? m.Start : m.End;
        var below = model.Members.Any(o => o.Id != m.Id && (o.Start.Id == foot.Id || o.End.Id == foot.Id) && Above(model, o)?.Id == m.Id && model.EffectiveDesign(o).Role == MemberRole.Column);
        return Note($"Este pilar de {Size(b, h)} não passa. Menor seção que atende com os mesmos esforços, de 5 em 5 cm: {found}. Troque a seção e calcule de novo, porque os esforços mudam com ela."
            + (below ? " Confira também o lance de baixo, que não deve ser menor." : "")
            + (!r.Checks.Any(c => c.Utilization > 1 && c.Id.StartsWith("ANCORAGEM_", StringComparison.Ordinal)) ? ""
                : PassesAs(chosen.Y, chosen.Z, true) ? " Com ela as barras também ancoram." : " Com ela as barras ainda não ancoram: falta altura na fundação ou na viga."), found);

        // A taxa no pé do lance de cima usa a seção dele: aumentar só este não a baixa.
        string None() => Above(model, m) is { } up && r.Checks.Where(c => c.Utilization > 1 && BySection(c.Id)).All(c => c.Id == "AS_MAXIMA_EMENDA")
            ? $"O excesso de armadura na emenda é no pé do lance de cima (barra {up.Id}), e aumentar só este pilar de {Size(b, h)} não resolve: aumente o lance de cima, e este junto, e calcule de novo."
            : $"Este pilar de {Size(b, h)} não passa, e nenhuma seção com lados até {Cm(top)} cm resolve com os mesmos esforços: reveja o travamento do pilar, as cargas e as peças que chegam nele.";
    }
}
