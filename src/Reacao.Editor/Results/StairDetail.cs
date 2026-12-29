using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>Barra da escada: posição, quantidade, bitola e espaçamento (m), e o caminho no corte longitudinal (x na horizontal, z na cota do pé, m).</summary>
/// <param name="Path">Eixo da barra no corte; na de distribuição, vazio (ela é reta, na largura).</param>
/// <param name="Length">Comprimento desenvolvido (m), sem o desconto das dobras.</param>
public sealed record StairBar(string Mark, int Count, double Diameter, double Spacing, double Length, IReadOnlyList<(double X, double Z)> Path)
{
    /// <summary>Negativa de borda, junto à face de cima.</summary>
    public bool Top { get; init; }

    /// <summary>Espera deixada na viga de baixo, emendada com a principal.</summary>
    public bool Starter { get; init; }

    /// <summary>Aço por metro (m²/m).</summary>
    public double PerMeter => Math.PI * Diameter * Diameter / 4 / Spacing;

    /// <summary>Massa das barras da posição (kg).</summary>
    public double Mass => Count * Length * Math.PI * Diameter * Diameter / 4 * 7850;
}

/// <summary>Viga de concreto que apoia uma ponta da escada, no corte: as faces na horizontal e o topo e o fundo na cota do pé (m).</summary>
public sealed record StairBeam(bool End, double X0, double X1, double Top, double Bottom);

/// <summary>Ancoragem da barra principal numa ponta, da face de dentro da viga em diante (NBR 6118:2023, 18.3.2.4.1): o comprimento pedido e o que cabe (m).</summary>
public sealed record StairAnchorage(bool End, double Need, double Room, bool Hook)
{
    public bool Ok => Room >= Need - 1e-9;
}

