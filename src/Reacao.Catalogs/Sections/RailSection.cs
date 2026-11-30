using Corner = Reacao.Catalogs.Sections.Outline.Corner;

namespace Reacao.Catalogs.Sections;

/// <summary>
/// Trilho Vignole (ABNT NBR 7590:2012, Anexo A): patim, alma e boleto, com as superfícies de ajuste da
/// tala inclinadas. Origem do contorno no meio da base do patim.
/// <para>
/// As alturas do patim e do boleto são medidas no eixo do trilho, até o encontro das superfícies
/// inclinadas (como nas figuras da norma). As faces da alma são arcos de raio grande, com a espessura
/// mínima tw na altura do centro do raio, e o topo do boleto tem raio de coroamento; os dois arcos
/// entram no contorno como poligonais. Simplificações em relação ao desenho da norma: laterais do
/// boleto verticais, um só raio na alma e no coroamento e sem os raios de 1,59 mm.
/// </para>
/// </summary>
public sealed class RailSection : SectionShapeBase
{
    /// <param name="h">Altura total.</param>
    /// <param name="b">Largura do patim.</param>
    /// <param name="c">Largura do boleto.</param>
    /// <param name="tw">Espessura da alma.</param>
    /// <param name="headHeight">Altura do boleto, medida no eixo.</param>
    /// <param name="baseHeight">Altura do patim, medida no eixo.</param>
    /// <param name="slope">Inclinação das superfícies de ajuste da tala (0,25 para 1:4).</param>
    /// <param name="headFillet">Raio de concordância entre a alma e o boleto.</param>
    /// <param name="baseFillet">Raio de concordância entre a alma e o patim.</param>
    /// <param name="headCorner">Raio dos cantos superiores do boleto.</param>
    public RailSection(double h, double b, double c, double tw, double headHeight, double baseHeight, double slope,
        double headFillet = 0, double baseFillet = 0, double headCorner = 0,
        double webRadius = 0, double webRadiusHeight = 0, double crownRadius = 0, string? name = null) : base(name)
    {
        H = Positive(h, nameof(h));
        B = Positive(b, nameof(b));
        C = Positive(c, nameof(c));
        Tw = Positive(tw, nameof(tw));
        HeadHeight = Positive(headHeight, nameof(headHeight));
        BaseHeight = Positive(baseHeight, nameof(baseHeight));
        if (slope < 0) throw new ArgumentOutOfRangeException(nameof(slope), slope, "A inclinação não pode ser negativa.");
        if (headFillet < 0 || baseFillet < 0 || headCorner < 0) throw new ArgumentOutOfRangeException(nameof(headFillet), "Os raios não podem ser negativos.");
        Slope = slope;
        HeadFillet = headFillet;
        BaseFillet = baseFillet;
        HeadCorner = headCorner;
        if (webRadius < 0 || crownRadius < 0) throw new ArgumentOutOfRangeException(nameof(webRadius), "Os raios não podem ser negativos.");
        WebRadius = webRadius;
        WebRadiusHeight = webRadius > 0 ? webRadiusHeight : 0;
        CrownRadius = crownRadius;
        Require(webRadius == 0 || (webRadiusHeight > baseHeight && webRadiusHeight < h - headHeight && webRadius > h),
            "O centro do raio da alma deve ficar entre o patim e o boleto, e o raio deve ser maior que a altura.");
        Require(crownRadius == 0 || crownRadius > c, "O raio de coroamento deve ser maior que a largura do boleto.");
        Require(tw < c && tw < b, "A alma deve ser mais fina que o boleto e o patim.");
        Require(headHeight + baseHeight < h, "O boleto e o patim não cabem na altura do trilho.");
        Require(BaseEdge > 0 && HeadEdge > 0, "Com essa inclinação o patim ou o boleto fica sem espessura na borda.");
        Require(2 * headCorner <= c && headCorner <= HeadEdge, "O raio do canto não cabe no boleto.");
    }

    public double H { get; }
    public double B { get; }
    public double C { get; }
    public double Tw { get; }
    public double HeadHeight { get; }
    public double BaseHeight { get; }
    public double Slope { get; }
    public double HeadFillet { get; }
    public double BaseFillet { get; }
    public double HeadCorner { get; }

