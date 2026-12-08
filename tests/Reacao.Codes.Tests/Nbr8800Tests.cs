using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// NBR 8800:2024, limites de esbeltez (5.2.8.1 e 5.3.7.1) e contenções laterais nodais (4.12), da issue #100.
/// Limites conferidos em Pfeil, W.; Pfeil, M. Estruturas de aço: dimensionamento prático, 8. ed., LTC, 2009,
/// Tabela 2.1 (p. 51) e item 5.4.3 (p. 127); cantoneira da Tabela A6.5 do mesmo livro. Contenções pelas expressões
/// da norma, com valores calculados à mão.
/// </summary>
public class Nbr8800Tests
{
    private static readonly Material Steel = new("MR250", 200e6, 77) { Kind = MaterialKind.Steel };

    /// <summary>Cantoneira L 50,8 × 4,8 (Pfeil, Tabela A6.5): A = 4,58 cm², I = 11,23 cm⁴, i mín = 0,99 cm.</summary>
    private static readonly Section Angle = new("L 50,80 x 4,76", 4.58e-4, 11.23e-8, 11.23e-8, 3.5e-10);

    /// <summary>Barra redonda Ø 16 mm: A = π·d²/4, I = π·d⁴/64, r = d/4 = 4 mm.</summary>
    private static readonly Section Rod = new("Ø 16", Math.PI * 0.016 * 0.016 / 4, Math.PI * Math.Pow(0.016, 4) / 64,
        Math.PI * Math.Pow(0.016, 4) / 64, Math.PI * Math.Pow(0.016, 4) / 32);

