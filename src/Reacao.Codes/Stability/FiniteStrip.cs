using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Stability;

/// <summary>Nó da linha média da seção (m): X horizontal, Z vertical.</summary>
public sealed record StripNode(double X, double Z);

/// <summary>Faixa entre dois nós, de espessura t (m).</summary>
public sealed record Strip(int I, int J, double Thickness);

/// <summary>Seção de parede fina discretizada em faixas.</summary>
/// <param name="Nodes">Nós.</param>
/// <param name="Strips">Faixas.</param>
public sealed record StripSection(IReadOnlyList<StripNode> Nodes, IReadOnlyList<Strip> Strips)
{
    /// <summary>Graus de liberdade restringidos: (nó, grau), grau 0 = X, 1 = longitudinal, 2 = Z, 3 = rotação.</summary>
    public IReadOnlyList<(int Node, int Dof)> Restraints { get; init; } = Array.Empty<(int, int)>();

    /// <summary>
    /// Tensão de referência por nó (compressão positiva); nulo = compressão uniforme unitária. Com tensões de flexão, o
    /// autovalor é a tensão crítica na fibra de referência (tensão 1).
    /// </summary>
    public IReadOnlyList<double>? Stresses { get; init; }

    /// <summary>Área.</summary>
    public double Area => Strips.Sum(s => Width(s) * s.Thickness);

    /// <summary>
    /// A mesma seção sob flexão em relação ao eixo horizontal que passa pelo centroide, com tensão 1 de compressão na
    /// fibra superior (maior Z). Devolve também W_c, o módulo da fibra comprimida, para M_cr = σ_cr·W_c.
    /// </summary>
    public (StripSection Section, double Wc) BendingAboutX()
    {
        var a = Area;
        var zc = Strips.Sum(s => Width(s) * s.Thickness * (Nodes[s.I].Z + Nodes[s.J].Z) / 2) / a;
        var i = Strips.Sum(s =>
        {
            var (z1, z2) = (Nodes[s.I].Z - zc, Nodes[s.J].Z - zc);
            return Width(s) * s.Thickness * (z1 * z1 + z1 * z2 + z2 * z2) / 3;
        });
        var top = Nodes.Max(n => n.Z) - zc;
        return (this with { Stresses = Nodes.Select(n => (n.Z - zc) / top).ToArray() }, i / top);
    }

    /// <summary>
    /// A mesma seção sob flexão em relação ao eixo vertical que passa pelo centroide, com tensão 1 de compressão na fibra
    /// extrema do lado de X maior (<paramref name="rightCompressed"/>) ou menor. Devolve também W_c dessa fibra.
    /// </summary>
    public (StripSection Section, double Wc) BendingAboutZ(bool rightCompressed)
    {
        var a = Area;
        var xc = Strips.Sum(s => Width(s) * s.Thickness * (Nodes[s.I].X + Nodes[s.J].X) / 2) / a;
        var i = Strips.Sum(s =>
        {
            var (x1, x2) = (Nodes[s.I].X - xc, Nodes[s.J].X - xc);
            return Width(s) * s.Thickness * (x1 * x1 + x1 * x2 + x2 * x2) / 3;
        });
        var edge = rightCompressed ? Nodes.Max(n => n.X) - xc : xc - Nodes.Min(n => n.X);
        var sign = rightCompressed ? 1.0 : -1.0;
        return (this with { Stresses = Nodes.Select(n => sign * (n.X - xc) / edge).ToArray() }, i / edge);
    }

    internal double Width(Strip s) => Math.Sqrt(Math.Pow(Nodes[s.J].X - Nodes[s.I].X, 2) + Math.Pow(Nodes[s.J].Z - Nodes[s.I].Z, 2));

