namespace Reacao.Catalogs.Sections;

/// <summary>
/// Seção cheia de concreto com mesas: alma de largura bw e altura total h, mesa superior e mesa inferior opcionais,
/// cada uma com balanços à esquerda e à direita da alma. Cobre a viga T, a viga L (mesa de um lado só) e a seção I
/// de mesas desiguais e o U (as duas mesas do mesmo lado), todas com cantos vivos. A seção é bruta: sem armadura e sem homogeneização (frente de
/// concreto, etapa C1).
/// <para>
/// Origem do contorno no canto inferior esquerdo da alma (a alma vai de x = 0 a x = bw); os balanços à esquerda
/// ficam em x negativo. Área, centroide, inércias e módulos saem do contorno pelas fórmulas de Green; o módulo
/// plástico pela linha neutra plástica do contorno.
/// </para>
/// <para>
/// Torção: J pela função de tensão de Prandtl no contorno real (<see cref="SaintVenantTorsion"/>), que leva em conta
/// o encontro da mesa com a alma. A soma de retângulos (<see cref="TorsionByRectangles"/>) fica como estimativa de
/// conferência. Sem centro de cisalhamento nem constante de empenamento, desprezáveis numa seção cheia de concreto.
/// </para>
/// </summary>
public sealed class FlangedConcreteSection : SectionShapeBase
{
    /// <param name="h">Altura total.</param>
    /// <param name="bw">Largura da alma.</param>
    /// <param name="topLeft">Balanço da mesa superior à esquerda da alma.</param>
    /// <param name="topRight">Balanço da mesa superior à direita da alma.</param>
    /// <param name="hfs">Espessura da mesa superior (zero: sem mesa superior).</param>
    /// <param name="bottomLeft">Balanço da mesa inferior à esquerda da alma.</param>
    /// <param name="bottomRight">Balanço da mesa inferior à direita da alma.</param>
    /// <param name="hfi">Espessura da mesa inferior (zero: sem mesa inferior).</param>
    public FlangedConcreteSection(double h, double bw, double topLeft, double topRight, double hfs,
        double bottomLeft = 0, double bottomRight = 0, double hfi = 0, string? name = null) : base(name)
    {
        H = Positive(h, nameof(h));
        Bw = Positive(bw, nameof(bw));
        foreach (var (v, n) in new[] { (topLeft, nameof(topLeft)), (topRight, nameof(topRight)), (hfs, nameof(hfs)),
                     (bottomLeft, nameof(bottomLeft)), (bottomRight, nameof(bottomRight)), (hfi, nameof(hfi)) })
        {
            if (!(v >= 0) || !double.IsFinite(v))
                throw new ArgumentOutOfRangeException(n, v, "As cotas da mesa não podem ser negativas.");
        }

        TopLeft = topLeft;
        TopRight = topRight;
        Hfs = hfs;
        BottomLeft = bottomLeft;
        BottomRight = bottomRight;
        Hfi = hfi;
        Require(hfs + hfi < h, "As mesas não cabem na altura da seção.");
        Require(hfs > 0 || topLeft + topRight == 0, "Mesa superior com balanço precisa de espessura.");
        Require(hfi > 0 || bottomLeft + bottomRight == 0, "Mesa inferior com balanço precisa de espessura.");
    }

    /// <summary>Viga T: mesa superior de largura total bf (centrada na alma) e espessura hf.</summary>
    public static FlangedConcreteSection Tee(double h, double bw, double bf, double hf, string? name = null)
    {
        RequireFlange(bf, bw, nameof(bf));
        return new FlangedConcreteSection(h, bw, (bf - bw) / 2, (bf - bw) / 2, hf, name: name);
    }

    /// <summary>Viga L: mesa superior de largura total bf (alma incluída) só para a direita da alma e espessura hf.</summary>
    public static FlangedConcreteSection L(double h, double bw, double bf, double hf, string? name = null)
    {
        RequireFlange(bf, bw, nameof(bf));
        return new FlangedConcreteSection(h, bw, 0, bf - bw, hf, name: name);
    }

    /// <summary>Seção U: duas mesas iguais de comprimento bf (alma incluída) e espessura hf, para a direita da alma.</summary>
    public static FlangedConcreteSection U(double h, double bw, double bf, double hf, string? name = null)
    {
        RequireFlange(bf, bw, nameof(bf));
        return new FlangedConcreteSection(h, bw, 0, bf - bw, hf, 0, bf - bw, hf, name);
    }

    /// <summary>Seção I: mesas superior bfs × hfs e inferior bfi × hfi, centradas na alma.</summary>
    public static FlangedConcreteSection I(double h, double bw, double bfs, double hfs, double bfi, double hfi, string? name = null)
    {
        RequireFlange(bfs, bw, nameof(bfs));
        RequireFlange(bfi, bw, nameof(bfi));
        return new FlangedConcreteSection(h, bw, (bfs - bw) / 2, (bfs - bw) / 2, hfs, (bfi - bw) / 2, (bfi - bw) / 2, hfi, name);
    }

    private static void RequireFlange(double flange, double bw, string name)
    {
        if (!(flange >= bw))
            throw new ArgumentException("A mesa não pode ser mais estreita que a alma.", name);
    }

    public double H { get; }
    public double Bw { get; }
    public double TopLeft { get; }
    public double TopRight { get; }
    public double Hfs { get; }
    public double BottomLeft { get; }
    public double BottomRight { get; }
    public double Hfi { get; }

