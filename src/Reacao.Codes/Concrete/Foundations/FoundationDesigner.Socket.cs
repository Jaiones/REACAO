using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

public static partial class FoundationDesigner
{
    private static readonly NormReference Precast = new("ABNT NBR 9062", "2017");

    /// <summary>
    /// Comprimento que as barras do pilar têm para ancorar dentro do cálice e o que elas pedem (NBR 9062:2017, 7.7.2.4): retas, no concreto do
    /// pilar, com metade do embutimento na interface lisa ou rugosa; com chaves, o embutimento todo para a emenda com as do colarinho
    /// (todas na mesma seção; NBR 6118, 9.5.2.2).
    /// </summary>
    public static (double Need, double Room) SocketAnchorage(FoundationSocket socket, double diameter, ConcreteDesignParameters column, double required, double provided)
    {
        ArgumentNullException.ThrowIfNull(socket);
        return socket.Interface == SocketInterface.Keyed ? (Laps.Tension(diameter, column, 100, required, provided), socket.Embedment)
            : (Anchorage.Necessary(diameter, column, required, provided), socket.Embedment / 2);
    }

    /// <summary>
    /// Verificação do cálice gravado (formato 70, ADR 0294) por <see cref="SocketFoundation"/>, nos dois planos de cada combinação do ELU, com os
    /// esforços do topo do colarinho: embutimento, compressão da parede, biela, barras do colarinho e a ancoragem delas na fundação e, na sapata, a
    /// punção sob o pilar. Na flexão oblíqua as armaduras dos dois planos se somam (El Debs, Concreto pré-moldado, 2000, p. 177).
    /// </summary>
    private static MemberCheckResult WithSocket(Foundation f, MemberCheckResult result, IReadOnlyList<FoundationLoad> loads)
    {
        if (f.Socket is not { } s || result.Checks.Count == 0)
            return result;
        var c = f.Columns[0];
        MemberCheckResult Refused(string id, string text, string item) =>
            result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Error, id, text, Precast with { Item = item })] };
        if (c.Round)
            return Refused("CALICE_CIRCULAR", "Cálice de pilar circular: as paredes não foram verificadas.", "7.7");
        var ultimate = loads.Where(l => l.Ultimate).ToList();
        if (ultimate.Count == 0)
            return Refused("CALICE_SEM_ELU", "Sem combinação de estado-limite último: o cálice não foi verificado.", "7.7");
        if (ultimate.FirstOrDefault(l => !(l.N > 1e-6)) is { } pulled)
            return Refused("CALICE_TRACAO", $"O pilar traciona o cálice em {pulled.Combination}: a norma pede embutimento de 2·h e interface que não seja lisa, e essa conta não é feita aqui.", "7.7.2.2");

        var rho = Ratio(f);
        List<SocketRow> rows;
        try
        {
            rows = SocketRows(c, s, f.Fck, ultimate);
        }
        catch (ArgumentException e)
        {
            return Refused("CALICE_MEDIDAS", e.Message, "7.7");
        }

        var punching = f.Kind != FoundationKind.Footing ? [] : rows.Select(r => (r.Load.Combination, P: SocketFoundation.Punching(r.A.Base >= r.B.Base ? r.A : r.B, r.Load.N, r.Ma, r.Va, c.Ap, c.Bp,
            s.Embedment, s.Wall, s.Gap, s.Interface, f.A, f.B, f.H, f.Cover, rho, new ConcreteDesignParameters(f.Fck / 1000), r.Mb + r.Vb * (s.Embedment + f.H)))).ToList();

        var checks = new List<MemberCheck>
        {
            Largest("CALICE_EMBUTIMENTO", "Embutimento do pilar no cálice", "7.7.2.1 e 7.7.2.4", r => r.MinimumEmbedment / s.Embedment, "Lemb,mín ≤ Lemb",
                r => [Sym("Md/(Nd·h)", r.Eccentricity, "", "excentricidade relativa"), Sym("Lemb,mín", r.MinimumEmbedment, "m", "da Tabela 15, e 40 cm"), Sym("Lemb", s.Embedment, "m", "embutimento")]),
            Largest("CALICE_PAREDE", "Compressão na parede do cálice", s.Interface == SocketInterface.Keyed ? "7.7.4.3" : "7.7.3.6", r => r.WallStress / r.WallLimit, "σ ≤ σRd",
                r => [Sym("Hsfd", r.Front, "kN", "no alto da parede frontal, com γn = 1,2"), Sym("σ", r.WallStress / 1000, "MPa", "compressão"), Sym("σRd", r.WallLimit / 1000, "MPa", "limite do concreto mais fraco")]),
        };
        if (s.Interface != SocketInterface.Keyed)
            checks.Add(Largest("CALICE_BIELA", "Biela da parede longitudinal do cálice", "7.7.3.5", r => Math.Max(r.StrutStress / r.StrutLimit, r.TanBeta / 2), "σc ≤ fcd3 e tg β ≤ 2",
                r => [Sym("σc", r.StrutStress / 1000, "MPa", "biela"), Sym("fcd3", r.StrutLimit / 1000, "MPa", "resistência da biela"), Sym("tg β", r.TanBeta, "", "inclinação; acima de 2 a parede é viga em balanço")]));

        var (need, tall) = SocketNeed(rows, s);
        static double Area(double phi) => Math.PI * phi * phi / 4;
        var corner = need.VerticalSteel / (s.Interface == SocketInterface.Keyed ? 2 : 1);
        if (SocketBars.Of(need, c.Ap, c.Bp, s.Embedment, s.Wall, s.Gap, f.Cover, s.Interface) is { } bars)
        {
            var (ring, main) = (2 * bars.TopPairs * Area(bars.TopDiameter), bars.MainPerCorner * Area(bars.MainDiameter));
            var u = Math.Max(need.HorizontalSteel / ring, corner / main);
            checks.Add(new("CALICE_BARRAS", "Barras do colarinho do cálice", Precast with { Item = "7.7.3.5 e 7.7.5" }, tall.Load.Combination, 0, u,
                Step("CALICE_BARRAS", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                    $"Quadros horizontais aos pares: {bars.TopPairs} de φ{bars.TopDiameter * 1000:0.#} c/{bars.TopSpacing * 100:0} no terço de cima e {bars.LowPairs} de φ{bars.LowDiameter * 1000:0.#} c/{bars.LowSpacing * 100:0} abaixo; verticais {bars.MainPerCorner} φ{bars.MainDiameter * 1000:0.#} em cada canto e {bars.WallBars} φ{bars.WallDiameter * 1000:0.#} em cada parede"),
                    "As,h ≤ As,h,ef e As,v ≤ As,v,ef", u,
                    Sym("As,h", need.HorizontalSteel * 1e4, "cm²", "horizontal em cada parede, soma dos dois planos, e a mínima"), Sym("As,h,ef", ring * 1e4, "cm²", "quadros do terço de cima"),
                    Sym("As,v", corner * 1e4, "cm²", "vertical em cada canto, soma dos dois planos, e a mínima"), Sym("As,v,ef", main * 1e4, "cm²", "barras do canto"))));
            // Com o gancho do pé apoiado nas malhas.
            var (length, room) = (bars.MainAnchorage(need, new ConcreteDesignParameters(f.Fck / 1000), s.Interface), f.H - f.Cover - MeshOf(f));
            var ua = room > 0 ? length / room : double.PositiveInfinity;
            checks.Add(new("CALICE_ANCORAGEM", "Ancoragem das barras verticais do colarinho na fundação", Norm with { Item = "9.4.2.5" }, tall.Load.Combination, 0, ua,
                Step("CALICE_ANCORAGEM", "Gancho de 90° no pé, das malhas ao topo da fundação", "ℓb,nec ≤ h − c − malhas", ua,
                    Sym("ℓb,nec", length, "m", "com gancho"), Sym("h − c − malhas", room, "m", "altura sob o colarinho"))));
        }
        else
        {
            checks.Add(new("CALICE_BARRAS", "Barras do colarinho do cálice", Precast with { Item = "7.7.3.5 e 7.7.5" }, tall.Load.Combination, 0, double.PositiveInfinity,
                Step("CALICE_BARRAS", "Nenhum arranjo cabe na parede com este cobrimento: aumente a parede ou o embutimento", "As,h ≤ As,h,ef e As,v ≤ As,v,ef", double.PositiveInfinity,
                    Sym("As,h", need.HorizontalSteel * 1e4, "cm²", "horizontal em cada parede, soma dos dois planos, e a mínima"), Sym("As,v", corner * 1e4, "cm²", "vertical em cada canto, soma dos dois planos, e a mínima"))));
        }

        if (punching.Count > 0 && punching.MaxBy(r => r.P.Utilization) is var (combination, p))
            checks.Add(new("CALICE_PUNCAO", "Punção da sapata sob o pilar no cálice", Norm with { Item = "19.5" }, combination, 0, p.Utilization,
                Step("CALICE_PUNCAO", "Em volta do colarinho e, na interface lisa ou rugosa, também em volta do pilar", "τSd ≤ τRd1", p.Utilization,
                    Sym("x", p.Distance, "m", "do contorno à face"), Sym("F", p.Force, "kN", "força, descontada a reação do solo"),
                    Sym("τSd", p.TauSd / 1000, "MPa", "tensão no contorno"), Sym("τRd1", p.TauRd / 1000, "MPa", "resistência sem armadura de punção"))));
        return result with { Checks = [.. result.Checks, .. checks] };

        MemberCheck Largest(string id, string title, string item, Func<SocketResult, double> ratio, string expression, Func<SocketResult, Reacao.Codes.Trail.TrailSymbol[]> symbols)
        {
            var (load, r, plane) = rows.SelectMany(x => new[] { (x.Load, R: x.A, Plane: "a"), (x.Load, R: x.B, Plane: "b") }).MaxBy(x => ratio(x.R));
            return new(id, title, Precast with { Item = item }, load.Combination, 0, ratio(r), Step(id, $"{title}, no plano de {plane}", expression, ratio(r), symbols(r)));
        }
    }

    private sealed record SocketRow(FoundationLoad Load, double Ma, double Va, double Mb, double Vb, SocketResult A, SocketResult B);

    // Os dois planos do cálice em cada combinação do ELU, pelo concreto mais fraco entre o pilar e o colarinho; o enchimento tem de acompanhar.
    private static List<SocketRow> SocketRows(FoundationColumn c, FoundationSocket s, double fck, IReadOnlyList<FoundationLoad> ultimate)
    {
        var concrete = new ConcreteDesignParameters(Math.Min(fck, c.Fck ?? fck) / 1000);
        return [.. ultimate.Select(l =>
        {
            // O cortante só entra quando aumenta o momento para baixo; no sentido contrário, a favor da segurança, não alivia.
            static (double M, double V) Plane(double m, double v) => (Math.Abs(m), Math.Abs(m) < 1e-9 ? Math.Abs(v) : Math.Max(0, Math.Sign(m) * v));
            var ((ma, va), (mb, vb)) = (Plane(l.Ma, l.Ha), Plane(l.Mb, l.Hb));
            return new SocketRow(l, ma, va, mb, vb, SocketFoundation.Design(l.N, ma, va, c.Ap, c.Bp, s.Embedment, s.Wall, s.Gap, s.Interface, concrete, minimum: false),
                SocketFoundation.Design(l.N, mb, vb, c.Bp, c.Ap, s.Embedment, s.Wall, s.Gap, s.Interface, concrete, minimum: false));
        })];
    }

    private static (SocketResult Need, SocketRow Tall) SocketNeed(List<SocketRow> rows, FoundationSocket s)
    {
        var tall = rows.MaxBy(r => r.A.VerticalSteel + r.B.VerticalSteel)!;
        return (SocketFoundation.WithMinimum(tall.A with
        {
            HorizontalSteel = rows.Max(r => r.A.HorizontalSteel + r.B.HorizontalSteel), VerticalSteel = tall.A.VerticalSteel + tall.B.VerticalSteel,
        }, s.Wall, s.Interface), tall);
    }

    /// <summary>
    /// Barras do colarinho para a lista de ferros, as mesmas de CALICE_BARRAS: quadros de fora fechados com ganchos de 135° e de dentro com
    /// traspasse, e verticais com gancho no pé. Vazia sem cálice, sem combinação do ELU ou quando o cálice não é verificado.
    /// </summary>
    public static IReadOnlyList<BarMark> SocketMarks(Foundation f, IReadOnlyList<FoundationLoad> loads)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(loads);
        var ultimate = loads.Where(l => l.Ultimate).ToList();
        if (f.Socket is not { } s || f.Columns is not [{ Round: false } c, ..] || ultimate.Count == 0 || ultimate.Any(l => !(l.N > 1e-6)))
            return [];
        SocketBars? found;
        try { found = SocketBars.Of(SocketNeed(SocketRows(c, s, f.Fck, ultimate), s).Need, c.Ap, c.Bp, s.Embedment, s.Wall, s.Gap, f.Cover, s.Interface); }
        catch (ArgumentException) { return []; }
        if (found is not { } bars)
            return [];
        var concrete = new ConcreteDesignParameters(f.Fck / 1000);
        var outline = f.Outline(c);
        double Outer(double phi) => 2 * (outline.Ap + outline.Bp - 4 * f.Cover - 2 * phi) + 2 * Math.Max(5 * phi, 0.05);
        // Por dentro, o cobrimento é 1 cm menor (NBR 9062, 7.7.5.6).
        double Inner(double phi) => 2 * (c.Ap + c.Bp + 4 * s.Gap + 4 * (f.Cover - 0.01) + 2 * phi) + Laps.Tension(phi, concrete, 100, 1, 1);
        // Do alto do colarinho às malhas da fundação, com a perna do gancho.
        double Vertical(double phi) => s.Embedment + f.H - 2 * f.Cover - bars.TopDiameter - MeshOf(f) + BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 8 * phi;
        BarMark Mark(string id, double phi, int count, double length) => new($"F{f.Id}.{id}", phi, count, Math.Round(length, 3));
        return [Mark("C1", bars.TopDiameter, bars.TopPairs, Outer(bars.TopDiameter)), Mark("C2", bars.TopDiameter, bars.TopPairs, Inner(bars.TopDiameter)),
            Mark("C3", bars.LowDiameter, bars.LowPairs, Outer(bars.LowDiameter)), Mark("C4", bars.LowDiameter, bars.LowPairs, Inner(bars.LowDiameter)),
            Mark("C5", bars.MainDiameter, 4 * bars.MainPerCorner, Vertical(bars.MainDiameter)), Mark("C6", bars.WallDiameter, 4 * bars.WallBars, Vertical(bars.WallDiameter))];
    }

    // Altura das malhas de baixo: as maiores bitolas gravadas em cada posição, ou duas de φ 10.
    private static double MeshOf(Foundation f) => f.Bars is { Count: > 0 } laid
        ? laid.Where(b => !CapBars.Is(b, CapBars.TopA) && !CapBars.Is(b, CapBars.TopB)).GroupBy(b => b.Position.Trim().ToLowerInvariant()).Sum(g => g.Max(b => b.Diameter)) : 0.02;

    // Taxa da armadura de flexão da sapata, média geométrica das malhas gravadas; sem elas, a mínima de laje.
    private static double Ratio(Foundation f)
    {
        var d = f.H - f.Cover - 0.01;
        double Of(string position, double width) => (f.Bars ?? []).Where(b => b.Position.Trim().Equals(position, StringComparison.OrdinalIgnoreCase))
            .Sum(b => b.Count * Math.PI * b.Diameter * b.Diameter / 4) / (width * d);
        return Math.Sqrt(Of("a", f.B) * Of("b", f.A)) is > 0 and var rho ? rho : SocketFoundation.LeastSlabSteel;
    }
}