/// <summary>
/// Barras de um lance: principal embaixo, distribuição e negativa de borda nas duas pontas, com o corte longitudinal do concreto.
/// No encontro do lance com o patamar de cima o canto de baixo é reentrante: a barra tracionada que o contornasse seria empurrada
/// para fora, então ela é trocada por duas que se cruzam e seguem retas, ancoradas (NBR 6118:2023, 18.2.3).
/// </summary>
/// <param name="Outline">Contorno do concreto no corte (m): os degraus por cima e a laje por baixo.</param>
/// <param name="Distribution">Pontos da barra de distribuição no corte.</param>
/// <param name="Notes">O que não coube no arranjo (bitola pequena demais, por exemplo).</param>
public sealed record StairDetail(StairRun Stair, IReadOnlyList<StairBar> Bars, IReadOnlyList<(double X, double Z)> Outline,
    IReadOnlyList<(double X, double Z)> Distribution, IReadOnlyList<string> Notes)
{
    /// <summary>Da face do concreto ao eixo da barra principal, a mesma do dimensionamento (m).</summary>
    public const double Edge = 0.03;

    /// <summary>Volume de concreto do lance com os degraus (m³).</summary>
    public double Volume => Math.Abs(Area(Outline)) * Stair.Width;

    public double SteelMass => Bars.Sum(b => b.Mass);

    /// <summary>Fôrma (m²): fundo, espelhos e as duas laterais.</summary>
    public double Formwork
    {
        get
        {
            // O contorno vai pelos degraus até o último espelho ou a ponta do patamar de cima e volta pelo fundo.
            var last = Outline.ToList().FindLastIndex(p => p.Z >= Stair.End.Z - Stair.Start.Z - 1e-9);
            var bottom = Outline.Skip(last + 1).ToList();
            return (Length(bottom) + Stair.End.Z - Stair.Start.Z) * Stair.Width + 2 * Math.Abs(Area(Outline));
        }
    }

    /// <summary>Vigas de concreto dos apoios; vazia sem elas.</summary>
    public IReadOnlyList<StairBeam> Beams { get; init; } = [];

    /// <summary>Ancoragem em cada viga de <see cref="Beams"/>.</summary>
    public IReadOnlyList<StairAnchorage> Anchorages { get; init; } = [];

    /// <summary>As barras ancoram nos apoios conferidos.</summary>
    public bool Anchored => Anchorages.All(a => a.Ok);

    /// <summary>Escadas do modelo para o quantitativo do concreto; a que não foi dimensionada entra sem barras.</summary>
    public static IReadOnlyList<ConcreteElementQuantity> Quantities(StructuralModel model) => StairChecks.Run(model)
        .Select(c => Of(c, model.Members, model.Plates) is { } d
            ? new ConcreteElementQuantity(c.Stair.Id, d.Volume, d.Formwork, [.. d.Bars.Select(b => new BarMark(b.Mark, b.Diameter, b.Count, b.Length))])
            : new ConcreteElementQuantity(c.Stair.Id, 0, 0, [])).ToList();

    /// <summary>
    /// Viga de concreto da ponta, com o topo na cota da escada; com mais de uma na largura, a mais estreita. Nula quando parte da
    /// largura fica fora de viga de concreto.
    /// </summary>
    private static StairBeam? BeamAt(StairRun s, bool end, IEnumerable<Member> members, IEnumerable<Plate> plates)
    {
        if (!end && s.OnGround)
            return null;
        var on = LineSupports.Of(members, plates, s, end);
        if (s.Width - on.Sum(o => o.To - o.From) > 0.025)
            return null;
        var beams = on.Select(o => o.Member is { } m && ConcreteMemberDesigner.IsConcrete(m.Material) && ConcreteMemberDesigner.WebOf(m) is { } w
            ? (Axis: ((m.Start.X + m.End.X) / 2 - s.Start.X) * (s.End.X - s.Start.X) / s.Span + ((m.Start.Y + m.End.Y) / 2 - s.Start.Y) * (s.End.Y - s.Start.Y) / s.Span, w.B, w.H)
            : default).ToList();
        if (beams.Any(b => b.B <= 0))
            return null;
        var (axis, width, depth) = beams.MinBy(b => b.B);
        var top = end ? s.End.Z - s.Start.Z : 0;
        return new(end, axis - width / 2, axis + width / 2, top, top - depth);
    }

    /// <summary>As barras do lance, ou nulo quando ele não foi dimensionado.</summary>
    /// <param name="members">Barras do modelo; com elas (e <paramref name="plates"/>) as barras entram nas vigas de concreto dos apoios e a
    /// ancoragem é conferida. A viga de baixo já está concretada quando a escada chega: dela saem as esperas.</param>
    public static StairDetail? Of(StairCheck check, IEnumerable<Member>? members = null, IEnumerable<Plate>? plates = null)
    {
        if (check.Flight is not { } flight)
            return null;
        var s = check.Stair;
        var h = s.Thickness;
        var concrete = new ConcreteDesignParameters(s.Fck);
        var slope = s.Riser / s.Tread;
        var alpha = Math.Atan(slope);
        var rise = s.End.Z - s.Start.Z;
        var top = s.Span - s.EndLanding;        // onde o patamar de cima começa
        // Fundo: patamar de baixo, reta do lance e patamar de cima, cada um na sua reta; os cantos são os cruzamentos.
        double Soffit(double x) => (x - s.StartLanding) * slope - h / Math.Cos(alpha);
        double At(double z) => s.StartLanding + (z + h / Math.Cos(alpha)) / slope;
        var low = s.StartLanding > 0 ? At(-h) : 0;
        var high = s.EndLanding > 0 ? Math.Min(At(rise - h), s.Span) : s.Span;

        var outline = new List<(double X, double Z)>();
        if (s.StartLanding > 0)
            outline.AddRange([(0, 0), (s.StartLanding, 0)]);
        else
            outline.Add((0, 0));
        for (var i = 0; i < s.Risers; i++)
        {
            var x = s.StartLanding + i * s.Tread;
            outline.Add((x, (i + 1) * s.Riser));
            if (i < s.Risers - 1)
                outline.Add((x + s.Tread, (i + 1) * s.Riser));
        }

        if (s.EndLanding > 0)
            outline.AddRange([(s.Span, rise), (s.Span, rise - h)]);
        outline.Add((high, Soffit(high)));
        outline.Add((low, Soffit(low)));
        if (s.StartLanding > 0)
            outline.Add((0, -h));

        // Eixo da barra de baixo, paralelo ao fundo.
        double Bar(double x) => Soffit(x) + Edge / Math.Cos(alpha);
        double BarAt(double z) => s.StartLanding + (z + (h - Edge) / Math.Cos(alpha)) / slope;
        // Eixo da barra de cima do lance, sob o canto de dentro dos degraus.
        double Upper(double x) => (x - s.StartLanding) * slope - Edge / Math.Cos(alpha);
        double UpperAt(double z) => s.StartLanding + (z + Edge / Math.Cos(alpha)) / slope;

        var notes = new List<string>();
        var main = Spacing(flight.Main.As, s.BarDiameter, Math.Min(2 * h, 0.20));
        if (main < 0.07)
            notes.Add($"Barra principal a cada {main * 100:0.#} cm: aumente a bitola ou a espessura.");
        if (s.BarDiameter > h / 8 + 1e-9)
            notes.Add("Bitola principal acima de h/8 (NBR 6118:2023, 20.1).");
        var anchor = Anchorage.Necessary(s.BarDiameter, concrete, 1, 1);
        var bars = new List<StairBar>();
        var (below, above) = members is null ? (null, null) : (BeamAt(s, false, members, plates ?? []), BeamAt(s, true, members, plates ?? []));
        if (members is not null && below is null)
            notes.Add(s.OnGround ? "Apoio de baixo no terreno: a espera sai da fundação dele, fora desta conta." : "Apoio de baixo sem viga de concreto em toda a largura: ancoragem não conferida.");
        if (members is not null && above is null)
            notes.Add("Apoio de cima sem viga de concreto em toda a largura: ancoragem não conferida.");
        var anchorages = new List<StairAnchorage>();
        var d0 = h - Edge;
        var provided = Math.PI * s.BarDiameter * s.BarDiameter / 4 / main;
        var (reactionStart, reactionEnd) = s.Reactions(1.4, 1.4);
        var basic = Anchorage.Basic(s.BarDiameter, concrete);
        // Parte da barra em uso a x do eixo do apoio: M decalado de 1,5d (18.3.2.3.1) sobre z = 0,9d.
        double Used(double x, double reaction) => Math.Min(Math.Min(reaction * (x + 1.5 * d0), flight.Md) / (0.9 * d0 * Nbr6118.Fyd(500_000)) / provided, 1);

        // Ponta da barra na viga: reta se couber; senão com gancho a 90° (para cima, ou para baixo quando a laje é fina). Longe da
        // lateral da viga (7 cm ou mais no plano normal ao gancho), 18.3.2.4.1 dispensa o ℓb,mín do gancho e deixa r + 5,5φ e 6 cm.
        List<(double X, double Z)> Anchor(StairBeam beam, Func<double, double> height, double cos)
        {
            var phi = s.BarDiameter;
            var (x, inner) = beam.End ? (beam.X1 - Edge, beam.X0) : (beam.X0 + Edge, beam.X1);
            var used = Used(Math.Max(beam.End ? s.Span - inner : inner, 0), beam.End ? reactionEnd : reactionStart);
            var room = Math.Abs(x - inner) / cos;
            var z = height(x);
            var straight = Anchorage.Necessary(phi, concrete, used, 1);
            var inside = z <= beam.Top - Edge + 1e-9 && z >= beam.Bottom + Edge - 1e-9;
            var radius = BeamDetailing.MandrelDiameter(phi) / 2;
            var leg = radius + 8.5 * phi;
            var up = z + leg <= beam.Top - Edge + 1e-9;
            var hook = inside && room < straight - 1e-9 && (up || z - leg >= beam.Bottom + Edge - 1e-9);
            var need = hook ? Math.Max(Math.Max(0.7 * basic * used, radius + 5.5 * phi), 0.06) : straight;
            anchorages.Add(new(beam.End, need, inside ? room : 0, hook));
            if (!anchorages[^1].Ok)
                notes.Add($"A barra principal NÃO ANCORA no apoio de {(beam.End ? "cima" : "baixo")}: pede {need * 100:0.#} cm e cabem {anchorages[^1].Room * 100:0.#} cm. Use bitola menor ou viga mais larga ou mais alta.");
            return hook ? [(x, z + (up ? leg : -leg)), (x, z)] : [(x, z)];
        }

        int Across(double spacing) => (int)Math.Floor((s.Width - 2 * Edge) / spacing + 1e-9) + 1;
        void Add(double diameter, double spacing, bool upper, params (double X, double Z)[] path) =>
            bars.Add(new($"N{bars.Count + 1}", Across(spacing), diameter, spacing, Length(path), path) { Top = upper });

        // Principal: contorna o canto de baixo (saliente) e, com patamar em cima, segue reta até a face de cima dele e se ancora ali.
        // Com viga embaixo ela começa na face, emendada com a espera.
        double Low(double x) => s.StartLanding > 0 ? Math.Max(Bar(x), -h + Edge) : Bar(x);
        var begin = below is null ? Edge : below.X1 + Edge;
        List<(double X, double Z)> first = [(begin, Low(begin))];
        if (s.StartLanding > 0 && begin < BarAt(-h + Edge))
            first.Add((BarAt(-h + Edge), -h + Edge));
        if (s.EndLanding > 0)
        {
            var bend = Math.Min(BarAt(rise - Edge), s.Span - Edge);
            first.Add((bend, Bar(bend)));
            var straight = Along(BarAt(rise - h + Edge), bend);
            if (bend < s.Span - Edge - 1e-6 && anchor > straight)
                first.Add((Math.Min(bend + anchor - straight, s.Span - Edge), rise - Edge));
        }
        else
        {
            first.AddRange(above is null ? [(s.Span - Edge, Bar(s.Span - Edge))] : Enumerable.Reverse(Anchor(above, Bar, Math.Cos(alpha))));
        }

        Add(s.BarDiameter, main, false, [.. first]);
        if (s.EndLanding > 0)
        {
            // Barra do patamar de cima: do apoio, cruza a do lance e se ancora junto à face de cima dele.
            var z = rise - h + Edge;
            var cross = BarAt(z);
            var bend = Math.Max(UpperAt(z), Edge);
            // O trecho do cruzamento até a face de cima do lance conta na ancoragem; o resto desce junto a essa face.
            var rest = Math.Max(anchor - (cross - bend), 0) * Math.Cos(alpha);
            List<(double X, double Z)> tip = above is null ? [(s.Span - Edge, z)] : Anchor(above, _ => z, 1);
            (double X, double Z)[] path = bend < cross
                ? [.. tip, (bend, z), (Math.Max(bend - rest, Edge), Upper(Math.Max(bend - rest, Edge)))]
                : [.. tip, (Math.Max(cross - anchor, Edge), z)];
            Add(s.BarDiameter, main, false, path);
        }

        if (below is not null)
        {
            // Espera: da viga de baixo até a emenda com a principal, todas na mesma seção (Tabela 9.4, α0t = 2): ℓ0t pelo aço em uso na
            // ponta de dentro da emenda, a mais solicitada (9.5.2.2.1).
            var tip = Anchor(below, Low, s.StartLanding > 0 ? 1 : Math.Cos(alpha));
            var least = Math.Max(Math.Max(0.6 * basic, 15 * s.BarDiameter), 0.20);
            var lap = least;
            for (var i = 0; i < 100; i++)
                lap = Math.Max(2 * basic * Used(begin + lap, reactionStart), least);
            var run = new List<(double X, double Z)> { tip[^1] };
            if (s.StartLanding > 0 && BarAt(-h + Edge) > tip[^1].X)
                run.Add((BarAt(-h + Edge), -h + Edge));
            run.Add((high, Bar(high)));
            var length = Length([.. run.Where(p => p.X < begin), (begin, Low(begin))]) + lap;
            var stop = On(run, length);
            bars.Add(new($"N{bars.Count + 1}", Across(main), s.BarDiameter, main, 0, [.. tip.SkipLast(1), .. run.Where(p => p.X < stop.X - 1e-6), stop]) { Starter = true });
            bars[^1] = bars[^1] with { Length = Length(bars[^1].Path) };
        }

        // Negativa de borda sem continuidade (Tabela 19.1), até 0,15 do vão, com a dobra no apoio.
        var negative = SlabMinimumSteel.PerMeter(SlabSteelPosition.NegativeFreeEdge, h, h - Edge, concrete);
        var (thin, wide) = Choose(negative, Math.Min(2 * h, 0.20));
        var leg = h - 2 * Edge;
        var left = Math.Max(0.15 * s.Span, 2 * Edge);
        var (near, far) = (below is null ? Edge : below.X0 + Edge, above is null ? s.Span - Edge : above.X1 - Edge);
        Add(thin, wide, true, [(near, UpperFace(near) - leg), .. Face(near, left)]);
        Add(thin, wide, true, [.. Face(s.Span - left, far), (far, UpperFace(far) - leg)]);

        // Distribuição por cima da principal, com as mesmas barras no comprimento desenvolvido do vão.
        var (d2, s2) = Choose(flight.Distribution, 0.33);
        var line = Dots(first, s2);
        if (s.EndLanding > 0)
            line = [.. line.Where(p => p.X < BarAt(rise - h + Edge)), .. Dots([(BarAt(rise - h + Edge), rise - h + Edge), (s.Span - Edge, rise - h + Edge)], s2)];
        bars.Add(new($"N{bars.Count + 1}", line.Count, d2, s2, s.Width - 2 * Edge, []));
        return new(s, bars, outline, line, notes) { Beams = [.. new[] { below, above }.OfType<StairBeam>()], Anchorages = anchorages };

        double Along(double a, double b) => (b - a) / Math.Cos(alpha);
        // Face de cima da laje (sem os degraus), no eixo da barra.
        double UpperFace(double x) => Math.Clamp(Upper(x), s.StartLanding > 0 ? -Edge : double.NegativeInfinity, s.EndLanding > 0 ? rise - Edge : double.PositiveInfinity);
        IEnumerable<(double X, double Z)> Face(double a, double b)
        {
            yield return (a, UpperFace(a));
            foreach (var x in new[] { s.StartLanding > 0 ? UpperAt(-Edge) : a, s.EndLanding > 0 ? UpperAt(rise - Edge) : b })
                if (x > a + 1e-6 && x < b - 1e-6)
                    yield return (x, UpperFace(x));
            yield return (b, UpperFace(b));
        }
    }

    /// <summary>Espaçamento para o aço pedido (m²/m), em centímetros inteiros para baixo, até o máximo.</summary>
    private static double Spacing(double steel, double diameter, double max) =>
        Math.Max(Math.Floor(Math.Min(Math.PI * diameter * diameter / 4 / steel, max) * 100 + 1e-6), 1) / 100;

    /// <summary>A menor bitola fina com espaçamento de 12 cm ou mais.</summary>
    private static (double Diameter, double Spacing) Choose(double steel, double max)
    {
        foreach (var d in new[] { 0.005, 0.0063, 0.008 })
            if (Spacing(steel, d, max) is var s && s >= 0.12)
                return (d, s);
        return (0.010, Spacing(steel, 0.010, max));
    }

    /// <summary>Pontos espaçados ao longo do caminho, do começo ao fim.</summary>
    private static List<(double X, double Z)> Dots(IReadOnlyList<(double X, double Z)> path, double spacing)
    {
        var total = Length(path);
        var n = (int)Math.Ceiling(total / spacing - 1e-9);
        return Enumerable.Range(0, n + 1).Select(i => On(path, total * i / n)).ToList();
    }

    private static (double X, double Z) On(IReadOnlyList<(double X, double Z)> path, double at)
    {
        for (var i = 0; i + 1 < path.Count; i++)
        {
            var (a, b) = (path[i], path[i + 1]);
            var l = double.Hypot(b.X - a.X, b.Z - a.Z);
            if (at <= l || i + 2 == path.Count)
                return (a.X + (b.X - a.X) * Math.Min(at / l, 1), a.Z + (b.Z - a.Z) * Math.Min(at / l, 1));
            at -= l;
        }

        return path[^1];
    }

    private static double Length(IReadOnlyList<(double X, double Z)> path) =>
        path.Zip(path.Skip(1), (a, b) => double.Hypot(b.X - a.X, b.Z - a.Z)).Sum();

    private static double Area(IReadOnlyList<(double X, double Z)> p) =>
        p.Select((a, i) => (a, b: p[(i + 1) % p.Count])).Sum(e => e.a.X * e.b.Z - e.b.X * e.a.Z) / 2;
}
