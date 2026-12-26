using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Estaca sob o radier: posição, diâmetro, reações (compressão positiva) e carga admissível, kN e m.</summary>
/// <param name="Service">Reação na combinação de serviço, para a carga admissível.</param>
/// <param name="Design">Reação de cálculo, para a punção da estaca no radier.</param>
/// <param name="Capacity">Carga admissível da estaca, já com o efeito de grupo quando ele reduz a capacidade.</param>
public sealed record RaftPile(double X, double Y, double Diameter, double Service, double Design, double Capacity);

/// <summary>Pilar ou pedestal sobre o radier: centro, c1 (paralelo a X) × c2, força e momentos de cálculo, kN e m.</summary>
public sealed record RaftColumn(double X, double Y, double C1, double C2, double Fsd, double Msd1 = 0, double Msd2 = 0);

/// <summary>Armadura do radier por metro, m²/m: inferior e superior nas direções X e Y.</summary>
public sealed record RaftSteel(double BottomX, double BottomY, double TopX, double TopY)
{
    public double Max => Math.Max(Math.Max(BottomX, BottomY), Math.Max(TopX, TopY));
}

/// <summary>Punção de uma estaca no radier, contorno circular (pilar circular invertido), kN/m².</summary>
public sealed record RaftPilePunching(double TauSdC, double TauRd2, double TauSdC1, double TauRd1)
{
    public bool Ok => TauSdC <= TauRd2 && TauSdC1 <= TauRd1;
}

/// <summary>
/// Verificações de um radier estaqueado que só precisam de números (a interação solo-estaca-radier que dá as reações
/// fica com quem monta o modelo): carga de serviço na estaca contra a admissível, punção dos pilares interiores pela
/// NBR 6118:2023 (19.5) descontando as reações de cálculo das estacas cujo centro cai dentro do contorno C', e punção
/// de cada estaca no radier (contornos C e C' circulares, 19.5.2.1, sem armadura de punção). Flexão e cortante por
/// metro saem de <see cref="WoodArmer"/>, <see cref="SlabMinimumSteel"/> e <see cref="SlabShear"/> com os esforços
/// das cascas. Unidades kN e m.
/// </summary>
public static class PiledRaft
{
    /// <summary>Rk/Radm; estaca tracionada sai infinita (a admissível de compressão não vale).</summary>
    public static double PileUtilization(RaftPile pile) =>
        pile.Service < 0 ? double.PositiveInfinity : pile.Service / pile.Capacity;

    /// <summary>Estacas cujo centro fica dentro do contorno C' (a 2d das faces, cantos arredondados) do pilar.</summary>
    // shortcut: decide pelo centro da estaca, sem fração da área cortada; refinar se o contorno passar no meio de estacas grandes.
    public static IEnumerable<RaftPile> InsideC1(RaftColumn column, IEnumerable<RaftPile> piles, double d) =>
        piles.Where(p =>
        {
            var dx = Math.Max(Math.Abs(p.X - column.X) - column.C1 / 2, 0);
            var dy = Math.Max(Math.Abs(p.Y - column.Y) - column.C2 / 2, 0);
            return Math.Sqrt(dx * dx + dy * dy) <= 2 * d;
        });

    /// <summary>Punção do pilar interior: em C', FSd menos as reações de cálculo das estacas dentro dele (não fica negativa); em C, FSd inteira.</summary>
    public static PunchingResult Column(RaftColumn column, IReadOnlyList<RaftPile> piles, double dx, double dy,
        double rhoX, double rhoY, ConcreteDesignParameters concrete, double thickness)
    {
        var d = (dx + dy) / 2;
        var fsd = Math.Max(Math.Abs(column.Fsd) - InsideC1(column, piles, d).Sum(p => Math.Max(p.Design, 0)), 0);
        PunchingResult At(double force) => Punching.Interior(column.C1, column.C2, dx, dy, rhoX, rhoY, force, concrete, column.Msd1, column.Msd2, thickness);
        // As estacas ficam fora do contorno C: na face do pilar passa a força inteira.
        return At(fsd) with { TauSdC = At(Math.Abs(column.Fsd)).TauSdC };
    }