    /// <summary>
    /// U enrijecido pela linha média: alma b_w, mesas b_f, enrijecedores D, espessura t; cada trecho dividido em
    /// <paramref name="perWeb"/>, <paramref name="perFlange"/> e <paramref name="perLip"/> faixas. Sem enrijecedor
    /// (D = 0), U simples.
    /// </summary>
    public static StripSection LippedChannel(double web, double flange, double lip, double t, int perWeb = 8, int perFlange = 4, int perLip = 2)
    {
        var points = new List<StripNode>();
        void Line(double x0, double z0, double x1, double z1, int n, bool first)
        {
            for (var i = first ? 0 : 1; i <= n; i++)
                points.Add(new StripNode(x0 + (x1 - x0) * i / n, z0 + (z1 - z0) * i / n));
        }

        var hasLip = lip > 0;
        if (hasLip) Line(flange, web - lip, flange, web, perLip, true);
        Line(flange, web, 0, web, perFlange, !hasLip);
        Line(0, web, 0, 0, perWeb, false);
        Line(0, 0, flange, 0, perFlange, false);
        if (hasLip) Line(flange, 0, flange, lip, perLip, false);
        var strips = Enumerable.Range(0, points.Count - 1).Select(i => new Strip(i, i + 1, t)).ToArray();
        return new StripSection(points, strips);
    }

    /// <summary>
    /// Z pela linha média: alma <paramref name="web"/> no eixo X = 0, mesa de baixo para +X e mesa de cima para −X,
    /// enrijecedores de comprimento <paramref name="bottomLip"/> e <paramref name="topLip"/> (zero = Z simples) dobrados
    /// de <paramref name="lipAngleDegrees"/> em relação à mesa, como no catálogo.
    /// </summary>
    public static StripSection LippedZ(double web, double topFlange, double bottomFlange, double topLip, double bottomLip, double lipAngleDegrees, double t,
        int perWeb = 8, int perFlange = 4, int perLip = 2)
    {
        var a = lipAngleDegrees * Math.PI / 180;
        double cos = Math.Cos(a), sin = Math.Sin(a);
        var corners = new List<(double X, double Z, int N)>();
        if (bottomLip > 0) corners.Add((bottomFlange + bottomLip * cos, bottomLip * sin, 0));
        corners.Add((bottomFlange, 0, perLip));
        corners.Add((0, 0, perFlange));
        corners.Add((0, web, perWeb));
        corners.Add((-topFlange, web, perFlange));
        if (topLip > 0) corners.Add((-topFlange - topLip * cos, web - topLip * sin, perLip));
        var points = new List<StripNode> { new(corners[0].X, corners[0].Z) };
        for (var c = 1; c < corners.Count; c++)
        {
            var (x0, z0, _) = corners[c - 1];
            var (x1, z1, n) = corners[c];
            for (var i = 1; i <= n; i++)
                points.Add(new StripNode(x0 + (x1 - x0) * i / n, z0 + (z1 - z0) * i / n));
        }

        var strips = Enumerable.Range(0, points.Count - 1).Select(i => new Strip(i, i + 1, t)).ToArray();
        return new StripSection(points, strips);
    }

    /// <summary>
    /// Cartola pela linha média: mesa <paramref name="flange"/> entre as almas, no alto, almas <paramref name="web"/> e
    /// abas <paramref name="lip"/> para fora, embaixo, como no catálogo. Com <paramref name="upsideDown"/> a seção é
    /// espelhada na vertical, para pôr as abas no alto (fibra comprimida de <see cref="StripSection.BendingAboutX"/>).
    /// </summary>
    public static StripSection Hat(double web, double flange, double lip, double t, bool upsideDown = false, int perWeb = 8, int perFlange = 6, int perLip = 3)
    {
        var corners = new List<(double X, double Z, int N)>
        {
            (-flange / 2 - lip, 0, 0), (-flange / 2, 0, perLip), (-flange / 2, web, perWeb),
            (flange / 2, web, perFlange), (flange / 2, 0, perWeb), (flange / 2 + lip, 0, perLip),
        };
        var points = new List<StripNode>();
        for (var c = 0; c < corners.Count; c++)
        {
            var (x1, z1, n) = corners[c];
            if (c == 0)
            {
                points.Add(new StripNode(x1, z1));
                continue;
            }

            var (x0, z0, _) = corners[c - 1];
            for (var i = 1; i <= n; i++)
                points.Add(new StripNode(x0 + (x1 - x0) * i / n, z0 + (z1 - z0) * i / n));
        }

        if (upsideDown)
            points = points.Select(q => q with { Z = web - q.Z }).ToList();
        var strips = Enumerable.Range(0, points.Count - 1).Select(i => new Strip(i, i + 1, t)).ToArray();
        return new StripSection(points, strips);
    }