    /// <summary>Raio das faces da alma (zero: faces planas).</summary>
    public double WebRadius { get; }

    /// <summary>Altura, a partir da base, do centro do raio da alma, onde a espessura é tw.</summary>
    public double WebRadiusHeight { get; }

    /// <summary>Raio de coroamento do topo do boleto (zero: topo plano).</summary>
    public double CrownRadius { get; }

    /// <summary>Espessura do patim na borda.</summary>
    public double BaseEdge => BaseHeight - Slope * B / 2;

    /// <summary>Altura da lateral do boleto.</summary>
    public double HeadEdge => HeadHeight - Slope * C / 2;

    protected override string DefaultName => $"Trilho {F(H)} x {F(B)} x {F(C)} x {F(Tw)}";

    /// <summary>Meia espessura da alma na altura y.</summary>
    private double HalfWeb(double y) => WebRadius > 0
        ? Tw / 2 + WebRadius - Math.Sqrt(WebRadius * WebRadius - (y - WebRadiusHeight) * (y - WebRadiusHeight))
        : Tw / 2;

    /// <summary>Rebaixo do topo do boleto à distância x do eixo, pelo raio de coroamento.</summary>
    private double CrownDrop(double x) => CrownRadius > 0 ? CrownRadius - Math.Sqrt(CrownRadius * CrownRadius - x * x) : 0;

    protected override SectionProperties Compute()
    {
        double b = B / 2, c = C / 2;
        // Encontro da face da alma com as superfícies inclinadas: ponto fixo de y = f(meia espessura em y).
        double yBase = BaseHeight, yHead = H - HeadHeight;
        for (var i = 0; i < 50; i++)
        {
            yBase = BaseHeight - Slope * HalfWeb(yBase);
            yHead = H - HeadHeight + Slope * HalfWeb(yHead);
        }
        var headUnder = H - HeadHeight + Slope * c;

        var right = new List<Corner> { new(b, 0), new(b, BaseEdge) };
        // Cordas longas o bastante para a concordância caber no primeiro e no último trecho; com raios
        // de centenas de milímetros a flecha de cada corda fica abaixo de 0,2 mm.
        var webChord = Math.Max(1.2 * Math.Max(BaseFillet, HeadFillet), (yHead - yBase) / 24);
        var webPoints = WebRadius > 0 ? Math.Max(1, (int)Math.Floor((yHead - yBase) / webChord)) : 1;
        for (var i = 0; i <= webPoints; i++)
        {
            var y = yBase + (yHead - yBase) * i / webPoints;
            right.Add(new Corner(HalfWeb(y), y, i == 0 ? BaseFillet : i == webPoints ? HeadFillet : 0));
        }
        right.Add(new Corner(c, headUnder));
        right.Add(new Corner(c, H - CrownDrop(c), HeadCorner));
        if (CrownRadius > 0)
        {
            var crownPoints = Math.Max(1, (int)Math.Floor(c / Math.Max(1.2 * HeadCorner, c / 12)));
            for (var i = 1; i < crownPoints; i++)
            {
                var x = c * (1 - (double)i / crownPoints);
                right.Add(new Corner(x, H - CrownDrop(x)));
            }
        }

        var corners = new List<Corner>(right);
        if (CrownRadius > 0) corners.Add(new Corner(0, H));
        for (var i = right.Count - 1; i >= 0; i--) corners.Add(new Corner(-right[i].X, right[i].Y, right[i].Radius));

        // Torção: soma das constantes de Saint-Venant de três retângulos equivalentes ao patim, à alma
        // e ao boleto (aproximação; o trilho é uma seção cheia e compacta).
        var baseMean = (BaseEdge + yBase) / 2;
        var headMean = (HeadEdge + (H - yHead)) / 2;
        var j = RectangleSection.TorsionConstant(B, baseMean) + RectangleSection.TorsionConstant(yHead - yBase, Tw)
                + RectangleSection.TorsionConstant(C, headMean);

        return new Outline().Add(corners).Build(j);
    }
}
