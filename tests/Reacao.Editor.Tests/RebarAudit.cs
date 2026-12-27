using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Results;
using Reacao.Interop.Revit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Conferência por fora das armaduras de concreto: lê as barras como saem no pacote do Revit, só como linhas no espaço, e
/// compara com uma conta própria (não usa as rotinas de flexão, cortante, detalhamento nem as linhas de verificação):
/// momento resistente em cada seção contra os esforços do cálculo, estribos, barra fora do concreto e cobrimento.
/// O pedido é um limite inferior (sem 2ª ordem local nem armadura mínima de fissuração): o que ela acusa falta mesmo.
/// </summary>
internal static class RebarAudit
{
    /// <summary>Defeito, peça, lugar, o pedido e o que há (kN·m, kN·m/m, cm²/m ou mm, conforme o tipo).</summary>
    internal sealed record Finding(string Kind, string Element, string Where, double Required, double Provided);

    private const double Fyd = 500e3 / 1.15;

    /// <summary>Um conjunto de barras iguais; Points é a linha de eixo da primeira.</summary>
    private sealed record Set(string Element, string Mark, double Phi, bool Stirrup, Vector3[] Points, Vector3 Dir, int Count, double Spacing, double Radius, double Cover)
    {
        public double Area => Math.PI * Phi * Phi / 4;
        public IEnumerable<Vector3> Shifts => Enumerable.Range(0, Count).Select(i => Dir * (i * Spacing));
    }

    private sealed record Box(string Name, Vector3 O, Vector3 X, Vector3 Y, Vector3 Z, double X0, double X1, double B, double H, double Radius)
    {
        /// <summary>Trecho livre do pilar: fora da altura das vigas que chegam nas pontas.</summary>
        public (double From, double To) Clear { get; init; }

        /// <summary>Comprimento da barra, de nó a nó.</summary>
        public double Length { get; init; }

        /// <summary>Cobrimento do pilar (NaN nas vigas): a barra do lance de baixo que entra no de cima responde ao de cima.</summary>
        public double Cover { get; init; } = double.NaN;

        /// <summary>Sem o trecho do nó de cima para cima (a altura das vigas que chegam nele, já no piso do lance de cima).</summary>
        public bool WithinSpan(Vector3 p) => (X.Z >= 0 ? Local(p).X < Length - 0.005 : Local(p).X > 0.005) && Contains(p);

        public (double X, double Y, double Z) Local(Vector3 p) => (Vector3.Dot(p - O, X), Vector3.Dot(p - O, Y), Vector3.Dot(p - O, Z));

        public bool Contains(Vector3 p)
        {
            var (x, y, z) = Local(p);
            return x >= X0 && x <= X1 && (Radius > 0 ? y * y + z * z <= Radius * Radius : Math.Abs(y) <= B / 2 && Math.Abs(z) <= H / 2);
        }
    }

    private sealed record Prism(Vector3[] Outline, double Top, double Bottom)
    {
        public bool Contains(Vector3 p) => p.Z <= Top && p.Z >= Bottom && InPlan(p);

        public bool InPlan(Vector3 p)
        {
            var inside = false;
            for (int i = 0, j = Outline.Length - 1; i < Outline.Length; j = i++)
            {
                var (a, b) = (Outline[i], Outline[j]);
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }

            return inside;
        }
    }