    /// <summary>Tubo retangular fechado pela linha média (b × h, parede t), com <paramref name="perSide"/> faixas por lado.</summary>
    public static StripSection RectangularTube(double b, double h, double t, int perSide = 4)
    {
        var points = new List<StripNode>();
        (double, double)[] corners = { (0, 0), (b, 0), (b, h), (0, h) };
        for (var c = 0; c < 4; c++)
        {
            var (x0, z0) = corners[c];
            var (x1, z1) = corners[(c + 1) % 4];
            for (var i = 0; i < perSide; i++)
                points.Add(new StripNode(x0 + (x1 - x0) * i / perSide, z0 + (z1 - z0) * i / perSide));
        }

        var strips = Enumerable.Range(0, points.Count).Select(i => new Strip(i, (i + 1) % points.Count, t)).ToArray();
        return new StripSection(points, strips);
    }

    /// <summary>Placa plana de largura b com as bordas longitudinais simplesmente apoiadas (deslocamento fora do plano impedido).</summary>
    public static StripSection SupportedPlate(double b, double t, int strips = 8)
    {
        var points = Enumerable.Range(0, strips + 1).Select(i => new StripNode(b * i / strips, 0)).ToArray();
        return new StripSection(points, Enumerable.Range(0, strips).Select(i => new Strip(i, i + 1, t)).ToArray())
        {
            Restraints = new[] { (0, 2), (strips, 2) },
        };
    }
}

/// <summary>Ponto da curva de assinatura: meia onda e tensão crítica.</summary>
public sealed record SignaturePoint(double HalfWavelength, double CriticalStress);

/// <summary>Resultado da análise: curva de assinatura e os mínimos local e distorcional.</summary>
/// <param name="Curve">Curva de assinatura.</param>
/// <param name="Local">Primeiro mínimo (flambagem local), se houver.</param>
/// <param name="Distortional">Segundo mínimo (flambagem distorcional), se houver.</param>
/// <param name="Area">Área da seção.</param>
public sealed record SignatureCurve(IReadOnlyList<SignaturePoint> Curve, SignaturePoint? Local, SignaturePoint? Distortional, double Area)
{
    /// <summary>N_ℓ = σ_ℓ·A (kN), se houver mínimo local.</summary>
    public double? LocalForce => Local?.CriticalStress * Area;

    /// <summary>N_dist = σ_dist·A (kN), se houver mínimo distorcional.</summary>
    public double? DistortionalForce => Distortional?.CriticalStress * Area;
}