    /// <summary>Largura total da mesa superior (a alma, se não houver mesa).</summary>
    public double TopWidth => Bw + TopLeft + TopRight;

    /// <summary>Largura total da mesa inferior (a alma, se não houver mesa).</summary>
    public double BottomWidth => Bw + BottomLeft + BottomRight;

    protected override string DefaultName => $"Concreto {F(Bw)} x {F(H)}";

    /// <summary>
    /// Constante de torção pela decomposição em retângulos: a maior entre (a) alma em toda a altura mais os quatro
    /// balanços e (b) as mesas em toda a largura mais a alma entre elas.
    /// </summary>
    public double TorsionByRectangles()
    {
        static double J(double a, double b) => a > 0 && b > 0 ? RectangleSection.TorsionConstant(a, b) : 0;
        var webFull = J(Bw, H) + J(TopLeft, Hfs) + J(TopRight, Hfs) + J(BottomLeft, Hfi) + J(BottomRight, Hfi);
        var flangesFull = J(TopWidth, Hfs) + J(BottomWidth, Hfi) + J(Bw, H - Hfs - Hfi);
        return Math.Max(webFull, flangesFull);
    }

    protected override SectionProperties Compute()
    {
        double w = Bw, top = H - Hfs;
        var points = new List<(double X, double Y)>
        {
            (-BottomLeft, 0), (w + BottomRight, 0), (w + BottomRight, Hfi), (w, Hfi), (w, top), (w + TopRight, top),
            (w + TopRight, H), (-TopLeft, H), (-TopLeft, top), (0, top), (0, Hfi), (-BottomLeft, Hfi),
        };

        // Sem balanço ou sem mesa os vértices se repetem ou ficam alinhados: ficam só os cantos de verdade.
        var corners = new List<(double X, double Y)>();
        foreach (var p in points)
        {
            if (corners.Count == 0 || corners[^1] != p)
                corners.Add(p);
        }

        if (corners.Count > 1 && corners[0] == corners[^1])
            corners.RemoveAt(corners.Count - 1);
        for (var changed = true; changed;)
        {
            changed = false;
            for (var i = 0; i < corners.Count && corners.Count > 3; i++)
            {
                var a = corners[(i + corners.Count - 1) % corners.Count];
                var b = corners[i];
                var c = corners[(i + 1) % corners.Count];
                if (Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) < 1e-15)
                {
                    corners.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
        }

        return new Outline().Add(corners.Select(p => new Outline.Corner(p.X, p.Y)).ToArray())
            .Build(SaintVenantTorsion.Of([corners]));
    }
}

/// <summary>
/// Caixão de concreto de uma ou várias células, com lajes e almas de espessuras próprias: largura b e altura h
/// externas, laje superior ts, laje inferior ti, almas de espessura tw (as duas externas rentes às faces e as internas
/// igualmente espaçadas) e n células iguais. Cantos vivos, seção bruta.
/// <para>
/// Área, centroide, inércias e módulos saem do contorno. Torção pela fórmula de Bredt de várias células na linha média
/// das paredes, cada parede com a sua espessura (<see cref="ThinWalledGraph"/>): aproximada para parede grossa, como o
/// caixão de parede única. Cw = 0 (seção fechada).
/// </para>
/// </summary>
public sealed class CellularBoxSection : SectionShapeBase
{
    public CellularBoxSection(double b, double h, double ts, double ti, double tw, int cells = 1, string? name = null) : base(name)
    {
        B = Positive(b, nameof(b));
        H = Positive(h, nameof(h));
        Ts = Positive(ts, nameof(ts));
        Ti = Positive(ti, nameof(ti));
        Tw = Positive(tw, nameof(tw));
        if (cells < 1) throw new ArgumentOutOfRangeException(nameof(cells), cells, "O caixão tem ao menos uma célula.");
        Cells = cells;
        Require(ts + ti < h, "As lajes não cabem na altura do caixão.");
        Require((cells + 1) * tw < b, "As almas não cabem na largura do caixão.");
    }

    public double B { get; }
    public double H { get; }
    public double Ts { get; }
    public double Ti { get; }
    public double Tw { get; }
    public int Cells { get; }

    /// <summary>Largura livre de cada célula.</summary>
    public double CellWidth => (B - (Cells + 1) * Tw) / Cells;

    protected override string DefaultName => $"Caixão {F(B)} x {F(H)}";

    protected override SectionProperties Compute()
    {
        var outline = new Outline().AddRoundedRectangle(0, 0, B, H, 0);
        var graph = new ThinWalledGraph();
        double yTop = H - Ts / 2, yBottom = Ti / 2;
        for (var i = 0; i < Cells; i++)
        {
            var x0 = Tw + i * (CellWidth + Tw);
            outline.AddRoundedRectangle(x0, Ti, x0 + CellWidth, H - Ts, 0, hole: true);
        }
        for (var i = 0; i <= Cells; i++)
        {
            var x = Tw / 2 + i * (CellWidth + Tw); // eixo da alma i
            graph.Add((x, yBottom), (x, yTop), Tw);
            if (i < Cells)
            {
                var next = x + CellWidth + Tw;
                graph.Add((x, yTop), (next, yTop), Ts);
                graph.Add((x, yBottom), (next, yBottom), Ti);
            }
        }
        var r = graph.Solve();
        return outline.Build(r.J, cw: 0, shearCenter: r.ShearCenter);
    }
}
