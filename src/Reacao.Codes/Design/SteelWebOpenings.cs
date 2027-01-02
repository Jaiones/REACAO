using System.Globalization;
using Reacao.Codes.Methods;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>
/// Furos na alma (formato 47) da viga de aço I em pé: a dispensa da NBR 8800:2024, F.3 (que F.4 estende à viga mista) ou, fora
/// dela, a verificação da seção com a abertura por <see cref="WebOpeningBeam"/>. O furo fora do alcance do procedimento volta
/// como pendência, com o motivo.
/// </summary>
internal static class SteelWebOpenings
{
    private static string F(double v) => v.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR"));

    /// <param name="length">Comprimento da peça (ou da barra, sem peça).</param>
    /// <param name="shearRd">Cortante resistente da alma cheia.</param>
    /// <param name="composite">Viga mista: só a dispensa de F.4 vale.</param>
    /// <param name="bending">Maior flexão em x para a flambagem lateral: combinação, esforços, L_b e C_b; nulo sem flexão.</param>
    public static (List<MemberCheck> Checks, List<CriteriaIssue> Notes) Check(Member m, ISection s, SteelGrade steel, double weakPlastic, DesignPiece? piece, double length,
        IReadOnlyList<string> combinations, IDesignForces forces, double shearRd, bool composite, (string C, SectionForces F, double Lb, double Cb)? bending)
    {
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();
        var pending = new List<string>();
        var lines = combinations.Select(c => (Name: c, Line: forces.Stations(m.Id, c))).Where(t => t.Line.Count > 0).ToList();
        double ToPiece(double x) => piece?.ToPiece(x) ?? x;
        // As aberturas da peça inteira, com o centro em x da peça, para a distância entre vizinhas.
        var along = piece is null ? m.WebOpenings.Select(o => (X: o.Position, O: o)).ToList()
            : piece.Parts.SelectMany(p => p.Openings.Select(o => (X: p.Offset + (p.Reversed ? p.Length - o.Position : o.Position), O: o))).ToList();
        var root = Math.Sqrt(steel.E / steel.Fy);
        var compact = (s.D - 2 * s.Tf) / s.Tw <= 2.44 * root && s.Bf / (2 * s.Tf) <= 0.31 * root;
        var spanShear = SimpleSpanShear();

        foreach (var o in m.WebOpenings.OrderBy(o => o.Position))
        {
            var title = $"Furo na alma em x = {F(o.Position)} m";
            if (Exempt(o) is { } shear)
            {
                var half = shearRd / 2;
                checks.Add(new MemberCheck("FURO.nbr8800", title, Nbr8800.Ref("F.3"), shear.C, shear.F.X, Math.Abs(shear.F.Vz) / half, new CalcStep
                {
                    Id = "FURO.nbr8800",
                    Title = "Furo redondo dispensado de cálculo",
                    Formula = "V_Sd no apoio ≤ 0,5·V_Rd",
                    Symbols = [new("V_Sd", Math.Abs(shear.F.Vz), "kN", "cortante no apoio"), new("V_Rd", shearRd, "kN", "cortante resistente da alma cheia")],
                    Value = half,
                    Unit = "kN",
                    Norm = Nbr8800.Ref("F.3"),
                    Verdict = new TrailVerdict(true, Math.Abs(shear.F.Vz) / half),
                    Comment = "Viga biapoiada com carga uniforme e furo redondo sem reforço no terço médio da altura e nos dois quartos centrais do vão.",
                }) { Forces = shear.F });
                continue;
            }

            if (composite)
            {
                pending.Add($"x = {F(o.Position)} m: viga mista fora da dispensa de F.3 e F.4");
                continue;
            }

            var g = Geometry(o);
            var demand = lines.Select(t => (C: t.Name, F: At(t.Name, t.Line, o.Position))).ToList();
            var why = WebOpeningBeam.OutOfRange(s, steel, g, demand.Max(t => Math.Abs(t.F.My) / Math.Max(Math.Abs(t.F.Vz) * s.D, 1e-9))).ToList();
            var (from, to) = (o.Position - o.Width / 2, o.Position + o.Width / 2);
            var nearLoad = compact ? s.D / 2 : s.D;
            var atLoad = lines.FirstOrDefault(t => Jumps(t.Name, t.Line, Math.Max(0, from - nearLoad), Math.Min(m.Length, to + nearLoad)));
            if (from < (End(0) ? s.D : nearLoad) - 1e-9 || m.Length - to < (End(m.Length) ? s.D : nearLoad) - 1e-9)
                why.Add("borda a menos de d da ponta da peça, ou de d/2 a d de um nó no meio dela");
            if (atLoad.Name is not null)
                why.Add($"carga concentrada sobre a abertura ou a menos de {F(nearLoad)} m da borda");
            if (demand.Any(t => Math.Abs(t.F.N) > 0.05 * s.Area * steel.Fy || Math.Abs(t.F.Mz) > 0.05 * weakPlastic * steel.Fy || Math.Abs(t.F.Vy) > 0.05 * shearRd))
                why.Add("força normal ou flexão lateral acima de 5 % da resistência da seção");
            var ratio = demand.Max(t => Math.Abs(t.F.Vz)) / shearRd;
            var x = ToPiece(o.Position);
            foreach (var n in along.Where(n => !ReferenceEquals(n.O, o)))
                if (Math.Abs(n.X - x) - (n.O.Width + o.Width) / 2 < WebOpeningBeam.ClearSpacing(g, Geometry(n.O), ratio) - 1e-9)
                    why.Add($"perto demais da abertura em {F(n.X)} m");
            if (why.Count > 0)
            {
                pending.Add($"x = {F(o.Position)} m: {string.Join("; ", why)}");
                continue;
            }

            var (at, trail) = demand.Select(t => (t, WebOpeningBeam.Check(s, steel, g, new OpeningForces(t.F.My, t.F.Vz)))).MaxBy(t => t.Item2.Verdict!.Utilization);
            checks.Add(new MemberCheck("FURO.nbr8800", title, trail.Norm!, at.C, o.Position, trail.Verdict!.Utilization, trail) { Forces = at.F });
            if (!g.Circular && o.CornerRadius < WebOpeningBeam.MinCornerRadius(s.Tw) - 1e-9)
                notes.Add(new(CriteriaIssueKind.Note, "FURO_RAIO_DOS_CANTOS", $"Furo na alma em x = {F(o.Position)} m: arredonde os cantos com raio de {F(WebOpeningBeam.MinCornerRadius(s.Tw) * 1000)} mm ou mais.", Nbr8800.Ref("F.2")));
        }

        // Flambagem lateral com torção com o J reduzido pela maior abertura (eq. 5-21), no trecho que governa a flexão.
        if (!composite && bending is { } b && along.Min(n => WebOpeningBeam.TorsionFactor(s, Geometry(n.O), b.Lb)) is < 1 and var factor)
        {
            var trail = Nbr8800Flexure.Resistance(s with { J = s.J * factor }, steel, b.Lb, b.Cb, Math.Abs(b.F.My)).Trail;
            trail.Id = "FURO.nbr8800.flt";
            trail.Title = "Furo na alma: flexão com a torção reduzida";
            trail.Comment = $"Constante de torção multiplicada por {F(factor)} por causa da abertura (Veríssimo, 1996, eq. 5-21).";
            checks.Add(new MemberCheck(trail.Id, trail.Title, trail.Norm ?? Nbr8800.Ref("F.2"), b.C, b.F.X, trail.Verdict?.Utilization ?? 0, trail) { Forces = b.F });
        }

        if (pending.Count > 0)
            notes.Add(new(CriteriaIssueKind.Note, PendingChecks.WebOpeningsNote, $"Furo(s) na alma não verificado(s) ({string.Join(" | ", pending)}): as demais verificações valem para a seção cheia.", Nbr8800.Ref("Anexo F")));
        return (checks, notes);

        bool End(double x) => piece is null || ToPiece(x) < 1e-6 || ToPiece(x) > length - 1e-6;

        SectionForces At(string c, IReadOnlyList<SectionForces> line, double x)
        {
            if (forces.ForcesAt(m.Id, c, x) is { } f)
                return f;
            var (a, b) = (line.LastOrDefault(p => p.X <= x + 1e-9) ?? line[0], line.FirstOrDefault(p => p.X >= x - 1e-9) ?? line[^1]);
            var t = b.X - a.X < 1e-9 ? 0 : (x - a.X) / (b.X - a.X);
            double L(double p, double q) => p + t * (q - p);
            return new(x, L(a.N, b.N), L(a.Vy, b.Vy), L(a.Vz, b.Vz), L(a.T, b.T), L(a.My, b.My), L(a.Mz, b.Mz));
        }

        // Salto da cortante (carga concentrada) entre duas seções: um passo bem maior que os outros.
        bool Jumps(string c, IReadOnlyList<SectionForces> line, double a, double b)
        {
            const int Steps = 20;
            var v = Enumerable.Range(0, Steps + 1).Select(i => At(c, line, a + (b - a) * i / Steps).Vz).ToList();
            var d = Enumerable.Range(0, Steps).Select(i => Math.Abs(v[i + 1] - v[i])).Order().ToList();
            return d[^1] > 3 * d[Steps / 2] + 0.01 * shearRd;
        }

        // Cortante no apoio da viga biapoiada com carga uniforme em todas as combinações (F.3-a); nulo nas outras. Só na barra sem peça.
        (string C, SectionForces F)? SimpleSpanShear()
        {
            if (piece is not null || lines.Count == 0)
                return null;
            (string C, SectionForces F)? worst = null;
            foreach (var (name, line) in lines)
            {
                var p = Enumerable.Range(0, 9).Select(i => At(name, line, m.Length * i / 8)).ToList();
                var (v, top) = (Math.Max(Math.Abs(p[0].Vz), Math.Abs(p[8].Vz)), p.Max(f => Math.Abs(f.My)));
                if (Math.Max(Math.Abs(p[0].My), Math.Abs(p[8].My)) > 0.01 * top || Math.Abs(p[0].Vz + p[8].Vz) > 0.02 * v
                    || Enumerable.Range(1, 7).Any(i => Math.Abs(p[i].Vz - (p[0].Vz + (p[8].Vz - p[0].Vz) * i / 8)) > 0.02 * v)
                    || p.Any(f => Math.Abs(f.N) > 0.01 * s.Area * steel.Fy))
                    return null;
                var end = Math.Abs(p[0].Vz) >= Math.Abs(p[8].Vz) ? p[0] : p[8];
                if (worst is null || Math.Abs(end.Vz) > Math.Abs(worst.Value.F.Vz))
                    worst = (name, end);
            }

            return worst;
        }

        // F.3: nulo quando a abertura pede cálculo. A relação da mesa não vale para a viga mista (F.4).
        (string C, SectionForces F)? Exempt(MemberWebOpening o) =>
            spanShear is { } v && o.Shape == WebOpeningShape.Circle && o.Reinforcement is null
            && s.H / s.Tw <= 3.76 * root && (composite || s.Bf / (2 * s.Tf) <= 0.38 * root)
            && Math.Abs(o.Offset) + o.Height / 2 <= s.D / 6 + 1e-9
            && Math.Abs(o.Position - m.Length / 2) + o.Width / 2 <= m.Length / 4 + 1e-9
            && m.WebOpenings.All(n => ReferenceEquals(n, o) || Math.Abs(n.Position - o.Position) >= 2.5 * Math.Max(n.Width, o.Width) - 1e-9)
            && Math.Abs(v.F.Vz) <= 0.5 * shearRd ? v : null;
    }

    private static WebOpeningGeometry Geometry(MemberWebOpening o) =>
        new(o.Width, o.Height, o.Offset, o.Shape == WebOpeningShape.Circle, o.Reinforcement?.Width ?? 0, o.Reinforcement?.Thickness ?? 0, o.Reinforcement?.Extension ?? 0, o.Reinforcement?.BothSides ?? true);
}