/// <summary>
/// Método das faixas finitas (Cheung, 1976; formulação de Schafer e Ádány, CUFSM) para a flambagem elástica de barras de
/// parede fina sob compressão uniforme, com extremidades simplesmente apoiadas e uma meia onda: faixas com membrana
/// linear e flexão cúbica na transversal e seno ou cosseno na longitudinal. A curva de assinatura (tensão crítica por
/// meia onda) dá os mínimos local e distorcional que a NBR 14762 pede por análise de estabilidade elástica (9.7.3 e C.2).
/// Unidades: kN e m.
/// </summary>
public static class FiniteStrip
{
    /// <summary>Menor tensão crítica (kN/m²) sob compressão uniforme para a meia onda <paramref name="length"/>.</summary>
    public static double CriticalStress(StripSection section, double length, double e = 200e6, double nu = 0.3)
    {
        ArgumentNullException.ThrowIfNull(section);
        Nbr8800.Positive(length, e);
        var n = section.Nodes.Count * 4;
        var k = new double[n, n];
        var kg = new double[n, n];
        foreach (var s in section.Strips)
        {
            var (kl, gl) = Local(section.Width(s), s.Thickness, length, e, nu, section.Stresses?[s.I] ?? 1, section.Stresses?[s.J] ?? 1);
            var t = Transformation(section, s);
            var map = new[] { 4 * s.I, 4 * s.I + 1, 4 * s.I + 2, 4 * s.I + 3, 4 * s.J, 4 * s.J + 1, 4 * s.J + 2, 4 * s.J + 3 };
            var kGlobal = TripleProduct(t, kl);
            var gGlobal = TripleProduct(t, gl);
            for (var a = 0; a < 8; a++)
                for (var b = 0; b < 8; b++)
                {
                    k[map[a], map[b]] += kGlobal[a, b];
                    kg[map[a], map[b]] += gGlobal[a, b];
                }
        }

        var fixedDofs = section.Restraints.Select(r => 4 * r.Node + r.Dof).ToHashSet();
        var free = Enumerable.Range(0, n).Where(i => !fixedDofs.Contains(i)).ToArray();
        var kr = Reduce(k, free);
        var gr = Reduce(kg, free);
        return SmallestPositive(kr, gr);
    }

    /// <summary>Curva de assinatura entre as meias ondas dadas (escala logarítmica) e os dois primeiros mínimos, refinados.</summary>
    public static SignatureCurve Signature(StripSection section, double minLength, double maxLength, int points = 60, double e = 200e6, double nu = 0.3)
    {
        Nbr8800.Positive(minLength, maxLength);
        // Cada meia onda é um problema à parte. Parallel.For avança na própria thread de quem chama mesmo sem outra livre: as
        // verificações das barras já rodam em paralelo e podem estar todas esperando esta curva.
        var curve = new SignaturePoint[points];
        try
        {
            Parallel.For(0, points, i =>
            {
                var l = minLength * Math.Pow(maxLength / minLength, (double)i / (points - 1));
                curve[i] = new SignaturePoint(l, CriticalStress(section, l, e, nu));
            });
        }
        catch (AggregateException error)
        {
            // Seção sem restrição ou sem flambagem: quem chama espera a exceção de CriticalStress, não o pacote do Parallel.
            ExceptionDispatchInfo.Throw(error.InnerExceptions[0]);
        }

        var minima = new List<SignaturePoint>();
        for (var i = 1; i < curve.Length - 1; i++)
        {
            if (curve[i].CriticalStress < curve[i - 1].CriticalStress && curve[i].CriticalStress <= curve[i + 1].CriticalStress)
                minima.Add(Refine(section, curve[i - 1].HalfWavelength, curve[i + 1].HalfWavelength, e, nu));
        }

        return new SignatureCurve(curve, minima.ElementAtOrDefault(0), minima.ElementAtOrDefault(1), section.Area);
    }