    internal static List<Finding> Check(StructuralModel model, ResultSet set)
    {
        var forces = new ResultDesignForces(set);
        var package = RevitRebars.AddTo(RevitExchange.Export(model).Package, model, forces, set);
        var found = new List<Finding>();
        var members = model.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material) && m.Section.Bounds is not null).ToList();
        var boxes = members.ToDictionary(m => m.Id, m => BoxOf(model, m, members));
        var prisms = package.Slabs.Select(s => (Slab: s, Prism: new Prism([.. s.Outline.Select(P)], s.Outline[0].Z, s.Outline[0].Z - s.Thickness))).ToList();
        // Laje: o primeiro critério de concreto do projeto, como na verificação das lajes.
        var slabCover = (model.DesignCriteria.FirstOrDefault(c => c.Material is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete)?.Options is { } o
            ? ConcreteCriteria.FromOptions(o) : ConcreteCriteria.Default).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);

        // As esperas da fundação têm o cobrimento do pilar que nasce ali.
        static bool Dowel(RevitRebar r) => r.Mark.Contains(".E", StringComparison.Ordinal) || r.Mark.Contains(".T", StringComparison.Ordinal);
        var columnCover = CoverOf(model, members.FirstOrDefault(m => Column(model, m)), CoverElement.BeamOrColumn);
        var bars = package.Rebars.SelectMany(r => SetsOf(r, (members.FirstOrDefault(m => m.Id == r.Bar) is { } m && Column(model, m) ? "pilar " : "viga ") + r.Bar,
                CoverOf(model, members.FirstOrDefault(m => m.Id == r.Bar), CoverElement.BeamOrColumn)))
            .Concat(package.Slabs.SelectMany(s => s.Rebars.SelectMany(r => SetsOf(r, (s.Foundation ? "fundação " : "laje ") + s.Number,
                s.Foundation && !Dowel(r) ? model.Foundations.First(f => f.Id == s.Number).Cover : s.Foundation ? columnCover : slabCover)))).ToList();

        Place(bars, boxes.Values, [.. prisms.Select(p => p.Prism)], found);
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        foreach (var m in members)
        {
            var fck = ConcreteMemberDesigner.FckOf(m.Material) ?? 25;
            if (Column(model, m))
                Columns(m, boxes[m.Id], bars, forces, ultimate, fck, found);
            else if (Math.Abs(m.LocalAxes()[0, 2]) < 0.1)
                Beams(model, m, boxes, members, bars, forces, ultimate, fck, prisms.Any(p => !p.Slab.Foundation && Beside(p.Prism, boxes[m.Id])), found);
        }

        Slabs(model, set, ultimate, prisms, boxes.Values, bars, found);
        Footings(model, set, ultimate, bars, found);
        return found;
    }

    private static Vector3 P(RevitPoint p) => new(p.X, p.Y, p.Z);

    /// <summary>O conjunto de barras fora de passo (<see cref="RevitRebar.Places"/>) entra barra por barra, cada uma no lugar dela.</summary>
    private static IEnumerable<Set> SetsOf(RevitRebar r, string element, double cover)
    {
        Set Of(IReadOnlyList<RevitPoint> points, int count) =>
            new(element, r.Mark, r.Diameter, r.Stirrup || r.HookAngle != 0, [.. points.Select(P)], P(r.Direction), count, r.Spacing, r.Radius, cover);
        return r.Places.Count == 0 ? [Of(r.Points, r.Count)] : r.Places.Prepend(r.Points).Select(points => Of(points, 1));
    }

    private static bool Column(StructuralModel model, Member m) => model.EffectiveDesign(m).Role == MemberRole.Column;

    private static double CoverOf(StructuralModel model, Member? m, CoverElement element) =>
        (m is null ? ConcreteCriteria.Default : ConcreteCriteria.For(model, m)).NominalCover(ConcreteKind.Reinforced, element);

    private static Box BoxOf(StructuralModel model, Member m, List<Member> all)
    {
        var a = m.LocalAxes();
        Vector3 Axis(int i) => new(a[i, 0], a[i, 1], a[i, 2]);
        var r = m.Section.Bounds!;
        var (b, h) = (r.YMax - r.YMin, r.ZMax - r.ZMin);
        var (o0, o1) = m.Placement is { IsNeutral: false } p ? p.AxisOffsets(m, r) : (Vector3.Zero, Vector3.Zero);
        var circle = Math.Abs(b - h) < 1e-3 * b && Math.Abs(m.Section.Area - Math.PI * b * b / 4) < 0.01 * m.Section.Area;
        var (x0, x1) = (0.0, m.Length);
        var clear = (From: 0.0, To: m.Length);
        if (Column(model, m))
        {
            // O nó: o pilar vai até a face de cima e a de baixo das vigas que chegam nele.
            foreach (var (node, start) in new[] { (m.Start, true), (m.End, false) })
            {
                foreach (var v in all.Where(o => o.Id != m.Id && !Column(model, o) && (o.Start.Id == node.Id || o.End.Id == node.Id)))
                {
                    var (v0, v1) = v.Placement is { IsNeutral: false } q ? q.AxisOffsets(v, v.Section.Bounds) : (Vector3.Zero, Vector3.Zero);
                    var (mid, half) = ((v.Start.Id == node.Id ? v0 : v1).Z, (v.Section.Bounds!.ZMax - v.Section.Bounds.ZMin) / 2);
                    var out1 = start == Axis(0).Z > 0 ? half - mid : half + mid;
                    (x0, x1) = start ? (Math.Min(x0, -out1), x1) : (x0, Math.Max(x1, m.Length + out1));
                    var inside = 2 * half - out1;
                    clear = start ? (Math.Max(clear.From, inside), clear.To) : (clear.From, Math.Min(clear.To, m.Length - inside));
                }
            }
        }

        else
        {
            // A viga atravessa o pilar em que chega (mais larga que ele, a barra passa por fora do pilar, dentro da viga).
            foreach (var (node, start) in new[] { (m.Start, true), (m.End, false) })
            {
                foreach (var v in all.Where(o => Column(model, o) && (o.Start.Id == node.Id || o.End.Id == node.Id)))
                {
                    var (c, q) = (v.LocalAxes(), v.Section.Bounds!);
                    double Along(int i) => Math.Abs(c[i, 0] * a[0, 0] + c[i, 1] * a[0, 1] + c[i, 2] * a[0, 2]);
                    var half = (Along(1) * (q.YMax - q.YMin) + Along(2) * (q.ZMax - q.ZMin)) / 2;
                    (x0, x1) = start ? (Math.Min(x0, -half), x1) : (x0, Math.Max(x1, m.Length + half));
                }
            }
        }

        return new Box((Column(model, m) ? "pilar " : "viga ") + m.Id, m.StartPoint + (o0 + o1) * 0.5, Axis(0), Axis(1), Axis(2), x0, x1, b, h, circle ? b / 2 : 0) { Clear = clear, Length = m.Length, Cover = Column(model, m) ? CoverOf(model, m, CoverElement.BeamOrColumn) : double.NaN };
    }

    // Barra dentro do concreto (da peça ou das vizinhas em que ela entra) e com o cobrimento, em pontos ao longo dela; 5 mm de
    // folga, a tolerância de execução com controle rigoroso (7.4.7.4).
    private static void Place(List<Set> bars, IEnumerable<Box> boxes, List<Prism> prisms, List<Finding> found)
    {
        var solids = boxes.ToList();
        foreach (var set in bars)
        {
            // Só as peças perto do conjunto (esfera em volta de cada um).
            var ends = set.Points.SelectMany(p => new[] { p, p + set.Dir * ((set.Count - 1) * set.Spacing) }).ToList();
            var mid = ends.Aggregate(Vector3.Zero, (x, y) => x + y) * (1.0 / ends.Count);
            var around = ends.Max(p => (p - mid).Length) + set.Radius + 0.3;
            var near = solids.Where(s => (s.O + s.X * ((s.X0 + s.X1) / 2) - mid).Length < around + (s.X1 - s.X0 + s.B + s.H) / 2).ToList();
            var plates = prisms.Where(s => s.Top > mid.Z - around && s.Bottom < mid.Z + around).ToList();
            bool In(Vector3 p) => near.Any(s => s.Contains(p)) || plates.Any(s => s.Contains(p));
            double Clear(Vector3 p, Vector3 w)
            {
                var t = 0.0;
                while (t < set.Phi / 2 + set.Cover && In(p + w * t))
                    t += 0.001;
                return t - set.Phi / 2;
            }

            var points = set.Radius > 0
                ? Enumerable.Range(0, 9).Select(k => Around(set.Points[0], set.Dir, set.Radius, k * Math.PI / 4)).ToArray()
                : set.Stirrup && set.Points.Length > 2 ? [.. set.Points, set.Points[0]] : set.Points;
            var (outside, shallow, least, required, worst) = ((Vector3?)null, (Vector3?)null, 0.0, set.Cover, 0.0);
            foreach (var shift in set.Count <= 3 ? set.Shifts : [Vector3.Zero, set.Dir * (set.Count / 2 * set.Spacing), set.Dir * ((set.Count - 1) * set.Spacing)])
            {
                for (var i = 1; i < points.Length; i++)
                {
                    var (p, q) = (points[i - 1] + shift, points[i] + shift);
                    if ((q - p).Length < 1e-6)
                        continue;
                    var d = (q - p).Normalized();
                    var u = Vector3.Cross(d, Math.Abs(d.Z) > 0.9 ? new Vector3(1, 0, 0) : new Vector3(0, 0, 1)).Normalized();
                    var v = Vector3.Cross(d, u);
                    var n = Math.Max(1, (int)Math.Ceiling((q - p).Length / 0.25));
                    for (var k = 0; k <= n; k++)
                    {
                        var at = p + (q - p) * ((double)k / n);
                        if (!In(at))
                        {
                            outside ??= at;
                            continue;
                        }

                        // Fora da própria peça e dentro de outro pilar (a espera do lance de baixo acima do piso), vale o
                        // cobrimento daquele pilar: o de pilar enterrado do 1º lance não sobe para o de cima.
                        var need = !near.Any(s => s.Name == set.Element && s.WithinSpan(at))
                            && near.Where(s => double.IsFinite(s.Cover) && s.Contains(at)).Select(s => s.Cover).DefaultIfEmpty(double.NaN).Min() is var other
                            && double.IsFinite(other) ? Math.Min(other, set.Cover) : set.Cover;
                        // shortcut: barra girada em relação aos eixos do pilar mede o cobrimento nas direções globais.
                        var limit = need - 0.005;
                        var reach = set.Phi / 2 + limit;
                        foreach (var w in new[] { u, u * -1, v, v * -1 }.Where(w => !In(at + w * reach)))
                            if (Clear(at, w) is var clear && clear < limit && need - clear > worst)
                                (worst, least, required, shallow) = (need - clear, clear, need, at);
                    }
                }
            }

            if (outside is { } o)
                found.Add(new("barra fora do concreto", set.Element, $"{set.Mark} ({o.X:0.00}; {o.Y:0.00}; {o.Z:0.00})", 0, 0));
            else if (shallow is { } s)
                found.Add(new("cobrimento menor", set.Element, $"{set.Mark} ({s.X:0.00}; {s.Y:0.00}; {s.Z:0.00})", required * 1000, least * 1000));
        }
    }

    private static Vector3 Around(Vector3 c, Vector3 axis, double r, double t)
    {
        var u = Vector3.Cross(axis, Math.Abs(axis.Z) > 0.9 ? new Vector3(1, 0, 0) : new Vector3(0, 0, 1)).Normalized();
        return c + u * (r * Math.Cos(t)) + Vector3.Cross(axis, u) * (r * Math.Sin(t));
    }

    private static bool Beside(Prism slab, Box beam) => new[] { 0.25, 0.5, 0.75 }.Any(t => new[] { -1.0, 1.0 }.Any(side =>
        slab.InPlan(beam.O + beam.X * (t * beam.X1) + beam.Y * (side * (beam.B / 2 + 0.05))) && Math.Abs(slab.Top - beam.O.Z) < 1));

    /// <summary>Comprimento de ancoragem básico (NBR 6118:2023, 9.3.2.1 e 9.4.2.4), barra nervurada.</summary>
    private static double Anchor(double phi, double fck, bool good) => phi / 4 * Fyd / (2.25 * (good ? 1 : 0.7) * 0.7 * 0.3 * Math.Pow(fck, 2.0 / 3) * 1000 / 1.4);

    // Trechos retos de cada barra ao longo de "x" da caixa: de, até, y, z, área e quanto da tensão cada ponta desenvolve.
    private sealed record Leg(double From, double To, double Y, double Z, double Area, double Lb, double Before, double After)
    {
        public double At(double x) => x < From || x > To ? 0 : Math.Min(1, Math.Min((x - From) / Lb + Before, (To - x) / Lb + After));
    }

    private static List<Leg> Along(Box box, List<Set> bars, double fck, bool beam)
    {
        var legs = new List<Leg>();
        foreach (var set in bars.Where(b => !b.Stirrup))
        {
            for (var i = 1; i < set.Points.Length; i++)
            {
                var d = set.Points[i] - set.Points[i - 1];
                if (d.Length < 1e-6 || Math.Abs(Vector3.Dot(d.Normalized(), box.X)) < 0.98)
                    continue;
                // Má aderência: mais de 30 cm acima do fundo (9.3.1); no pilar a barra é vertical.
                var lb = Anchor(set.Phi, fck, !beam || box.Local(set.Points[i]).Z + box.H / 2 < 0.30);
                foreach (var shift in set.Shifts)
                {
                    var (p, q) = (box.Local(set.Points[i - 1] + shift), box.Local(set.Points[i] + shift));
                    var (before, after) = (Beyond(set.Points, i - 1, -1, lb), Beyond(set.Points, i, 1, lb));
                    if (p.X > q.X)
                        (p, q, before, after) = (q, p, after, before);
                    if (Math.Abs(p.Y) > box.B / 2 || Math.Abs(p.Z) > box.H / 2 || q.X < box.X0 || p.X > box.X1)
                        continue;
                    legs.Add(new(p.X, q.X, p.Y, p.Z, set.Area, lb, before, after));
                }
            }
        }

        return legs;

        // O que a barra ainda ancora depois do trecho, em ℓb: gancho vale 0,3 (α = 0,7, 9.4.2.5), perna longa o comprimento dela; dobra suave, o comprimento.
        static double Beyond(Vector3[] points, int at, int step, double lb0)
        {
            var (sum, next) = (0.0, at + step);
            if (next < 0 || next >= points.Length)
                return 0;
            var along = (points[at] - points[at - step]).Normalized();
            for (var k = at; k + step >= 0 && k + step < points.Length; k += step)
            {
                var d = points[k + step] - points[k];
                // Na dobra: gancho (0,3) ou, perna mais longa que isso (negativo que desce pelo pilar de extremidade), a perna
                // reta ao longo da barra (9.4.2.1), contada até a linha da barra, o que deixa a curva de fora.
                if (Vector3.Dot(d.Normalized(), along) < 0.5)
                    return sum + Math.Max(0.3, d.Length / lb0);
                sum += d.Length / lb0;
            }

            return sum;
        }
    }

    /// <summary>
    /// Momento resistente de seção retangular (14.6.4 e 17.2.2, bloco de 0,8x a 0,85·fcd), armadura de tração a "d" e, passando
    /// x/d = 0,45, a de compressão. Forças por metro ou por peça, conforme "b" e as áreas.
    /// </summary>
    internal static double Moment(double b, double d, double tension, double compression, double dc, double fck)
    {
        var fc = 0.85 * fck * 1000 / 1.4;
        var t = tension * Fyd;
        var x = t / (0.8 * b * fc);
        if (x <= 0.45 * d)
            return t * (d - 0.4 * x);
        x = 0.45 * d;
        var c = 0.8 * x * b * fc;
        return c * (d - 0.4 * x) + Math.Min(t - c, compression * Fyd) * (d - dc);
    }

    private static void Beams(StructuralModel model, Member m, Dictionary<int, Box> boxes, List<Member> members, List<Set> bars, ResultDesignForces forces,
        List<string> ultimate, double fck, bool slab, List<Finding> found)
    {
        var box = boxes[m.Id];
        var legs = Along(box, bars, fck, true);
        // Vão entre as faces dos pilares (ou das vigas transversais) das pontas.
        double Face(Node node, double x) => members.Where(o => o.Id != m.Id && (o.Start.Id == node.Id || o.End.Id == node.Id))
            .Select(o => boxes[o.Id]).Where(o => Math.Abs(Vector3.Dot(o.X, box.X)) < 0.7)
            .Select(o => (Math.Abs(Vector3.Dot(o.Y, box.X)) * o.B + Math.Abs(Vector3.Dot(o.Z, box.X)) * o.H) / 2).DefaultIfEmpty(0).Max();
        var (a, z) = (Face(m.Start, 0), m.Length - Face(m.End, m.Length));
        if (z - a < 0.1)
            return;
        // Ponta livre: as barras começam depois do cobrimento e o momento na altura da viga é o da biela inclinada.
        if (a == 0 && !members.Any(o => o.Id != m.Id && (o.Start.Id == m.Start.Id || o.End.Id == m.Start.Id)))
            a = Math.Min(box.H, z / 2);
        if (z == m.Length && !members.Any(o => o.Id != m.Id && (o.Start.Id == m.End.Id || o.End.Id == m.End.Id)))
            z = Math.Max(m.Length - box.H, a + 0.1);
        const int n = 60;
        var xs = Enumerable.Range(0, n + 1).Select(i => a + (z - a) * i / n).ToArray();
        var (pos, neg, shear) = (new double[n + 1], new double[n + 1], new double[n + 1]);
        foreach (var c in ultimate)
        {
            for (var i = 0; i <= n; i++)
            {
                if (forces.ForcesAt(m.Id, c, xs[i]) is not { } f)
                    continue;
                (pos[i], neg[i], shear[i]) = (Math.Max(pos[i], f.My), Math.Max(neg[i], -f.My), Math.Max(shear[i], Math.Abs(f.Vz)));
            }
        }

        var d0 = 0.9 * box.H;
        var fctd = 0.7 * 0.3 * Math.Pow(fck, 2.0 / 3) * 1000 / 1.4;
        var vc = 0.6 * fctd * box.B * d0;
        var vmax = shear.Max();
        var al = vmax > vc ? Math.Clamp(d0 * vmax / (2 * (vmax - vc)), 0.5 * d0, d0) : d0;
        var flange = slab ? Math.Min(box.B + 0.2 * 0.6 * m.Length, 1.5) : box.B;
        foreach (var (demand, sign, name) in new[] { (pos, 1, "positivo"), (neg, -1, "negativo") })
        {
            var worst = (U: 0.0, X: 0.0, M: 0.0, R: 0.0);
            for (var i = 0; i <= n; i++)
            {
                var md = Enumerable.Range(0, n + 1).Where(k => Math.Abs(xs[k] - xs[i]) <= al).Max(k => demand[k]);
                if (md < 1)
                    continue;
                // Só a metade tracionada; a profundidade é a do centro das barras, pelo que cada uma desenvolve ali.
                var tension = legs.Where(l => sign * l.Z < 0).Select(l => (A: l.Area * l.At(xs[i]), D: box.H / 2 + sign * -l.Z)).Where(l => l.A > 0).ToList();
                var compression = legs.Where(l => sign * l.Z > 0).Sum(l => l.Area * l.At(xs[i]));
                var area = tension.Sum(l => l.A);
                var mr = area <= 0 ? 0 : Moment(sign > 0 ? flange : box.B, tension.Sum(l => l.A * l.D) / area, area, compression, 0.05, fck);
                if (md / Math.Max(mr, 1e-3) > worst.U)
                    worst = (md / Math.Max(mr, 1e-3), xs[i], md, mr);
            }

            if (worst.U > 1.03)
                found.Add(new($"viga, momento {name}", box.Name, $"x = {worst.X:0.00} de {m.Length:0.00} m", worst.M, worst.R));
        }

        // Estribos: planos transversais ao longo da viga, com dois ramos.
        var planes = Planes(box, bars);
        var phi = bars.Where(b => b.Stirrup && b.Element == box.Name).Select(b => b.Phi).DefaultIfEmpty(0).Max();
        var asw = 0.2 * 0.3 * Math.Pow(fck, 2.0 / 3) / 500 * box.B;
        var bad = (U: 0.0, X: 0.0, Need: 0.0, Has: 0.0);
        for (var i = 0; i <= n; i++)
        {
            var v = Enumerable.Range(0, n + 1).Where(k => Math.Abs(xs[k] - Math.Clamp(xs[i], a + d0 / 2, Math.Max(a + d0 / 2, z - d0 / 2))) < 0.02 + (z - a) / n / 2).Select(k => shear[k]).DefaultIfEmpty(0).Min();
            var need = Math.Max(asw, (v - vc) / (0.9 * d0 * Fyd));
            var (left, right) = (planes.Where(p => p.X <= xs[i] + 1e-6).OrderBy(p => -p.X).FirstOrDefault(), planes.Where(p => p.X > xs[i] + 1e-6).OrderBy(p => p.X).FirstOrDefault());
            // Na ponta, o espaço entre a face do apoio e o primeiro estribo conta dobrado: o outro meio passo fica no apoio.
            var gap = left.Area > 0 && right.Area > 0 ? right.X - left.X : left.Area > 0 ? 2 * (xs[i] - left.X) : right.Area > 0 ? 2 * (right.X - xs[i]) : double.PositiveInfinity;
            var has = Math.Max(left.Area, right.Area) / Math.Max(gap, 0.03);
            if (need / Math.Max(has, 1e-9) > bad.U)
                bad = (need / Math.Max(has, 1e-9), xs[i], need, has);
        }

        if (bad.U > 1.05)
            found.Add(new("viga, estribos", box.Name, $"x = {bad.X:0.00} de {m.Length:0.00} m", bad.Need * 1e4, bad.Has * 1e4));
        Torsion(m, box, legs, planes, forces, ultimate, fck, xs, vc, found);
        foreach (var (p, q) in planes.Zip(planes.Skip(1)))
        {
            if (q.X - p.X < 0.03 - 1e-6)
            {
                found.Add(new("estribos sobrepostos", box.Name, $"x = {p.X:0.00} de {m.Length:0.00} m", 30, (q.X - p.X) * 1000));
                break;
            }
        }
    }

    /// <summary>
    /// Torção com cortante e flexão da mesma combinação, na mesma seção (17.5.1.5 e 17.5.1.6 com bielas a 45°, 17.7.2.1): estribos pela
    /// soma da cortante com 2·A90/s, e cada face (com meia lateral de cada lado) com a flexão mais Asl/2, aliviada na comprimida. Cada barra
    /// divide a força entre as duas faces pelo braço dela: a do meio da altura vale metade em cada uma. Ae é a do retângulo pelas
    /// barras de canto (he = 2·c1). Abaixo do limiar da ACI 318-19, 22.7.4.1, não cobra.
    /// </summary>
    private static void Torsion(Member m, Box box, List<Leg> legs, List<(double X, double Area)> planes, ResultDesignForces forces, List<string> ultimate, double fck,
        double[] xs, double vc, List<Finding> found)
    {
        if (legs.Count == 0)
            return;
        var (be, he) = (2 * legs.Max(l => Math.Abs(l.Y)), 2 * legs.Max(l => Math.Abs(l.Z)));
        var (ae, ue, area) = (be * he, 2 * (be + he), box.B * box.H);
        var threshold = 0.75 * 0.083 * Math.Sqrt(fck) * 1000 * area * area / (2 * (box.B + box.H));
        var (hoops, bars) = ((U: 0.0, X: 0.0, Need: 0.0, Has: 0.0), (U: 0.0, X: 0.0, Need: 0.0, Has: 0.0));
        var d0 = 0.9 * box.H;
        foreach (var x in xs)
        {
            // Estribos: a média num trecho de d0 em volta da seção, como a biela a 45° os recolhe.
            var (from, to) = (Math.Max(xs[0], x - d0 / 2), Math.Min(xs[^1], x + d0 / 2));
            var has = planes.Where(p => p.X >= from - 0.05 && p.X <= to + 0.05).Sum(p => p.Area) / (to - from);
            var half = new[] { 1, -1 }.Select(s => legs.Sum(l => l.Area * l.At(x) * (0.5 - s * l.Z / he))).ToArray();
            foreach (var c in ultimate)
            {
                if (forces.ForcesAt(m.Id, c, x) is not { } f || Math.Abs(f.T) <= threshold)
                    continue;
                var wall = Math.Abs(f.T) / (2 * ae * Fyd);
                var need = Math.Max(0, Math.Abs(f.Vz) - vc) / (0.9 * d0 * Fyd) + 2 * wall;
                if (need / Math.Max(has, 1e-9) > hoops.U)
                    hoops = (need / Math.Max(has, 1e-9), x, need, has);
                for (var s = 0; s < 2; s++)
                {
                    var steel = wall * ue / 2 + (s == 0 ? 1 : -1) * f.My / (0.9 * d0 * Fyd);
                    if (steel / Math.Max(half[s], 1e-9) > bars.U)
                        bars = (steel / Math.Max(half[s], 1e-9), x, steel, half[s]);
                }
            }
        }

        foreach (var (worst, name) in new[] { (hoops, "viga, estribos com torção"), (bars, "viga, barras com torção") })
        {
            if (worst.U > 1.05)
                found.Add(new(name, box.Name, $"x = {worst.X:0.00} de {m.Length:0.00} m", worst.Need * 1e4, worst.Has * 1e4));
        }
    }

    private static List<(double X, double Area)> Planes(Box box, List<Set> bars) =>
        [.. bars.Where(b => b.Stirrup && (b.Radius > 0 || b.Points.Length > 2) && Math.Abs(Vector3.Dot(b.Dir, box.X)) > 0.98)
            .SelectMany(b => b.Shifts.Select(s => (P: box.Local(b.Points.Aggregate(Vector3.Zero, (x, y) => x + y) * (1.0 / b.Points.Length) + s), b.Area)))
            .Where(x => Math.Abs(x.P.Y) < 0.02 && Math.Abs(x.P.Z) < 0.03 && x.P.X >= box.X0 - 1e-6 && x.P.X <= box.X1 + 1e-6).Select(x => (x.P.X, 2 * x.Area)).OrderBy(x => x.X)];

    private static void Columns(Member m, Box box, List<Set> bars, ResultDesignForces forces, List<string> ultimate, double fck, List<Finding> found)
    {
        var legs = Along(box, bars, fck, false);
        var worst = (U: 0.0, X: 0.0, C: "");
        foreach (var x in new[] { box.Clear.From, m.Length / 2, box.Clear.To })
        {
            var steel = legs.Select(l => (l.Y, l.Z, A: l.Area * l.At(x))).Where(l => l.A > 0).ToList();
            foreach (var c in ultimate)
            {
                if (forces.ForcesAt(m.Id, c, x) is not { } f)
                    continue;
                var nd = -f.N;
                // 11.3.3.4.3: excentricidade mínima, uma direção de cada vez.
                var (ey, ez) = (Math.Max(nd, 0) * (0.015 + 0.03 * box.H), Math.Max(nd, 0) * (0.015 + 0.03 * box.B));
                foreach (var (my, mz) in new[] { (Math.Abs(f.My), Math.Abs(f.Mz)), (ey, 0.0), (0.0, ez) })
                {
                    var u = Interaction(box, steel, nd, my, mz, fck);
                    if (u > worst.U)
                        worst = (u, x, c);
                }
            }
        }

        if (worst.U > 1.03)
            found.Add(new("pilar, seção", box.Name, $"x = {worst.X:0.00} de {m.Length:0.00} m, {worst.C}", worst.U, 1));

        // 18.4.3: passo dos estribos até 20 cm, a menor dimensão e 12φ, em todo o lance.
        var planes = Planes(box, bars).Where(p => p.X >= -1e-6 && p.X <= m.Length + 1e-6).Select(p => p.X).ToList();
        var phi = bars.Where(b => !b.Stirrup && b.Element == box.Name).Select(b => b.Phi).DefaultIfEmpty(0.010).Min();
        var limit = Math.Min(Math.Min(0.20, Math.Min(box.B, box.H)), 12 * phi);
        var gap = planes.Count == 0 ? m.Length : planes.Prepend(0).Append(m.Length).ToList() is var all ? all.Zip(all.Skip(1)).Max(p => p.Second - p.First) : 0;
        if (gap > limit + 0.005)
            found.Add(new("pilar, passo dos estribos", box.Name, "", limit * 1000, gap * 1000));
    }

    /// <summary>|M| sobre o momento resistente na mesma direção, com a normal nd (compressão positiva), por fibras.</summary>
    private static double Interaction(Box box, List<(double Y, double Z, double A)> steel, double nd, double my, double mz, double fck)
    {
        var fc = 0.85 * fck * 1000 / 1.4;
        const int k = 14, rays = 36;
        var fibers = new List<(double Y, double Z, double A)>();
        for (var i = 0; i < k; i++)
        {
            for (var j = 0; j < k; j++)
            {
                var (y, z) = (((i + 0.5) / k - 0.5) * box.B, ((j + 0.5) / k - 0.5) * box.H);
                if (box.Radius == 0 || y * y + z * z <= box.Radius * box.Radius)
                    fibers.Add((y, z, box.B * box.H / k / k * (box.Radius > 0 ? 1 : 1)));
            }
        }

        // Um quadrante basta: a seção é simétrica, e os momentos entram em módulo.
        var polygon = new List<(double My, double Mz)>();
        for (var r = 0; r <= rays; r++)
        {
            var t = Math.PI / 2 * r / rays;
            var (cz, cy) = (Math.Cos(t), Math.Sin(t));
            double S(double y, double z) => y * cy + z * cz;
            var top = box.Radius > 0 ? box.Radius : box.B / 2 * cy + box.H / 2 * cz;
            (double N, double My, double Mz) At(double x)
            {
                var (n, a, b) = (0.0, 0.0, 0.0);
                foreach (var f in fibers)
                {
                    // Fibra cortada pelo bloco entra em proporção, para a soma não andar aos saltos.
                    var part = Math.Clamp((S(f.Y, f.Z) - (top - 0.8 * x)) / (2 * top / k) + 0.5, 0, 1);
                    var p = part * fc * f.A;
                    (n, a, b) = (n + p, a + p * f.Z, b + p * f.Y);
                }

                foreach (var s in steel)
                {
                    var strain = 0.0035 * (x - (top - S(s.Y, s.Z))) / x;
                    var p = Math.Clamp(strain * 210e6, -Fyd, Fyd) * s.A;
                    (n, a, b) = (n + p, a + p * s.Z, b + p * s.Y);
                }

                return (n, a, b);
            }

            var (lo, hi) = (1e-4, 20 * top);
            if (At(lo).N > nd || At(hi).N < nd)
                return At(hi).N < nd ? nd / At(hi).N : 9;
            for (var i = 0; i < 40; i++)
            {
                var mid = (lo + hi) / 2;
                (lo, hi) = At(mid).N < nd ? (mid, hi) : (lo, mid);
            }

            var e = At(hi);
            polygon.Add((Math.Abs(e.My), Math.Abs(e.Mz)));
        }

        var m = Math.Sqrt(my * my + mz * mz);
        if (m < 1e-6)
            return 0;
        // O raio na direção do momento contra os lados do polígono, dos eixos inclusive.
        var reach = 0.0;
        for (var i = 1; i < polygon.Count; i++)
        {
            var (a, b) = (polygon[i - 1], polygon[i]);
            var (dy, dz) = (my / m, mz / m);
            var det = dy * -(b.Mz - a.Mz) + dz * (b.My - a.My);
            if (Math.Abs(det) < 1e-12)
                continue;
            var l = (a.My * -(b.Mz - a.Mz) + a.Mz * (b.My - a.My)) / det;
            var u = (dy * a.Mz - dz * a.My) / det;
            if (u is >= -1e-6 and <= 1 + 1e-6)
                reach = Math.Max(reach, l);
        }

        return reach <= 0 ? 0 : m / reach;
    }

    private static void Slabs(StructuralModel model, ResultSet set, List<string> ultimate, List<(RevitSlab Slab, Prism Prism)> prisms, IEnumerable<Box> boxes, List<Set> bars, List<Finding> found)
    {
        var states = ultimate.Select(c => set.States.FirstOrDefault(s => s.Name == c)?.State).OfType<Reacao.Solver.IResultState>().ToList();
        var flat = bars.Where(b => !b.Stirrup && b.Count > 1 && b.Element.StartsWith("laje", StringComparison.Ordinal)).ToList();
        var solids = boxes.ToList();
        foreach (var (slab, prism) in prisms.Where(p => !p.Slab.Foundation))
        {
            var plate = model.Plates.First(p => p.Id == slab.Number);
            // shortcut: laje de nervuras numa direção leva os esforços na grelha, não nas cascas; medir quando for preciso.
            if (set.Model is null || slab.Rebars.Count == 0 || plate.System is { TwoWay: false })
                continue;
            var fck = ConcreteMemberDesigner.FckOf(plate.Material) ?? 25;
            var (ax, ay, _) = plate.DesignAxes();
            var massive = (plate.Regions ?? []).Where(r => r.Kind == SlabRegionKind.Solid).Select(r => new Prism([.. r.Outline], 0, 0)).ToList();
            bool Massive(Vector3 p) => massive.Any(r => r.InPlan(p));
            var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
            var worst = new Dictionary<string, (double U, Vector3 At, double M, double R)>();
            var points = new List<(Vector3 At, double Half, double[] M)>();
            foreach (var shell in set.Model.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock))
            {
                var at = shell.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).Aggregate(Vector3.Zero, (x, y) => x + y) * (1.0 / shell.Nodes.Count);
                // Sobre a viga e o pilar o momento de cálculo é o da face.
                if (solids.Any(b => b.Contains(new Vector3(at.X, at.Y, b.O.Z + (Math.Abs(b.X.Z) > 0.9 ? b.X.Z * (Math.Abs(at.Z - b.O.Z) < Math.Abs(at.Z - b.O.Z - b.X.Z * b.X1) ? 0.01 : b.X1 - 0.01) : 0))) && Math.Abs(at.Z - b.O.Z) < Math.Abs(b.X.Z * b.X1) + 1))
                    continue;
                var (bx, by, tx, ty) = (0.0, 0.0, 0.0, 0.0);
                foreach (var state in states)
                {
                    var f = SlabChecks.Along(state.Shell(shell.Id), shell, ax);
                    var (x1, y1) = WoodArmer(f.Mx, f.My, f.Mxy);
                    var (x2, y2) = WoodArmer(-f.Mx, -f.My, f.Mxy);
                    (bx, by, tx, ty) = (Math.Max(bx, x1), Math.Max(by, y1), Math.Max(tx, x2), Math.Max(ty, y2));
                }

                points.Add((at, shell.Nodes.Max(n => (new Vector3(n.X, n.Y, n.Z) - at).Length) / Math.Sqrt(2), [bx, by, tx, ty]));
            }

            foreach (var (at, half, _) in points)
            {
                foreach (var (i, axis, side, bottom, name) in new[] { (0, ax, ay, true, "x embaixo"), (1, ay, ax, true, "y embaixo"), (2, ax, ay, false, "x em cima"), (3, ay, ax, false, "y em cima") })
                {
                    // Pico pontual: a média na faixa de 35 cm para cada lado, que é a que as barras (ou a nervura) recebem; na
                    // borda da região maciça, só do lado em que o ponto está, porque as barras mudam ali.
                    var md = points.Where(p => Math.Abs(Vector3.Dot(p.At - at, axis)) <= 0.6 * half && Math.Abs(Vector3.Dot(p.At - at, side)) <= 0.35 && Massive(p.At) == Massive(at)).Average(p => p.M[i]);
                    if (md < 1.5)
                        continue;
                    var (area, moment) = (0.0, 0.0);
                    foreach (var b in flat)
                    {
                        var d = (b.Points[^1] - b.Points[0]).Normalized();
                        var z = b.Points.Zip(b.Points.Skip(1)).MaxBy(k => (k.Second - k.First).Length).First.Z; // o trecho corrido, sem os ganchos
                        if (Math.Abs(Vector3.Dot(d, axis)) < 0.98 || z > prism.Top || z < prism.Bottom || z < (prism.Top + prism.Bottom) / 2 != bottom)
                            continue;
                        var lane = Vector3.Dot(at - b.Points[0], b.Dir) / b.Spacing;
                        if (lane < -0.75 || lane > b.Count - 0.25)
                            continue;
                        var (p, q) = (Vector3.Dot(b.Points.MinBy(v => Vector3.Dot(v, axis)) - at, axis), Vector3.Dot(b.Points.MaxBy(v => Vector3.Dot(v, axis)) - at, axis));
                        if (p > 0 || q < 0)
                            continue;
                        var lb = Anchor(b.Phi, fck, true);
                        // Gancho vale 0,3·ℓb (α = 0,7, 9.4.2.5), como nas vigas.
                        var share = Math.Min(1, Math.Min(-p, q) / lb + (b.Points.Length > 2 ? 0.3 : 0)) * b.Area / b.Spacing;
                        (area, moment) = (area + share, moment + share * (bottom ? prism.Top - z : z - prism.Bottom));
                    }

                    // Nervurada: em cima a compressão fica nas nervuras; na região maciça, na largura toda.
                    var web = !bottom && plate.System is { RibWidth: { } bw, RibSpacing: { } s } && !Massive(at) ? bw / s : 1;
                    var mr = area <= 0 ? 0 : Moment(web, moment / area, area, 0, 0, fck);
                    var u = md / Math.Max(mr, 1e-3);
                    if (u > worst.GetValueOrDefault(name).U)
                        worst[name] = (u, at, md, mr);
                }
            }

            foreach (var (name, w) in worst.Where(w => w.Value.U > 1.03))
                found.Add(new("laje, " + name, $"laje {plate.Id}", $"({w.At.X:0.00}; {w.At.Y:0.00})", w.M, w.R));
        }
    }

    // Wood e Armer, face tracionada por momento positivo.
    private static (double X, double Y) WoodArmer(double mx, double my, double mxy)
    {
        var (a, b, t) = (mx + Math.Abs(mxy), my + Math.Abs(mxy), mxy * mxy);
        if (a < 0)
            (a, b) = (0, mx < 0 ? my + t / -mx : b);
        else if (b < 0)
            (a, b) = (my < 0 ? mx + t / -my : a, 0);
        return (Math.Max(a, 0), Math.Max(b, 0));
    }

    private static void Footings(StructuralModel model, ResultSet set, List<string> ultimate, List<Set> bars, List<Finding> found)
    {
        foreach (var f in model.Foundations.Where(f => f is { Kind: FoundationKind.Footing, Columns.Count: 1, Bars.Count: > 0 }))
        {
            var node = model.GetNode(f.Columns[0].Node);
            var (ua, ub) = (new Vector3(Math.Cos(f.Rotation), Math.Sin(f.Rotation), 0), new Vector3(-Math.Sin(f.Rotation), Math.Cos(f.Rotation), 0));
            var center = new Vector3(node.X + f.OffsetX, node.Y + f.OffsetY, node.Z - f.H);
            var fck = f.Fck / 1000;
            foreach (var (dir, across, a, b, col, name) in new[] { (ua, ub, f.A, f.B, f.Columns[0].Ap, "a"), (ub, ua, f.B, f.A, f.Columns[0].Bp, "b") })
            {
                var offset = Vector3.Dot(new Vector3(node.X, node.Y, 0) - new Vector3(center.X, center.Y, 0), dir);
                var worst = (U: 0.0, M: 0.0, R: 0.0, C: "");
                foreach (var c in ultimate)
                {
                    if (set.States.FirstOrDefault(s => s.Name == c)?.State is not { } state)
                        continue;
                    var r = state.Reaction(node.Id);
                    if (r.Fz <= 0)
                        continue;
                    // Resultante na base: tomba para +dir com momento positivo (reação com o sinal trocado, levada H para baixo).
                    var turn = Vector3.Dot(new Vector3(-(r.My + f.H * r.Fx), r.Mx - f.H * r.Fy, 0), dir) + r.Fz * offset;
                    foreach (var side in new[] { 1, -1 })
                    {
                        var e = side * turn / r.Fz;
                        // Tensão linear; com a base descolada, triângulo de 3·(a/2 − e).
                        double Pressure(double x) => Math.Abs(e) <= a / 6 ? r.Fz / a * (1 + 12 * e * x / a / a)
                            : e > 0 ? 3 * (a / 2 - e) is var l && l > 0.05 && a / 2 - x < l ? 2 * r.Fz / l * (1 - (a / 2 - x) / l) : 0
                            : 0;
                        var s0 = side * offset + col / 2 - 0.15 * col;
                        var md = 0.0;
                        const int n = 40;
                        for (var i = 0; i < n; i++)
                        {
                            var x = s0 + (a / 2 - s0) * (i + 0.5) / n;
                            md += Pressure(x) * (x - s0) * (a / 2 - s0) / n;
                        }

                        var section = side * s0;
                        var (area, moment) = (0.0, 0.0);
                        foreach (var set1 in bars.Where(x => !x.Stirrup && x.Element == $"fundação {f.Id}" && x.Count > 1))
                        {
                            for (var i = 1; i < set1.Points.Length; i++)
                            {
                                var (p, q) = (Vector3.Dot(set1.Points[i - 1] - center, dir), Vector3.Dot(set1.Points[i] - center, dir));
                                if (Math.Abs(p - q) < 0.5 * a || section < Math.Min(p, q) || section > Math.Max(p, q))
                                    continue;
                                var hook = set1.Points.Length > 2 ? 0.3 : 0;
                                var share = Math.Min(1, Math.Min(section - Math.Min(p, q), Math.Max(p, q) - section) / Anchor(set1.Phi, fck, true) + hook) * set1.Area * set1.Count;
                                (area, moment) = (area + share, moment + share * (f.H - (set1.Points[i].Z - center.Z)));
                            }
                        }

                        var mr = area <= 0 ? 0 : Moment(f.IsSloped ? col + 0.1 : b, moment / area, area, 0, 0, fck);
                        if (md / Math.Max(mr, 1e-3) > worst.U)
                            worst = (md / Math.Max(mr, 1e-3), md, mr, c);
                    }
                }

                if (worst.U > 1.03)
                    found.Add(new("sapata, direção " + name, $"fundação {f.Id}", worst.C, worst.M, worst.R));
            }
        }
    }
}