    private static Member Bar(Section section, double length, MemberDesign design, AxialLimit axial = AxialLimit.None)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, length, 0, 0);
        return new Member(1, a, b, section, Steel) { Design = design, AxialLimit = axial };
    }

    /// <summary>
    /// Caso do galpão (issue #100): diagonal L 50,8 × 4,76 de 8,5 m. Como contraventamento comprimido,
    /// L/r = 850/0,99 = 858,6, muito acima de 200; como tirante, L/r = 858,6, acima de 300.
    /// </summary>
    [Fact]
    public void GalpaoDiagonalFailsBothLimits()
    {
        var brace = Nbr8800.Slenderness(Bar(Angle, 8.5, new MemberDesign { Role = MemberRole.Brace }), minRadius: 0.0099)!;
        Assert.True(brace.Compression);
        Assert.Equal(858.6, brace.Ratio, 1);
        Assert.Equal(200, brace.Limit);
        Assert.False(brace.Ok);
        Assert.Equal("ABNT NBR 8800:2024, 5.3.7.1", brace.Reference.ToString());

        var tie = Nbr8800.Slenderness(Bar(Angle, 8.5, new MemberDesign { Role = MemberRole.Tie }), minRadius: 0.0099)!;
        Assert.False(tie.Compression);
        Assert.Equal(300, tie.Limit);
        Assert.False(tie.Ok);
        Assert.Equal("5.2.8.1", tie.Reference.Item);

        // Sem o raio mínimo principal, cai no menor raio dos eixos locais (√(I/A) = 1,57 cm): 543, ainda acima.
        Assert.Equal(850 / 1.566, Nbr8800.Slenderness(Bar(Angle, 8.5, new MemberDesign { Role = MemberRole.Tie }))!.Ratio, 0);
    }

    /// <summary>
    /// Barra redonda Ø 16 de 8,5 m: L/r = 8,5/0,004 = 2125. Sem pré-tensão não atende a 300; montada com pré-tensão,
    /// fica dispensada (5.2.8.1). Contraventamento só de tração segue o limite de tração.
    /// </summary>
    [Fact]
    public void PretensionedRodIsExempt()
    {
        var loose = Nbr8800.Slenderness(Bar(Rod, 8.5, new MemberDesign { Role = MemberRole.Tie }))!;
        Assert.Equal(2125, loose.Ratio, 6);
        Assert.False(loose.Ok);

        var tensioned = Nbr8800.Slenderness(Bar(Rod, 8.5, new MemberDesign { Role = MemberRole.Brace, Pretensioned = true }, AxialLimit.TensionOnly))!;
        Assert.False(tensioned.Compression);
        Assert.True(tensioned.Exempt);
        Assert.True(tensioned.Ok);
    }

    /// <summary>
    /// Pilar W com K informado: L/r (comprimento destravado = K·L) usa o maior entre os dois eixos. Iy = 7,8e-5, Iz = 5,5e-6, A = 5e-3 m²:
    /// ry = 0,1249 m, rz = 0,03317 m; L = 6 m, Ky = 1, Kz = 0,5 → max(48,0; 90,4) = 90,4 ≤ 200.
    /// </summary>
    [Fact]
    public void ColumnUsesTheLargerRatioAndOptOuts()
    {
        var w = new Section("W", 5e-3, 7.8e-5, 5.5e-6, 1e-7);
        var design = new MemberDesign { Role = MemberRole.Column, BucklingZ = BucklingAxis.WithFactor(0.5) };
        var check = Nbr8800.Slenderness(Bar(w, 6, design))!;
        Assert.Equal(3.0 / Math.Sqrt(5.5e-6 / 5e-3), check.Ratio, 9);
        Assert.True(check.Ok);

        Assert.Null(Nbr8800.Slenderness(Bar(w, 6, design with { SkipBuckling = true })));
        Assert.Null(Nbr8800.Slenderness(Bar(w, 6, design with { ExcludeFromDesign = true })));
        Assert.Null(Nbr8800.Slenderness(Bar(w, 6, new MemberDesign { Role = MemberRole.Beam })));
        Assert.True(Nbr8800.Slenderness(Bar(w, 6, new MemberDesign { Role = MemberRole.Beam }), compressed: true)!.Compression);
    }

    /// <summary>
    /// Pilar com NSd = 500 kN e Lbc = 3 m, contenção nodal (4.12.2.2): F = 0,01·500 = 5 kN; com duas contenções,
    /// S = 2·(4 − 2/2)·1,35·500/3 = 1350 kN/m; com uma só, 2·(4 − 2)·1,35·500/3 = 900 kN/m.
    /// </summary>
    [Fact]
    public void ColumnBracingDemand()
    {
        var nodal = Nbr8800.ColumnBracing(500, 3, 2);
        Assert.Equal(5.0, nodal.Force, 12);
        Assert.Equal(1350.0, nodal.Stiffness, 9);
        Assert.Equal("4.12.2.2", nodal.Reference.Item);
        Assert.Equal(900.0, Nbr8800.ColumnBracing(500, 3, 1).Stiffness, 9);
        Assert.Throws<ArgumentOutOfRangeException>(() => Nbr8800.ColumnBracing(500, 0));
    }

    /// <summary>
    /// Viga com MSd = 200 kN·m, ho = 0,40 m, Lbb = 2 m (4.12.3.3): F = 0,02·200/0,4 = 10 kN e
    /// S = 10·1,35·200/(2·0,4) = 3375 kN/m; com Cd = 2, o dobro.
    /// </summary>
    [Fact]
    public void BeamBracingDemand()
    {
        var nodal = Nbr8800.BeamBracing(200, 0.4, 2);
        Assert.Equal(10.0, nodal.Force, 12);
        Assert.Equal(3375.0, nodal.Stiffness, 9);
        Assert.Equal("4.12.3.3", nodal.Reference.Item);
        Assert.Equal(20.0, Nbr8800.BeamBracing(200, 0.4, 2, cd: 2).Force, 12);
    }

    /// <summary>
    /// Diagonal Ø 16 de 8,5 m a 45° da direção travada, NRd = 40 kN: força 40·cos 45° = 28,3 kN e rigidez
    /// E·A·cos²45°/L = 200e6·2,011e-4·0,5/8,5 = 2365 kN/m (4.12.1.1). Atende ao pilar de 500 kN com duas contenções
    /// (5 kN e 1350 kN/m), não ao de 2000 kN (20 kN e 5400 kN/m).
    /// </summary>
    [Fact]
    public void DiagonalAsBracing()
    {
        var ok = Nbr8800.Diagonal(Nbr8800.ColumnBracing(500, 3, 2), 40, 200e6, Rod.Area, 8.5, Math.PI / 4);
        Assert.Equal(40 * Math.Sqrt(0.5), ok.Force, 9);
        Assert.Equal(200e6 * Rod.Area * 0.5 / 8.5, ok.Stiffness, 6);
        Assert.True(ok.Ok);

        var weak = Nbr8800.Diagonal(Nbr8800.ColumnBracing(2000, 3, 2), 40, 200e6, Rod.Area, 8.5, Math.PI / 4);
        Assert.False(weak.Ok);
    }
}