    /// <summary>
    /// N_dist da NBR 14762 (9.7.3) pelo segundo mínimo da curva de assinatura, com a trilha; nulo se a curva não tiver
    /// mínimo distorcional (por exemplo, U simples).
    /// </summary>
    public static CalcStep DistortionalForce(StripSection section, double minLength, double maxLength, double e = 200e6)
    {
        var sig = Signature(section, minLength, maxLength, e: e);
        return new CalcStep
        {
            Id = "nbr14762.distorcional.ndist",
            Title = "Força axial de flambagem distorcional elástica por faixas finitas",
            Formula = "N_dist = σ_dist · A, σ_dist no segundo mínimo da curva de assinatura (o primeiro é o local)",
            Symbols = new[]
            {
                S("σ_ℓ", sig.Local?.CriticalStress ?? double.NaN, "kN/m²", "mínimo local"), S("L_ℓ", sig.Local?.HalfWavelength ?? double.NaN, "m", "meia onda local"),
                S("σ_dist", sig.Distortional?.CriticalStress ?? double.NaN, "kN/m²", "mínimo distorcional"), S("L_dist", sig.Distortional?.HalfWavelength ?? double.NaN, "m", "meia onda distorcional"),
                S("A", sig.Area, "m²", "área da linha média"),
            },
            Value = sig.DistortionalForce ?? double.NaN,
            Unit = "kN",
            Norm = Nbr14762.Ref("9.7.3 e C.2"),
            Books = new[] { new BookReference("cheung-1976", "método das faixas finitas"), new BookReference("schafer-adany-2006", "curva de assinatura") },
            Comment = sig.Distortional is null ? "A curva não tem segundo mínimo: sem modo distorcional identificável." : null,
        };
    }

    /// <summary>
    /// M_ℓ e M_dist da NBR 14762 (9.8.2.1 e 9.8.2.3) por faixas finitas sob flexão em relação ao eixo horizontal:
    /// tensões críticas na fibra comprimida vezes W_c. O valor do passo é M_dist (NaN sem segundo mínimo); M_ℓ vai nos
    /// símbolos.
    /// </summary>
    public static CalcStep BendingMoments(StripSection section, double minLength, double maxLength, double e = 200e6)
    {
        ArgumentNullException.ThrowIfNull(section);
        var (bending, wc) = section.BendingAboutX();
        var sig = Signature(bending, minLength, maxLength, e: e);
        return new CalcStep
        {
            Id = "nbr14762.flexao.faixasfinitas",
            Title = "Momentos de flambagem local e distorcional elásticos por faixas finitas",
            Formula = "M = σ_cr · W_c, nos mínimos da curva de assinatura sob flexão",
            Symbols = new[]
            {
                S("M_ℓ", (sig.Local?.CriticalStress ?? double.NaN) * wc, "kN·m", "mínimo local"), S("L_ℓ", sig.Local?.HalfWavelength ?? double.NaN, "m", "meia onda local"),
                S("M_dist", (sig.Distortional?.CriticalStress ?? double.NaN) * wc, "kN·m", "mínimo distorcional"), S("L_dist", sig.Distortional?.HalfWavelength ?? double.NaN, "m", "meia onda distorcional"),
                S("W_c", wc, "m³", "fibra comprimida, linha média"),
            },
            Value = (sig.Distortional?.CriticalStress ?? double.NaN) * wc,
            Unit = "kN·m",
            Norm = Nbr14762.Ref("9.8.2.3 e C.2"),
            Books = new[] { new BookReference("cheung-1976", "método das faixas finitas"), new BookReference("schafer-adany-2006", "curva de assinatura") },
        };
    }

    private static SignaturePoint Refine(StripSection section, double a, double b, double e, double nu)
    {
        // Busca de seção áurea em log(L).
        double la = Math.Log(a), lb = Math.Log(b);
        var g = (Math.Sqrt(5) - 1) / 2;
        double x1 = lb - g * (lb - la), x2 = la + g * (lb - la);
        double f1 = CriticalStress(section, Math.Exp(x1), e, nu), f2 = CriticalStress(section, Math.Exp(x2), e, nu);
        for (var i = 0; i < 25; i++)
        {
            if (f1 < f2) { lb = x2; x2 = x1; f2 = f1; x1 = lb - g * (lb - la); f1 = CriticalStress(section, Math.Exp(x1), e, nu); }
            else { la = x1; x1 = x2; f1 = f2; x2 = la + g * (lb - la); f2 = CriticalStress(section, Math.Exp(x2), e, nu); }
        }

        var x = f1 < f2 ? x1 : x2;
        return new SignaturePoint(Math.Exp(x), Math.Min(f1, f2));
    }

