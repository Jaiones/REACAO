using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Punção em pilar interno (ABNT NBR 6118:2023, 19.5), em conta fechada pelas expressões de 19.5.2 e 19.5.3, no roteiro
/// de R. C. Carvalho e L. M. Pinheiro, <i>Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado</i>, vol. 2,
/// Pini, 2009 (lajes lisas e punção).
/// </summary>
public class PunchingTests
{
    private static readonly ConcreteDesignParameters C30 = new(30);

    [Fact]
    public void InteriorColumnWithoutMoment()
    {
        // Pilar 40 × 40, d = 15 cm, ρx = ρy = 1 %, FSd = 600 kN.
        // C: u0 = 1,6 m, τSd = 2500 kN/m²; τRd2 = 0,27·0,88·21 429 = 5091 kN/m².
        // C': u = 1,6 + 2π·0,30 = 3,485 m, τSd = 1147,8; ke = 1 + √(20/15) = 2,15 → 2; τRd1 = 0,13·2·30^(1/3) = 0,808 MPa.
        var r = Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30);
        Assert.Equal(2500, r.TauSdC, 6);
        Assert.Equal(5091.4, r.TauRd2, 1);
        Assert.True(r.CrushingOk);
        Assert.Equal(1147.8, r.TauSdC1, 1);
        Assert.Equal(807.9, r.TauRd1, 1);
        Assert.True(r.NeedsReinforcement);