    /// <summary>
    /// Punção da estaca: τSd = Rd/(u·d) com u0 = π·D e u1 = trecho, dentro do radier, do círculo de raio D/2 + 2d
    /// (estaca de borda ou de canto tem C' cortado pelas bordas livres; sem <paramref name="raft"/>, círculo inteiro).
    /// </summary>
    /// <param name="raft">Retângulo do radier (XMin, YMin, XMax, YMax).</param>
    public static RaftPilePunching Pile(RaftPile pile, double dx, double dy, double rhoX, double rhoY,
        ConcreteDesignParameters concrete, (double XMin, double YMin, double XMax, double YMax)? raft = null)
    {
        return Pile(pile, dx, dy, rhoX, rhoY, concrete, ArcInside(pile.X, pile.Y, pile.Diameter / 2 + (dx + dy), raft));
    }

    /// <summary>
    /// Punção da estaca com o comprimento <paramref name="u1"/> de C' já medido (radier de contorno qualquer) e o resto da
    /// força que atravessa C' (<paramref name="others"/>, kN): as estacas vizinhas dentro dele menos os pilares.
    /// </summary>
    public static RaftPilePunching Pile(RaftPile pile, double dx, double dy, double rhoX, double rhoY,
        ConcreteDesignParameters concrete, double u1, double others = 0)
    {
        if (!(pile.Diameter > 0 && dx > 0 && dy > 0)) throw new ArgumentException("Exige diâmetro, dx e dy maiores que zero.");
        var d = (dx + dy) / 2;
        var f = Math.Max(pile.Design, 0);
        return new RaftPilePunching(f / (Math.PI * pile.Diameter * d), Punching.TauRd2(concrete),
            Math.Max(f + others, 0) / (u1 * d), Punching.TauRd1(d, rhoX, rhoY, concrete));
    }

    /// <summary>Comprimento do círculo de centro (x, y) e raio r que fica dentro do retângulo.</summary>
    public static double ArcInside(double x, double y, double r, (double XMin, double YMin, double XMax, double YMax)? box)
    {
        return box is not { } b ? 2 * Math.PI * r : ArcInside(x, y, r, (px, py) => px >= b.XMin && px <= b.XMax && py >= b.YMin && py <= b.YMax);
    }

    /// <summary>Comprimento do círculo que fica dentro de um contorno qualquer, dado pelo teste de ponto.</summary>
    public static double ArcInside(double x, double y, double r, Func<double, double, bool> inside)
    {
        const int n = 7200; // 0,05°: erro de discretização bem abaixo de 0,1 %
        return 2 * Math.PI * r / n * Enumerable.Range(0, n).Select(i => 2 * Math.PI * (i + 0.5) / n)
            .Count(t => inside(x + r * Math.Cos(t), y + r * Math.Sin(t)));
    }

    /// <summary>
    /// Armadura de um ponto do radier: momentos de Wood e Armer de (mxd, myd, mxyd) de cálculo (mx &gt; 0 traciona a face
    /// inferior), flexão por faixa de 1 m e, em cada face e direção, nunca menos que a mínima de 17.3.5.2.1 (0,15 % de Ac
    /// no C30). y por dentro de x: dy &lt; dx.
    /// shortcut: mínima cheia nas duas faces (como armadura negativa da Tabela 19.1), a favor da segurança no radier espesso.
    /// </summary>
    public static RaftSteel Reinforcement(double mxd, double myd, double mxyd, double h, double dx, double dy,
        ConcreteDesignParameters concrete, double fyk = 500_000)
    {
        var m = WoodArmer.Moments(mxd, myd, mxyd);
        var fyd = fyk / 1.15;
        double Steel(double md, double d) =>
            Math.Max(WoodArmer.SteelPerMeter(md, h, d, concrete, fyk), Beams.RectangularBeamFlexure.MinimumSteel(1, h, d, concrete, fyd));
        return new RaftSteel(Steel(m.BottomX, dx), Steel(m.BottomY, dy), Steel(m.TopX, dx), Steel(m.TopY, dy));
    }
}