    // Matrizes locais 8 × 8, graus [u1 v1 w1 θ1 u2 v2 w2 θ2], integradas por Gauss na largura (exatas para os polinômios).
    internal static (double[,] K, double[,] Kg) Local(double b, double t, double a, double e, double nu, double stressI = 1, double stressJ = 1)
    {
        var k = new double[8, 8];
        var g = new double[8, 8];
        var km = Math.PI / a;
        var e1 = e / (1 - nu * nu);
        var gm = e / (2 * (1 + nu));
        var d = e1 * t * t * t / 12;
        double[] xs = { -0.8611363115940526, -0.3399810435848563, 0.3399810435848563, 0.8611363115940526 };
        double[] ws = { 0.3478548451374538, 0.6521451548625461, 0.6521451548625461, 0.3478548451374538 };
        int[] mem = { 0, 1, 4, 5 };
        int[] ben = { 2, 3, 6, 7 };
        for (var q = 0; q < 4; q++)
        {
            var x = (xs[q] + 1) / 2 * b;
            var w = ws[q] * b / 2 * a / 2; // Gauss na largura e a/2 na longitudinal
            var xi = x / b;
            var sigma = stressI * (1 - xi) + stressJ * xi;
            double[] nL = { 1 - xi, xi };
            double[] dL = { -1 / b, 1 / b };
            double[] h = { 1 - 3 * xi * xi + 2 * xi * xi * xi, b * (xi - 2 * xi * xi + xi * xi * xi), 3 * xi * xi - 2 * xi * xi * xi, b * (-xi * xi + xi * xi * xi) };
            double[] h1 = { (-6 * xi + 6 * xi * xi) / b, 1 - 4 * xi + 3 * xi * xi, (6 * xi - 6 * xi * xi) / b, -2 * xi + 3 * xi * xi };
            double[] h2 = { (-6 + 12 * xi) / (b * b), (-4 + 6 * xi) / b, (6 - 12 * xi) / (b * b), (-2 + 6 * xi) / b };

            // Membrana: [u1 v1 u2 v2]
            var ex = new[] { dL[0], 0, dL[1], 0 };
            var ey = new[] { 0, -km * nL[0], 0, -km * nL[1] };
            var gxy = new[] { km * nL[0], dL[0], km * nL[1], dL[1] };
            var gu = new[] { km * nL[0], 0, km * nL[1], 0 };
            var gv = new[] { 0, km * nL[0], 0, km * nL[1] };
            for (var i = 0; i < 4; i++)
                for (var j = 0; j < 4; j++)
                {
                    k[mem[i], mem[j]] += w * t * (e1 * (ex[i] * ex[j] + ey[i] * ey[j] + nu * (ex[i] * ey[j] + ey[i] * ex[j])) + gm * gxy[i] * gxy[j]);
                    g[mem[i], mem[j]] += w * t * sigma * (gu[i] * gu[j] + gv[i] * gv[j]);
                }

            // Flexão: [w1 θ1 w2 θ2]
            var kx = h2.Select(v => -v).ToArray();
            var ky = h.Select(v => km * km * v).ToArray();
            var kxy = h1.Select(v => -2 * km * v).ToArray();
            var gw = h.Select(v => km * v).ToArray();
            for (var i = 0; i < 4; i++)
                for (var j = 0; j < 4; j++)
                {
                    k[ben[i], ben[j]] += w * d * (kx[i] * kx[j] + ky[i] * ky[j] + nu * (kx[i] * ky[j] + ky[i] * kx[j]) + (1 - nu) / 2 * kxy[i] * kxy[j]);
                    g[ben[i], ben[j]] += w * t * sigma * gw[i] * gw[j];
                }
        }

        return (k, g);
    }