        // Asw com sr = 0,75·d e conectores a 300 MPa (laje até 15 cm): τRd3 volta a τSd. Asw = 4,586 cm² por contorno.
        var u = Punching.Perimeter(0.40, 0.40, 0.30);
        Assert.Equal(r.TauSdC1, Punching.TauRd3(0.15, 0.01, 0.01, C30, r.AswRequired, 0.1125, u, 300_000), 6);
        Assert.Equal(4.586e-4, r.AswRequired, 7);
    }

    [Fact]
    public void StudsReachTheContourThatNeedsNoSteel()
    {
        // Mesmo pilar: s0 = 0,5·15 = 7,5 cm e sr = 0,75·15 = 11,25, na obra 11 cm. C'' dispensa a armadura com
        // u ≥ 600/(0,15·807,9) = 4,951 m, isto é, a 53,3 cm da face, 23,3 cm até o último conector: 7,5 + 2·11 = 29,5, três por
        // linha (19.5.3.4 e 20.4). Em C'', 1,6 + 2π·0,595 = 5,339 m: τSd = 749,3.
        // Asw = 4,586 cm² pede 6 φ10, mas no último contorno (3,454 m) o limite de 2d = 30 cm entre conectores pede 12 linhas.
        var s = Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30).Steel!;
        Assert.Equal((12, 3, 0.010), (s.Lines, s.Contours, s.Diameter));
        Assert.Equal((0.075, 0.11), (Math.Round(s.S0, 9), Math.Round(s.Sr, 9)));
        Assert.Equal(749.3, s.TauOuter, 1);

        // sr = 0,5·d: Asw cai na proporção 0,5/0,75 e a linha precisa de quatro conectores (7,5 + 3·7,5 = 30 cm).
        var close = Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30, settings: new(SpacingRatio: 0.5));
        Assert.Equal(4.586e-4 / 1.5, close.AswRequired, 7);
        Assert.Equal((4, 0.075), (close.Steel!.Contours, Math.Round(close.Steel.Sr, 9)));

        // Bitola fina: 4,586/0,196 = 23,4 → 24 linhas φ5.
        Assert.Equal(24, Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30, settings: new(Diameter: 0.005)).Steel!.Lines);
        Assert.Throws<ArgumentException>(() => Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30, settings: new(SpacingRatio: 0.8)));
    }

    [Fact]
    public void StabilityThatReliesOnTheSlabAsksForSteelForHalfTheForce()
    {
        // FSd = 300 kN passa sem armadura (τSd = 574 < 808). Com a estabilidade global na laje, 19.5.3.5 pede metade da força:
        // Asw = 0,5·300·0,75/(1,5·300 000) = 2,5 cm² por contorno, em pelo menos três contornos.
        Assert.False(Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 300, C30).NeedsReinforcement);
        var r = Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 300, C30, settings: new(GlobalStability: true));
        Assert.Equal(2.5e-4, r.AswRequired, 9);
        Assert.Equal(3, r.Steel!.Contours);

        // Com τSd > τRd1 vale o maior dos dois: 600 kN pede 5,0 pela metade da força contra 4,586.
        Assert.Equal(5.0e-4, Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30, settings: new(GlobalStability: true)).AswRequired, 9);
        Assert.Equal(1.25e-4, Punching.Edge(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 150, C30, settings: new(GlobalStability: true)).AswRequired, 9);
        Assert.Equal(0.5e-4, Punching.Corner(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 60, C30, settings: new(GlobalStability: true)).AswRequired, 9);
    }

    [Fact]
    public void TransferredMomentAddsKTerm()
    {
        // Wp = 0,4²/2 + 0,16 + 4·0,4·0,15 + 16·0,15² + 2π·0,15·0,4 = 1,2170 m²; K = 0,60: +0,6·50/(1,2170·0,15) = 164,3.
        var plain = Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30);
        var withM = Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30, msd1: 50);
        Assert.Equal(1.21699, Punching.Wp(0.40, 0.40, 0.15), 5);
        Assert.Equal(164.3, withM.TauSdC1 - plain.TauSdC1, 1);
    }

    [Fact]
    public void TablesAndLimits()
    {
        Assert.Equal(0.45, Punching.K(0.3));
        Assert.Equal(0.65, Punching.K(1.5), 12);
        Assert.Equal(0.80, Punching.K(4));
        Assert.Equal(300_000, Punching.Fywd(0.12));
        Assert.Equal(250_000 + (434_782.6 - 250_000) / 2, Punching.Fywd(0.25, studs: false), 0);
        Assert.Equal(500_000 / 1.15, Punching.Fywd(0.40), 6);
        Assert.Equal(0, Punching.SigmaCp(800, 3000));
        Assert.Equal(3500, Punching.SigmaCp(4000, 5000));
        Assert.Equal(1.5 * 500 / 434_782.6, Punching.ProgressiveCollapseSteel(500), 9);
        Assert.Throws<ArgumentOutOfRangeException>(() => Punching.TauRd3(0.15, 0.01, 0.01, C30, 1e-4, 0.2, 3, 300_000));
    }

    [Fact]
    public void NumericWpMatchesClosedFormula()
    {
        // A integral ∫|e|·dℓ de 19.5.2.2 sobre o contorno a 2d reproduz a fórmula fechada do pilar retangular.
        Assert.Equal(Punching.Wp(0.40, 0.25, 0.15), Punching.WpNumeric(0.40, 0.25, 0.15), 3);
        Assert.Equal(Punching.Wp(0.25, 0.60, 0.12), Punching.WpNumeric(0.25, 0.60, 0.12), 3);
    }

    [Fact]
    public void EdgeColumnReducedPerimeterAndEccentricity()
    {
        // Pilar 40 × 40 na borda, d = 15 cm: a = min(22,5; 20) = 20 cm; u* = 2·0,20 + 0,40 + 2π·0,15 = 1,7425 m.
        // e* = (a·C1 − a² + π·d·C1 + 8·d² + C1·C2/2 + 2·d·C2)/u* = 0,6085/1,7425 = 0,3492 m do centro do pilar.
        var (u, uStar, eStar) = Punching.EdgeGeometry(0.40, 0.40, 0.15);
        Assert.Equal(2 * 0.40 + 0.40 + 2 * Math.PI * 0.15, u, 3);
        Assert.Equal(1.7425, uStar, 3);
        Assert.Equal(0.3492, eStar, 3);

        // Sem momento: τSd = FSd/(u*·d); com MSd1 < FSd·e*, MSd1 = 0 e nada muda.
        var r = Punching.Edge(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 300, C30);
        Assert.Equal(300 / (uStar * 0.15), r.TauSdC1, 6);
        Assert.Equal(r.TauSdC1, Punching.Edge(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 300, C30, msd1: 50).TauSdC1, 9);
        Assert.True(Punching.Edge(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 300, C30, msd1: 150).TauSdC1 > r.TauSdC1);
    }

    [Fact]
    public void ReversedEdgeMomentAddsToTheContourEccentricity()
    {
        // Pilar 40 × 40 rente à borda, d = 17 cm, FSd = 150 kN, e o vento inverte o momento: 100 kN·m para fora da laje. O contorno
        // reduzido supõe a excentricidade para dentro (EN 1992-1-1, 6.4.3(4)): vale o inteiro, a 2d.
        // u = 2·0,40 + 0,40 + 2π·0,17 = 2,268 m; o centroide fica a (1,068·0,4165 + 0,40·0,54)/2,268 = 0,2913 m do centro do pilar.
        // M1 = 100 + 150·0,2913 = 143,7 kN·m; ∫|e|dℓ em torno do centro = 2·0,2²·½·2 + 1,068·0,4165 + 0,40·0,54 = 0,7408 m²; K1 = 0,60.
        // τSd = 150/(2,268·0,17) + 0,60·143,7/(0,7408·0,17) = 389,0 + 684,7 = 1073,7 kN/m².
        var reversed = Punching.Edge(0.40, 0.40, 0.17, 0.17, 0.01, 0.01, 150, C30, msd1: -100);
        Assert.Equal(1073.7, reversed.TauSdC1, 0);
        // No sentido usual, os mesmos 100 kN·m descontam FSd·e*.
        Assert.True(Punching.Edge(0.40, 0.40, 0.17, 0.17, 0.01, 0.01, 150, C30, msd1: 100).TauSdC1 < 0.8 * reversed.TauSdC1);
        // Invertido tendendo a zero, nunca abaixo do contorno reduzido sem momento.
        Assert.True(Punching.Edge(0.40, 0.40, 0.17, 0.17, 0.01, 0.01, 150, C30, msd1: -1e-9).TauSdC1 >= Punching.Edge(0.40, 0.40, 0.17, 0.17, 0.01, 0.01, 150, C30).TauSdC1);
        // Canto: idem, com o contorno inteiro de duas bordas.
        Assert.True(Punching.Corner(0.40, 0.40, 0.17, 0.17, 0.01, 0.01, 80, C30, msd1: -40).TauSdC1 > Punching.Corner(0.40, 0.40, 0.17, 0.17, 0.01, 0.01, 80, C30, msd1: 40).TauSdC1);
    }

    [Fact]
    public void OutlineOfARectangleIsTheClosedFormula()
    {
        // O contorno integrado em volta do retângulo reproduz 19.5.2.2, com os dois momentos e armadura.
        IReadOnlyList<(double, double)> box = [(-0.20, -0.125), (0.20, -0.125), (0.20, 0.125), (-0.20, 0.125)];
        var closed = Punching.Interior(0.40, 0.25, 0.15, 0.14, 0.01, 0.008, 500, C30, 40, 25);
        var outline = Punching.InteriorOutline(box, 0.15, 0.14, 0.01, 0.008, 500, C30, -40, 25);
        Assert.Equal(closed.TauSdC, outline.TauSdC, 6);
        Assert.Equal(1, outline.TauSdC1 / closed.TauSdC1, 3);
        Assert.Equal(1, outline.AswRequired / closed.AswRequired, 2);
    }

    [Fact]
    public void LShapedColumnUsesTheCircumscribedPolygon()
    {
        // L de lâminas 20 × 60, d = 15 cm. Polígono circunscrito (NBR 6118:2023, 19.5.2.6): (0; 0), (60; 0), (60; 20), (20; 60), (0; 60) cm:
        // u0 = 0,60·2 + 0,20·2 + 0,40·√2 = 2,1657 m; a 2d, u = 2,1657 + 2π·0,30 = 4,0507 m.
        // Centroide da seção, com 0,12 + 0,08 = 0,20 m²: x = y = (0,12·0,10 + 0,08·0,40)/0,20 = 0,22 m.
        // Centroide de u0: x = (0,60·0,30 + 0,20·0,60 + 0,5657·0,40 + 0,20·0,10 + 0,60·0)/2,1657 = 0,2522 m, 3,22 cm adiante.
        const double g = 0.22;
        IReadOnlyList<(double, double)> section = [(-g, -g), (0.6 - g, -g), (0.6 - g, 0.2 - g), (0.2 - g, 0.2 - g), (0.2 - g, 0.6 - g), (-g, 0.6 - g)];
        const double e = 0.2522 - g;
        // Força no centroide do contorno C (momentos F·e): na face só fica a parcela da força.
        var r = Punching.InteriorOutline(section, 0.15, 0.15, 0.01, 0.01, 600, C30, 600 * e, 600 * e);
        Assert.Equal(600 / (2.1657 * 0.15), r.TauSdC, 0);
        // Pilar só com a força: os 3,2 cm viram momento e a tensão sobe; em C' o contorno é 4,0507 m.
        var plain = Punching.InteriorOutline(section, 0.15, 0.15, 0.01, 0.01, 600, C30, 0, 0);
        Assert.True(plain.TauSdC > r.TauSdC && plain.TauSdC1 > 600 / (4.0507 * 0.15));
        // Menor que o retângulo de 60 × 60 em volta: ele estava contra a segurança.
        Assert.True(plain.TauSdC1 > 1.05 * Punching.Interior(0.60, 0.60, 0.15, 0.15, 0.01, 0.01, 600, C30).TauSdC1);
        // Espelhar o pilar e os momentos juntos não muda nada.
        IReadOnlyList<(double, double)> mirrored = [.. section.Select(p => (-p.Item1, p.Item2))];
        Assert.Equal(Punching.InteriorOutline(section, 0.15, 0.15, 0.01, 0.01, 600, C30, 30, -20).TauSdC1,
            Punching.InteriorOutline(mirrored, 0.15, 0.15, 0.01, 0.01, 600, C30, -30, -20).TauSdC1, 9);
    }

    [Fact]
    public void LShapedCornerColumnWithTheHeelAtTheCorner()
    {
        // Mesmo L com a quina de fora no canto da laje. Reduzido como no retângulo de 60 × 60 (19.5.2.4): a = min(22,5; 30) = 22,5 cm, e só
        // conta o que passa de x = y = 0,375 m. A 2d ficam a diagonal, 0,5657, e de cada arco o que passa de sen t = 0,175/0,30, de 35,69°
        // a 45°: u* = 0,5657 + 2·0,30·9,31°·π/180 = 0,6632 m, menos que os 0,9212 m do retângulo.
        const double g = 0.22;
        IReadOnlyList<(double, double)> section = [(0, 0), (0.6, 0), (0.6, 0.2), (0.2, 0.2), (0.2, 0.6), (0, 0.6)];
        var usual = Punching.CornerOutline(section, (g, g), 0.15, 0.15, 0.01, 0.01, 150, C30, 0).TauSdC1;
        Assert.Equal(0.6632, 150 / (usual * 0.15), 3);
        Assert.Equal(usual, Punching.CornerOutline([.. section.Select(p => (p.Item2, p.Item1))], (g, g), 0.15, 0.15, 0.01, 0.01, 150, C30, 0).TauSdC1, 9);
    }

    [Fact]
    public void CornerColumnReducedPerimeter()
    {
        // Pilar 40 × 40 no canto, d = 15 cm: u* = 0,20 + 0,20 + π·0,15 = 0,8712 m.
        var r = Punching.Corner(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 150, C30);
        Assert.Equal(150 / ((0.40 + Math.PI * 0.15) * 0.15), r.TauSdC1, 0);
        Assert.Equal(150 / (0.80 * 0.15), r.TauSdC, 6);
    }

    [Fact]
    public void CapitalChecksTheContoursOf19525()
    {
        // dc = 35 cm, d = 15 cm: 2(dc − d) = 40 cm e 2·dc = 70 cm (19.5.2.5).
        Assert.Equal((false, true), Punching.CapitalContours(0.30, 0.35, 0.15));
        Assert.Equal((true, false), Punching.CapitalContours(0.60, 0.35, 0.15));
        Assert.Equal((true, true), Punching.CapitalContours(1.00, 0.35, 0.15));

        // Pilar 40 × 40, capitel reto de 1,0 m (da = dc = 35 cm), FSd = 1000 kN, sem momento.
        // C: 1000/(1,6·0,35) = 1785,7. C1' a 0,70 m: u = 1,6 + 2π·0,70 = 5,998, τ = 476,3.
        // C2' a 0,30 m do capitel 2,4 × 2,4: u = 9,6 + 2π·0,30 = 11,485, τ = 580,5.
        var r = Punching.InteriorWithCapital(0.40, 0.40, 1.00, 0.35, 0.35, 0.15, 0.01, 0.01, 1000, C30);
        Assert.Equal(1785.7, r.AtColumn.TauSdC, 1);
        Assert.Equal(476.3, r.AtC1!.TauSdC1, 1);
        Assert.Equal(580.5, r.AtC2!.TauSdC1, 1);
        Assert.True(r.CrushingOk);
        Assert.False(r.NeedsReinforcement);

        // Capitel curto (ℓc = 30 cm ≤ 40 cm): só C2'.
        var shortCap = Punching.InteriorWithCapital(0.40, 0.40, 0.30, 0.35, 0.35, 0.15, 0.01, 0.01, 1000, C30);
        Assert.Null(shortCap.AtC1);
        Assert.NotNull(shortCap.AtC2);
    }

    [Fact]
    public void OpeningRemovesTheSectorOfC1()
    {
        // Pilar 40 × 40, d = 15 cm: C' tem o lado reto em x = 0,50 m entre y = ±0,20. Abertura 0,5 ≤ x ≤ 0,7, |y| ≤ 0,1,
        // a 30 cm da face (< 8d = 1,2 m): as tangentes pelo centro passam pelos cantos (0,5; ±0,1) e cortam o lado reto em
        // y = ±0,1, então saem 0,20 m do contorno (19.5.2.6).
        var hole = new SlabOpening(0.50, -0.10, 0.70, 0.10);
        Assert.Equal(0.20, Punching.PerimeterLostToOpenings(0.40, 0.40, 0.15, hole), 9);
        Assert.Equal(0, Punching.PerimeterLostToOpenings(0.40, 0.40, 0.15, new SlabOpening(1.50, -0.1, 1.7, 0.1)));

        // Abertura no canto, simétrica na diagonal: perde o mesmo trecho dos dois lados da diagonal.
        var corner = Punching.PerimeterLostToOpenings(0.40, 0.40, 0.15, new SlabOpening(0.5, 0.5, 0.7, 0.7));
        Assert.True(corner > 0 && corner < Punching.Perimeter(0.40, 0.40, 0.30) / 4);

        // τSd em C' com u* = 3,485 − 0,2 = 3,285 m: 600/(3,285·0,15) = 1217,7 kN/m².
        var r = Punching.InteriorWithOpenings(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30, [hole]);
        Assert.Equal(1217.7, r.TauSdC1, 1);
        Assert.True(r.AswRequired > Punching.Interior(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 600, C30).AswRequired);
    }

    /// <summary>
    /// Pilar de borda 40 × 40, d = 15 cm, com a abertura do exemplo de cima à frente da face interna: o lado reto de C' perde os mesmos
    /// 0,20 m (19.5.2.6). u* = 2·0,20 + 0,40 + π·0,30 = 1,742 m; sem momento, τSd = FSd/((u* − 0,20)·d).
    /// </summary>
    [Fact]
    public void OpeningBesideAnEdgeOrCornerColumnShortensItsContour()
    {
        var hole = new SlabOpening(0.50, -0.10, 0.70, 0.10);
        var (plain, cut) = (Punching.Edge(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 300, C30), Punching.Edge(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 300, C30, openings: [hole]));
        var u = Punching.EdgeGeometry(0.40, 0.40, 0.15).UReduced;
        Assert.Equal(300 / 0.15 * (1 / (u - 0.20) - 1 / u), cut.TauSdC1 - plain.TauSdC1, 1);
        Assert.Equal(plain.TauSdC, cut.TauSdC, 9); // longe da face, o contorno C não muda

        var (corner, beside) = (Punching.Corner(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 200, C30), Punching.Corner(0.40, 0.40, 0.15, 0.15, 0.01, 0.01, 200, C30,
            openings: [new SlabOpening(0.20, -0.20, 0.60, 0.20)]));
        // Encostada na face: também o contorno C perde o lado inteiro do pilar (0,40 de 0,80 m).
        Assert.True(beside.TauSdC1 > corner.TauSdC1);
        Assert.Equal(200 / 0.15 * (1 / 0.40 - 1 / 0.80), beside.TauSdC - corner.TauSdC, 1);
    }

    [Fact]
    public void InclinedTendonsCrossingTheContourTakeOffTheirVerticalComponent()
    {
        // 19.5.5: dois cabos de 765 kN atravessando o contorno a 1:10, cada um duas vezes: 4·765·sen(atan 0,1) = 304,5 kN.
        var a = Math.Atan(0.1);
        Assert.Equal(4 * 765 * 0.1 / Math.Sqrt(1.01), Punching.TendonLift([(765, a), (765, -a), (765, a), (765, -a)]), 9);
        // 9.6.1.3: Pk,inf = Pm até 35 % de perdas, 0,95·Pm acima.
        Assert.Equal(765, Punching.CharacteristicInferior(765, 0.235));
        Assert.Equal(0.95 * 600, Punching.CharacteristicInferior(600, 0.40), 9);
    }
}