    private static double[,] Transformation(StripSection section, Strip s)
    {
        var b = section.Width(s);
        var c = (section.Nodes[s.J].X - section.Nodes[s.I].X) / b;
        var sn = (section.Nodes[s.J].Z - section.Nodes[s.I].Z) / b;
        var t = new double[8, 8];
        for (var node = 0; node < 2; node++)
        {
            var o = 4 * node;
            t[o, o] = c; t[o, o + 2] = sn;        // u = c·U + s·W
            t[o + 1, o + 1] = 1;                   // v = V
            t[o + 2, o] = -sn; t[o + 2, o + 2] = c; // w = −s·U + c·W
            t[o + 3, o + 3] = 1;                   // θ = Θ
        }

        return t;
    }

    private static double[,] TripleProduct(double[,] t, double[,] k)
    {
        var r = new double[8, 8];
        for (var i = 0; i < 8; i++)
            for (var j = 0; j < 8; j++)
            {
                double sum = 0;
                for (var p = 0; p < 8; p++)
                {
                    if (t[p, i] == 0) continue;
                    for (var q = 0; q < 8; q++)
                        sum += t[p, i] * k[p, q] * t[q, j];
                }

                r[i, j] = sum;
            }

        return r;
    }

    private static double[,] Reduce(double[,] m, int[] keep)
    {
        var r = new double[keep.Length, keep.Length];
        for (var i = 0; i < keep.Length; i++)
            for (var j = 0; j < keep.Length; j++)
                r[i, j] = m[keep[i], keep[j]];
        return r;
    }

    // K·d = λ·Kg·d: Cholesky de K, C = L⁻¹·Kg·L⁻ᵀ; λ = 1/μ_max.
    private static double SmallestPositive(double[,] k, double[,] kg)
    {
        var n = k.GetLength(0);
        // As faixas ligam só nós vizinhos: cada linha tem coeficientes a partir de first[i], e L começa na mesma coluna.
        var first = new int[n];
        for (var i = 0; i < n; i++)
            while (first[i] < i && k[i, first[i]] == 0 && kg[i, first[i]] == 0) first[i]++;
        var l = new double[n, n];
        for (var j = 0; j < n; j++)
        {
            var sum = k[j, j];
            for (var p = first[j]; p < j; p++) sum -= l[j, p] * l[j, p];
            if (sum <= 0) throw new InvalidOperationException("Rigidez não positiva: a seção tem modo de corpo rígido ou restrições insuficientes.");
            l[j, j] = Math.Sqrt(sum);
            for (var i = j + 1; i < n; i++)
            {
                if (first[i] > j) continue;
                var v = k[i, j];
                for (var p = Math.Max(first[i], first[j]); p < j; p++) v -= l[i, p] * l[j, p];
                l[i, j] = v / l[j, j];
            }
        }

        var mu = LargestEigenvalue(l, kg, first);
        if (mu <= 0) throw new InvalidOperationException("Sem flambagem sob compressão.");
        return 1 / mu;
    }

    /// <summary>
    /// Maior autovalor de C = L⁻¹·Kg·L⁻ᵀ por Lanczos com reortogonalização completa, sem montar C: cada passo é uma
    /// substituição em Lᵀ, um produto por Kg e uma substituição em L (n² cada). Montar C e diagonalizar por Jacobi custava
    /// ~1,5 s por perfil dobrado na troca de perfil. Os valores de Ritz da tridiagonal saem por bisseção (sequência de
    /// Sturm); para quando o maior deles estabiliza ou o subespaço se esgota.
    /// </summary>
    private static double LargestEigenvalue(double[,] l, double[,] kg, int[] first)
    {
        var n = l.GetLength(0);
        // Última linha com coeficiente em cada coluna.
        var last = new int[n];
        for (var i = 0; i < n; i++)
            for (var j = first[i]; j <= i; j++)
                last[j] = i;
        double[] Apply(double[] v)
        {
            var w = new double[n];
            for (var i = n - 1; i >= 0; i--)
            {
                var x = v[i];
                for (var p = i + 1; p <= last[i]; p++) x -= l[p, i] * w[p];
                w[i] = x / l[i, i];
            }

            var z = new double[n];
            for (var i = 0; i < n; i++)
            {
                var x = 0.0;
                for (var j = first[i]; j <= last[i]; j++) x += kg[i, j] * w[j];
                z[i] = x;
            }

            for (var i = 0; i < n; i++)
            {
                var x = z[i];
                for (var p = first[i]; p < i; p++) x -= l[i, p] * z[p];
                z[i] = x / l[i, i];
            }

            return z;
        }

        // Vetor inicial sem simetria, para não ser ortogonal ao modo procurado.
        var q = Enumerable.Range(0, n).Select(i => 1 + 0.5 * Math.Sin(1.7 * i + 0.3)).ToArray();
        var norm0 = Math.Sqrt(q.Sum(x => x * x));
        for (var i = 0; i < n; i++) q[i] /= norm0;
        var basis = new List<double[]>();
        var alpha = new List<double>();
        var beta = new List<double>();
        double previous = double.NaN;
        var stable = 0;
        for (var step = 0; step < n; step++)
        {
            basis.Add(q);
            var r = Apply(q);
            var a = 0.0;
            for (var i = 0; i < n; i++) a += r[i] * q[i];
            alpha.Add(a);
            // Reortogonalização completa (duas passadas): estável mesmo com autovalores próximos.
            for (var pass = 0; pass < 2; pass++)
                foreach (var v in basis)
                {
                    var c = 0.0;
                    for (var i = 0; i < n; i++) c += r[i] * v[i];
                    for (var i = 0; i < n; i++) r[i] -= c * v[i];
                }

            var largest = LargestTridiagonal(CollectionsMarshal.AsSpan(alpha), CollectionsMarshal.AsSpan(beta));
            stable = Math.Abs(largest - previous) <= 1e-13 * Math.Abs(largest) ? stable + 1 : 0;
            previous = largest;
            var b = Math.Sqrt(r.Sum(x => x * x));
            if (stable >= 3 || b <= 1e-14 * Math.Abs(largest))
                return largest;
            beta.Add(b);
            q = r.Select(x => x / b).ToArray();
        }

        return previous;
    }

    /// <summary>Maior autovalor da tridiagonal simétrica (diagonal <paramref name="d"/>, fora dela <paramref name="e"/>) por bisseção.</summary>
    private static double LargestTridiagonal(ReadOnlySpan<double> d, ReadOnlySpan<double> e)
    {
        var m = d.Length;
        double lo = double.MaxValue, hi = double.MinValue;
        for (var i = 0; i < m; i++)
        {
            var radius = (i > 0 ? Math.Abs(e[i - 1]) : 0) + (i < m - 1 ? Math.Abs(e[i]) : 0);
            lo = Math.Min(lo, d[i] - radius);
            hi = Math.Max(hi, d[i] + radius);
        }

        // Quantos autovalores abaixo de x (sequência de Sturm).
        static int Below(ReadOnlySpan<double> d, ReadOnlySpan<double> e, double x)
        {
            var count = 0;
            var u = 1.0;
            for (var i = 0; i < d.Length; i++)
            {
                u = d[i] - x - (i > 0 ? e[i - 1] * e[i - 1] / u : 0);
                if (u == 0) u = 1e-300;
                if (u < 0) count++;
            }

            return count;
        }

        for (var it = 0; it < 200 && hi - lo > 1e-15 * Math.Max(Math.Abs(hi), Math.Abs(lo)); it++)
        {
            var mid = (lo + hi) / 2;
            if (Below(d, e, mid) == m) hi = mid; else lo = mid;
        }

        return (lo + hi) / 2;
    }
}
