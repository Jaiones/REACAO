using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// Ligações metálicas: NBR 8800:2024, Seção 6 (soldas, parafusos, atrito, efeito alavanca, pinos, elementos de
/// ligação, pressão de contato e bases de pilares) e NBR 14762:2010, Seção 10. Valores calculados à mão, à parte,
/// pelas expressões dos itens citados em cada teste.
/// </summary>
public class ConnectionsTests
{
    private static readonly SteelGrade Mr250 = new(250e3, 400e3);
    private static readonly SteelGrade A36 = new(250e3, 400e3);

    /// <summary>
    /// Filete (6.2.2.2 e Tabela 9): perna 8 mm, 200 mm, E70 (485 MPa): A_w = 0,7071·8·200 mm², F = 0,6·A_w·f_w/1,35 =
    /// 243,9 kN; θ = 90° multiplica por 1,5 (6.2.5.2-a). Arco submerso: 8 mm → 8; 12 mm → 0,7071·12 + 3 = 11,49.
    /// β (6.2.2.2-d): ℓ/d_w = 200 → 0,8; acima de 300 → 180·d_w. Tabelas 10 e 11 e 6.2.6.2.2.
    /// </summary>
    [Fact]
    public void Welds()
    {
        var f = Nbr8800Connections.FilletWeld(0.008, 0.2, 485e3);
        Assert.Equal(0.6 * 0.008 * Math.Sqrt(0.5) * 0.2 * 485e3 / 1.35, f.Resistance, 9);
        Assert.Equal(243.87, f.Resistance, 1);
        Assert.Equal(1.5 * f.Resistance, Nbr8800Connections.FilletWeld(0.008, 0.2, 485e3, Math.PI / 2).Resistance, 9);
        Assert.Equal(0.008, Nbr8800Connections.FilletThroat(0.008, true), 12);
        Assert.Equal(0.012 * Math.Sqrt(0.5) + 0.003, Nbr8800Connections.FilletThroat(0.012, true), 12);
        Assert.Equal(0.2, Nbr8800Connections.FilletEffectiveLength(0.2, 0.005), 12);
        Assert.Equal(0.8, Nbr8800Connections.FilletEffectiveLength(1.0, 0.005), 12);
        Assert.Equal(0.9, Nbr8800Connections.FilletEffectiveLength(2.0, 0.005), 12);
        Assert.Equal(0.005, Nbr8800Connections.MinFilletLeg(0.010), 12);
        Assert.Equal(0.008, Nbr8800Connections.MinFilletLeg(0.025), 12);
        Assert.Equal(0.008, Nbr8800Connections.MinPartialThroat(0.030), 12);
        Assert.Equal(0.005, Nbr8800Connections.MaxFilletLeg(0.005), 12);
        Assert.Equal(0.0085, Nbr8800Connections.MaxFilletLeg(0.010), 12);

        var full = Nbr8800Connections.GrooveWeld(true, GrooveStress.NormalTension, 0.2, 0.01, 0.01, Mr250, 485e3);
        Assert.Equal(0.2 * 0.01 * 250e3 / 1.1, full.Resistance, 9);
        Assert.Equal(0.6 * full.Resistance, Nbr8800Connections.GrooveWeld(true, GrooveStress.Shear, 0.2, 0.01, 0.01, Mr250, 485e3).Resistance, 9);
        var partial = Nbr8800Connections.GrooveWeld(false, GrooveStress.NormalTension, 0.2, 0.006, 0.01, Mr250, 485e3);
        Assert.Equal(0.6 * 0.2 * 0.006 * 485e3 / 1.25, partial.Resistance, 9);
        Assert.True(double.IsPositiveInfinity(Nbr8800Connections.GrooveWeld(false, GrooveStress.Parallel, 0.2, 0.006, 0.01, Mr250, 485e3).Resistance));
        Assert.Equal(160, Nbr8800Connections.FilletGroupConcentric(100, 50).Resistance, 9);
    }

    /// <summary>
    /// Centro instantâneo de rotação (6.2.5.2-b), filete vertical de 200 mm, perna 8 mm. Com excentricidade pequena o
    /// centro vai para longe e a força tende à do filete com θ ≈ 0 (243,9 kN, f(p) ≈ 1); com excentricidade grande,
    /// P·e tende ao momento resistente com o centro no centroide. No grupo em C, P·e fica abaixo do momento puro e
    /// P abaixo da soma dos filetes com θ favorável.
    /// </summary>
    [Fact]
    public void InstantaneousCenter()
    {
        var line = new[] { new Nbr8800Connections.WeldSegment(0, -0.1, 0, 0.1, 0.008) };
        var plain = Nbr8800Connections.FilletWeld(0.008, 0.2, 485e3).Resistance;
        var small = Nbr8800Connections.FilletGroupEccentric(line, 0.0005, 485e3);
        Assert.InRange(small.Resistance / plain, 0.99, 1.03);
        var pure = Nbr8800Connections.FilletGroupPureMoment(line, 485e3);
        var large = Nbr8800Connections.FilletGroupEccentric(line, 20, 485e3);
        Assert.InRange(large.Resistance * 20 / pure, 0.99, 1.01);
        var mid = Nbr8800Connections.FilletGroupEccentric(line, 0.1, 485e3);
        Assert.True(mid.Resistance < small.Resistance && mid.Resistance > large.Resistance);

        var c = new[]
        {
            new Nbr8800Connections.WeldSegment(0, -0.1, 0, 0.1, 0.006),
            new Nbr8800Connections.WeldSegment(0, 0.1, 0.1, 0.1, 0.006),
            new Nbr8800Connections.WeldSegment(0, -0.1, 0.1, -0.1, 0.006),
        };
        var pc = Nbr8800Connections.FilletGroupEccentric(c, 0.15, 485e3, force: 100);
        Assert.True(pc.Resistance * 0.15 < Nbr8800Connections.FilletGroupPureMoment(c, 485e3) * 1.6);
        Assert.True(pc.Resistance < 1.5 * Nbr8800Connections.FilletWeld(0.006, 0.4, 485e3).Resistance);
        Assert.NotNull(pc.Trail.Verdict);
    }

    /// <summary>
    /// Furos e distâncias (Tabelas 14, 16 e 17; 6.3.9 a 6.3.12): 20 mm padrão 22, 24 mm padrão 27, 22 mm muito alongado
    /// 24 × 55, 3/4" padrão 13/16", 36 mm alargado 44; borda de 20 mm 26, alargado 28, 27 mm pouco alongado 34 + 5,
    /// 20 mm muito alongado 26 + 15.
    /// </summary>
    [Fact]
    public void HolesAndDistances()
    {
        Assert.Equal(0.022, Nbr8800Connections.Hole(0.020, HoleKind.Standard).Width, 12);
        Assert.Equal(0.027, Nbr8800Connections.Hole(0.024, HoleKind.Standard).Width, 12);
        var slot = Nbr8800Connections.Hole(0.022, HoleKind.LongSlot);
        Assert.Equal((0.024, 0.055), (Math.Round(slot.Width, 6), Math.Round(slot.Length, 6)));
        Assert.Equal(13 / 16.0 * 0.0254, Nbr8800Connections.Hole(0.75 * 0.0254, HoleKind.Standard).Width, 12);
        Assert.Equal(0.044, Nbr8800Connections.Hole(0.036, HoleKind.Oversized).Width, 12);
        Assert.Throws<ArgumentException>(() => Nbr8800Connections.Hole(0.012, HoleKind.Standard));
        // Nominal em milímetros da bitola em polegadas: 25 mm é 1 pol (chumbador da base).
        Assert.Equal(1.125 * 0.0254, Nbr8800Connections.Hole(0.025, HoleKind.Standard).Width, 12);
        Assert.Equal(0.032, Nbr8800Connections.MinEdgeDistance(0.025), 12);
        Assert.Equal(0.026, Nbr8800Connections.MinEdgeDistance(0.020), 12);
        Assert.Equal(0.028, Nbr8800Connections.MinEdgeDistance(0.020, HoleKind.Oversized), 12);
        Assert.Equal(0.039, Nbr8800Connections.MinEdgeDistance(0.027, HoleKind.ShortSlot), 12);
        Assert.Equal(0.041, Nbr8800Connections.MinEdgeDistance(0.020, HoleKind.LongSlot), 12);
        Assert.Equal(0.026, Nbr8800Connections.MinEdgeDistance(0.020, HoleKind.LongSlot, slotPerpendicularToEdge: false), 12);
        Assert.Equal(0.054, Nbr8800Connections.MinSpacing(0.020), 12);
        Assert.Equal(0.240, Nbr8800Connections.MaxSpacing(0.010), 12);
        Assert.Equal(0.140, Nbr8800Connections.MaxSpacing(0.010, true), 12);
        Assert.Equal(0.150, Nbr8800Connections.MaxEdgeDistance(0.016), 12);
    }

    /// <summary>
    /// Parafuso A325 de 20 mm (6.3.3): tração 0,75·A_b·830/1,35 = 144,9 kN; corte 0,45 (rosca) 86,9 kN e 0,56 sem rosca;
    /// A307 fica sempre com 0,45. Pega de 130 mm (5·d_b = 100): 20 vezes 1,5 mm → 80 %; enchimento de 10 mm:
    /// 1 − 0,0154·3,7; ligação de 1,2 m: ÷ 1,20. Contato: ℓ_f = 25 mm, t = 10 mm, f_u = 400 → 1,2·ℓ_f·t·f_u/1,35 =
    /// 88,9 kN. Interação (6.3.3.4) e Tabela 12.
    /// </summary>
    [Fact]
    public void Bolts()
    {
        var ab = Math.PI * 0.02 * 0.02 / 4;
        var t = Nbr8800Connections.BoltTension(0.02, BoltMaterial.A325);
        Assert.Equal(0.75 * ab * 830e3 / 1.35, t.Resistance, 9);
        var v = Nbr8800Connections.BoltShear(0.02, BoltMaterial.A325);
        Assert.Equal(0.45 * ab * 830e3 / 1.35, v.Resistance, 9);
        Assert.Equal(0.56 * ab * 830e3 / 1.35, Nbr8800Connections.BoltShear(0.02, BoltMaterial.A325, false).Resistance, 9);
        Assert.Equal(2 * 0.45 * ab * 415e3 / 1.35, Nbr8800Connections.BoltShear(0.02, BoltMaterial.A307, false, 2).Resistance, 9);
        Assert.Equal(0.8 * v.Resistance, Nbr8800Connections.BoltShear(0.02, BoltMaterial.A325, gripLength: 0.13).Resistance, 9);
        Assert.Equal((1 - 0.0154 * 3.7) * v.Resistance, Nbr8800Connections.BoltShear(0.02, BoltMaterial.A325, fillerThickness: 0.010).Resistance, 9);
        Assert.Equal(v.Resistance / 1.2, Nbr8800Connections.BoltShear(0.02, BoltMaterial.A325, jointLength: 1.2).Resistance, 9);
        Assert.Throws<ArgumentException>(() => Nbr8800Connections.BoltShear(0.02, BoltMaterial.A325, fillerThickness: 0.020));

        var rod = BoltMaterial.Rod(new SteelGrade(250e3, 600e3));
        Assert.Equal(ab * 250e3 / 1.1, Nbr8800Connections.BoltTension(0.02, rod).Resistance, 9);
        Assert.Equal(0.75 * ab * 600e3 / 1.35, Nbr8800Connections.BoltTension(0.02, rod, anchorRod: true).Resistance, 9);

        var c = Nbr8800Connections.Bearing(0.025, 0.02, 0.01, Mr250, force: 80);
        Assert.Equal(1.2 * 0.025 * 0.01 * 400e3 / 1.35, c.Resistance, 9);
        Assert.True(c.Trail.Verdict!.Ok);
        Assert.Equal(3.0 * 0.02 * 0.01 * 400e3 / 1.35, Nbr8800Connections.Bearing(0.06, 0.02, 0.01, Mr250, false).Resistance, 9);
        Assert.Equal(1.0 * 0.025 * 0.01 * 400e3 / 1.35, Nbr8800Connections.Bearing(0.025, 0.02, 0.01, Mr250, longSlotPerpendicular: true).Resistance, 9);

        var i = Nbr8800Connections.BoltInteraction(60, t.Resistance, 40, v.Resistance);
        Assert.Equal(Math.Pow(60 / t.Resistance, 2) + Math.Pow(40 / v.Resistance, 2), i.Value, 12);
        Assert.Equal(830e3 * ab / 1.35 - 1.5 * 40, Nbr8800Connections.TensionLimitTable12(0.02, BoltMaterial.A325, 40, false), 9);
        Assert.Equal(830e3 * ab / 1.35 - 1.9 * 40, Nbr8800Connections.TensionLimitTable12(0.02, BoltMaterial.A325, 40), 9);
    }

    /// <summary>
    /// Atrito (6.3.4 e Tabelas 13 e 19): A325 de 20 mm, F_Tb = 142 kN; 7/8" A490, 217 kN. Classe A, um plano:
    /// último 1,13·0,30·142/1,20 = 40,1 kN; com tração 50 kN, vezes (1 − 50/(1,13·142)); serviço 0,80·0,30·142 = 34,1 kN.
    /// </summary>
    [Fact]
    public void SlipCritical()
    {
        Assert.Equal(142, Nbr8800Connections.Pretension(0.020));
        Assert.Equal(217, Nbr8800Connections.Pretension(0.875 * 0.0254, true));
        Assert.Throws<ArgumentException>(() => Nbr8800Connections.Pretension(0.018));
        Assert.Equal(1.13 * 0.30 * 142 / 1.2, Nbr8800Connections.SlipUltimate(0.02, false, Nbr8800Connections.FrictionClassA).Resistance, 9);
        Assert.Equal(1.13 * 0.30 * 142 / 1.2 * (1 - 50 / (1.13 * 142)), Nbr8800Connections.SlipUltimate(0.02, false, 0.30, tension: 50).Resistance, 9);
        Assert.Equal(1.13 * 0.5 * 0.85 * 142 * 2 / 1.4, Nbr8800Connections.SlipUltimate(0.02, false, 0.5, 2, longSlot: true, twoOrMoreFillers: true).Resistance, 9);
        Assert.Equal(0.80 * 0.30 * 142, Nbr8800Connections.SlipService(0.02, false, 0.30).Resistance, 9);
    }

    /// <summary>
    /// Efeito alavanca (6.3.5): b = a = 40 mm, d_b = 20, d_f = 22, p = 80 mm, F_t,Rd = 144,9, F_t0,Sd = 100 kN,
    /// f_u = 400 MPa: β = (50/30)·(1,449 − 1) ≥ 0, δ = 0,725, α = 1; t rígida = √(4·30·100·1,1/(80·400)) = 20,3 mm,
    /// flexível = 20,3/√1,725 = 15,5 mm.
    /// </summary>
    [Fact]
    public void Prying()
    {
        var ft = Nbr8800Connections.BoltTension(0.02, BoltMaterial.A325).Resistance;
        var p = Nbr8800Connections.Prying(0.04, 0.04, 0.02, 0.022, 0.08, 0.016, ft, 100, Mr250);
        Assert.Equal(0.05 / 0.03 * (ft / 100 - 1), p.Beta, 9);
        Assert.Equal(1, p.Alpha, 12);
        Assert.Equal(Math.Sqrt(4 * 0.03 * 100 * 1.1 / (0.08 * 400e3)), p.RigidThickness, 12);
        Assert.Equal(p.RigidThickness / Math.Sqrt(1 + 0.725), p.FlexibleThickness, 12);
        Assert.True(p.Trail.Verdict!.Ok);
        Assert.Throws<ArgumentException>(() => Nbr8800Connections.Prying(0.04, 0.04, 0.02, 0.022, 0.08, 0.016, ft, 200, Mr250));
    }

    /// <summary>
    /// Pino de 50 mm (6.4.2), f_y 250 MPa, chapa de 20 mm: M = 1,2·π·0,05³/32·250/1,1 = 3,35 kN·m;
    /// V = 0,60·0,75·A_g·250/1,1 = 200,8 kN; esmagamento 1,5·20·50·250/1,1 = 340,9 kN.
    /// Elementos (6.5): emenda parafusada A_e ≤ 0,85·A_g; rasgamento A_gv 12, A_nv 9, A_nt 3 cm²: 222,2 kN pelo
    /// escoamento. Contato (6.6): cilindro 100 × 200 mm, 1,2·(250 − 90)·200·100/20/1,35 = 142,2 kN; concreto
    /// C25 com A_2/A_1 = 4 dá o teto 1,7·f_ck/γ_c.
    /// </summary>
    [Fact]
    public void PinsElementsAndBearing()
    {
        var pin = Nbr8800Connections.Pin(0.05, Mr250, 0.02, Mr250);
        Assert.Equal(1.2 * Math.PI * Math.Pow(0.05, 3) / 32 * 250e3 / 1.1, pin.Moment, 9);
        Assert.Equal(0.6 * 0.75 * Math.PI * 0.05 * 0.05 / 4 * 250e3 / 1.1, pin.Shear, 9);
        Assert.Equal(1.5 * 0.02 * 0.05 * 250e3 / 1.1, pin.Bearing, 9);

        Assert.Equal(0.002 * 250e3 / 1.1, Nbr8800Connections.ElementTension(0.002, 0.0018, Mr250, true).Resistance, 9);
        Assert.Equal(0.0014 * 400e3 / 1.35, Nbr8800Connections.ElementTension(0.002, 0.0014, Mr250).Resistance, 9);
        Assert.Equal(0.002 * 250e3 / 1.1, Nbr8800Connections.ElementCompression(0.002, 0.2, 0.01, Mr250).Resistance, 9);
        var ne = Math.PI * Math.PI * 200e6 * 0.002 / 3600;
        Assert.Equal(Nbr8800Compression.Chi(Math.Sqrt(0.002 * 250e3 / ne)) * 0.002 * 250e3 / 1.1, Nbr8800Connections.ElementCompression(0.002, 0.6, 0.01, Mr250).Resistance, 9);
        Assert.Equal(Math.Min(0.6 * 250e3 * 0.002 / 1.1, 0.6 * 400e3 * 0.0015 / 1.35), Nbr8800Connections.ElementShear(0.002, 0.0015, Mr250).Resistance, 9);
        var bs = Nbr8800Connections.BlockShear(0.0012, 0.0009, 0.0003, Mr250);
        Assert.Equal(300 / 1.35, bs.Resistance, 9);
        Assert.Equal((180 + 60) / 1.35, Nbr8800Connections.BlockShear(0.0012, 0.0009, 0.0003, Mr250, false).Resistance, 9);

        Assert.Equal(1.8 * 0.001 * 250e3 / 1.35, Nbr8800Connections.MachinedBearing(0.001, 250e3).Resistance, 9);
        Assert.Equal(1.2 * 160e3 * 0.2 * 0.1 / 20 / 1.35, Nbr8800Connections.CylinderBearing(0.1, 0.2, 250e3).Resistance, 9);
        Assert.Equal(6.0 * 160e3 * 0.2 * Math.Sqrt(0.7 * 0.0254) / 20 / 1.35, Nbr8800Connections.CylinderBearing(0.7, 0.2, 250e3).Resistance, 9);
        Assert.Equal(1.7 * 25e3 / 1.4, Nbr8800Connections.ConcreteBearing(25e3, 1, 4).Resistance, 9);
        Assert.Equal(0.85 * 25e3 / 1.4 * Math.Sqrt(2), Nbr8800Connections.ConcreteBearing(25e3, 1, 2).Resistance, 9);

        Assert.Equal(ConnectionRigidity.Pinned, Nbr8800Connections.Classify(1000, 200e6, 1e-4, 6));
        Assert.Equal(ConnectionRigidity.Rigid, Nbr8800Connections.Classify(1e5, 200e6, 1e-4, 6));
        Assert.Equal(ConnectionRigidity.SemiRigid, Nbr8800Connections.Classify(1e5, 200e6, 1e-4, 6, 0.05));
        Assert.Equal(ConnectionRigidity.SemiRigid, Nbr8800Connections.Classify(1e4, 200e6, 1e-4, 6));
    }

    /// <summary>
    /// Base tipo 1 (6.7), perfil 250 × 200 × 8, quatro chumbadores de 19 mm (A36), a_1 = 40 e a_2 = 200 mm, placa de
    /// 25 mm (250 MPa), C25 com A_2 = A_1: ℓ_x = 410, ℓ_y = 280, a = 165 mm. Casos calculados à parte pelas expressões
    /// de 6.7.2.2: C1 (N = 800) t_min 21,36 mm, V_Rd 266,7 kN; C2 (e = 50 mm) 24,56 mm; C3 (N = 300, M = 90)
    /// ℓ_c = 103,1 mm, F_t = 69,02 kN, t_min 31,52 mm, d_b,min 19,89 mm; T1 (T = 200) 17,05 mm e 16,93 mm;
    /// T2 (e = 100) F_t = 80,30 kN, 21,61 mm; T3 (T = 100, M = 40) F_t = 82,43 kN, 21,93 mm, V_Rd 21,62 kN.
    /// </summary>
    [Fact]
    public void ColumnBases()
    {
        var b = new ColumnBase(0.25, 0.2, 0.008, 1, 4, 0.019, 0.04, 0.2, 0.165, 0.025, Mr250, A36, 25e3);
        Assert.Equal((0.41, 0.28), (Math.Round(b.Lx, 9), Math.Round(b.Ly, 9)));

        var c1 = Nbr8800ColumnBase.Check(b, 800, 0, 100);
        Assert.Equal("C1", c1.Case);
        Assert.Equal(0.021358684, c1.MinPlateThickness, 8);
        Assert.Equal(266.6667, c1.ShearResistance, 3);
        Assert.True(c1.Ok);

        var c2 = Nbr8800ColumnBase.Check(b, 800, 40);
        Assert.Equal("C2", c2.Case);
        Assert.Equal(0.024563235, c2.MinPlateThickness, 8);
        Assert.Equal(9216.59, c2.BearingStress, 1);
        // O contato no concreto (6.7.1.5-d) tem o próprio passo, senão o memorial mostra menos que o aproveitamento da base.
        var contact = Assert.Single(c2.Trail.All(), s => s.Id == "nbr8800.base.contato");
        Assert.Equal(c2.BearingStress / contact.Symbols[0].Value, contact.Verdict!.Utilization, 9);
        Assert.DoesNotContain(Nbr8800ColumnBase.Check(b, 300, 90).Trail.All(), s => s.Id == "nbr8800.base.contato"); // C3: σ_c = σ_c,Rd é hipótese

        var c3 = Nbr8800ColumnBase.Check(b, 300, 90);
        Assert.Equal("C3", c3.Case);
        Assert.Equal(69.01851, c3.AnchorTension, 4);
        Assert.Equal(0.031522154, c3.MinPlateThickness, 8);
        Assert.Equal(0.019885848, c3.MinAnchorDiameter, 8);
        // σ_c = σ_c,Rd é hipótese do caso, não aproveitamento: com pouca carga a base não aparece a 100%.
        Assert.True(Nbr8800ColumnBase.Check(b, 5, 2).Trail.Verdict!.Utilization < 0.95);
        Assert.Equal(146.0123, c3.ShearResistance, 3);
        Assert.False(c3.Ok);

        var t1 = Nbr8800ColumnBase.Check(b, -200, 0);
        Assert.Equal("T1", t1.Case);
        Assert.Equal(0.017050346, t1.MinPlateThickness, 8);
        Assert.Equal(0.016925688, t1.MinAnchorDiameter, 8);
        Assert.True(t1.Ok);
        Assert.False(Nbr8800ColumnBase.Check(b, -200, 0, 10).Ok);

        var t2 = Nbr8800ColumnBase.Check(b, -200, 20);
        Assert.Equal("T2", t2.Case);
        Assert.Equal(80.3030, t2.AnchorTension, 3);
        Assert.Equal(0.021607979, t2.MinPlateThickness, 8);

        var t3 = Nbr8800ColumnBase.Check(b, -100, 40);
        Assert.Equal("T3", t3.Case);
        Assert.Equal(82.4254, t3.AnchorTension, 3);
        Assert.Equal(0.021928455, t3.MinPlateThickness, 8);
        Assert.Equal(21.6169, t3.ShearResistance, 3);

        Assert.Throws<ArgumentException>(() => Nbr8800ColumnBase.Check(b with { Type = 2 }, 300, 90));

        var lug = Nbr8800ColumnBase.ShearLug(0.1, 0.15, 0.025, 25e3, Mr250, 150, 0.025);
        Assert.Equal(1.7 * 25e3 / 1.4 * 0.075 * 0.15, lug.Shear.Resistance, 9);
        Assert.Equal(Math.Sqrt(2 * 150 * 0.125 / (0.15 * 250e3 / 1.1)), lug.MinThickness, 12);
        Assert.Equal(0.5 * 1.7 * 25e3 / 1.4 * 0.15 * (0.01 - 0.000625), lug.WeldMoment, 9);

        var fv = Nbr8800Connections.BoltShear(0.019, BoltMaterial.Rod(A36)).Resistance;
        var w = Nbr8800ColumnBase.WeldedWashers(b, 0.0063, 0, fv);
        var alpha = 1.45 * (0.025 + 0.00315) / 0.019 * (400e3 * 1.1) / (250e3 * 1.35);
        Assert.Equal(4 * Math.Sqrt((1 + alpha * alpha) * fv * fv) / (1 + alpha * alpha), w.Resistance, 9);
    }

    /// <summary>
    /// NBR 14762, Seção 10. Penetração (10.2.2), L = 100, t = 3 mm: tração 68,2 kN, cisalhamento 40,9 kN (governa o
    /// metal-base). Filete plano (10.2.3), t = 2 mm: L/t = 25 → 0,75·t·L·f_u/2,00 = 15,0 kN; L/t = 20 → 15,5 kN;
    /// normal 25,8 kN; com t = 3 mm a solda (0,75·0,7·3·50·485/1,65) governa. Furos (Tabela 15), rasgamento (10.3.4),
    /// esmagamento com α_e = 1,896 (10.3.5), parafuso de 12 mm A307 (10.3.6 e 10.3.7), colapso por rasgamento (10.4).
    /// </summary>
    [Fact]
    public void ColdFormedWeldsAndBolts()
    {
        Assert.Equal(0.1 * 0.003 * 250e3 / 1.1, Nbr14762Connections.GrooveWeld(0.1, 0.003, Mr250, 415e3, false).Resistance, 9);
        Assert.Equal(0.1 * 0.003 * 0.6 * 250e3 / 1.1, Nbr14762Connections.GrooveWeld(0.1, 0.003, Mr250, 415e3, true).Resistance, 9);
        Assert.Equal(15.0, Nbr14762Connections.FilletWeld(0.05, 0.002, Mr250, 485e3, 0.002, true).Resistance, 9);
        Assert.Equal(0.8 * 0.002 * 0.04 * 400e3 / 1.65, Nbr14762Connections.FilletWeld(0.04, 0.002, Mr250, 485e3, 0.002, true).Resistance, 9);
        Assert.Equal(0.002 * 0.05 * 400e3 / 1.55, Nbr14762Connections.FilletWeld(0.05, 0.002, Mr250, 485e3, 0.002, false).Resistance, 9);
        Assert.Equal(0.75 * 0.7 * 0.003 * 0.05 * 485e3 / 1.65, Nbr14762Connections.FilletWeld(0.05, 0.003, Mr250, 485e3, 0.003, false).Resistance, 9);
        Assert.Throws<ArgumentException>(() => Nbr14762Connections.FilletWeld(0.05, 0.006, Mr250, 485e3, 0.006, false));
        Assert.Equal(0.83 * 0.002 * 0.05 * 400e3 / 1.65, Nbr14762Connections.FlareWeld(0.05, 0.002, 0.003, Mr250, 485e3, false).Resistance, 9);
        Assert.Equal(1.5 * 0.002 * 0.05 * 400e3 / 1.8, Nbr14762Connections.FlareWeld(0.05, 0.002, 0.004, Mr250, 485e3, true, 0.06).Resistance, 9);
        Assert.Equal(0.75 * 0.002 * 0.05 * 400e3 / 1.8, Nbr14762Connections.FlareWeld(0.05, 0.002, 0.004, Mr250, 485e3, true).Resistance, 9);
        Assert.Equal(0.37 * 0.015, Nbr14762Connections.FlareThroat(0.015, true), 12);
        Assert.Equal(0.3 * 0.006, Nbr14762Connections.FlareThroat(0.006, false), 12);

        Assert.Equal(0.0108, Nbr14762Connections.Hole(0.010, HoleKind.Standard).Width, 12);
        Assert.Equal(0.0175, Nbr14762Connections.Hole(0.016, HoleKind.Standard).Width, 12);
        Assert.Equal(0.04, Nbr14762Connections.Hole(0.016, HoleKind.LongSlot).Length, 12);
        Assert.Equal(1.37 * 0.002 * Math.Sqrt(200e6 / 250e3), Nbr14762Connections.MaxSpacing(0.002, Mr250), 12);
        Assert.Equal(0.002 * 0.03 * 400e3 / 1.45, Nbr14762Connections.TearOut(0.002, 0.03, Mr250).Resistance, 9);
        Assert.Equal(1.896 * 0.012 * 0.002 * 400e3 / 1.55, Nbr14762Connections.Bearing(0.012, 0.002, Mr250).Resistance, 9);
        var ab = Math.PI * 0.012 * 0.012 / 4;
        var ft = Nbr14762Connections.BoltTension(0.012, 415e3).Resistance;
        var fv = Nbr14762Connections.BoltShear(0.012, 415e3).Resistance;
        Assert.Equal(0.75 * ab * 415e3 / 1.35, ft, 9);
        Assert.Equal(0.4 * ab * 415e3 / 1.35, fv, 9);
        Assert.Equal(0.5 * ab * 415e3 / 1.35, Nbr14762Connections.BoltShear(0.012, 415e3, false).Resistance, 9);
        Assert.Equal(0.5 + 0.5, Nbr14762Connections.BoltInteraction(0.5 * ft, ft, 0.5 * fv, fv, false).Value, 12);
        Assert.Equal(0.5, Nbr14762Connections.BoltInteraction(0.5 * ft, ft, 0.5 * fv, fv).Value, 12);
        Assert.Equal(Math.Min(0.6 * 0.0006 * 250e3 + 0.0002 * 400e3, 0.6 * 0.0005 * 400e3 + 0.0002 * 400e3) / 1.65, Nbr14762Connections.BlockShear(0.0006, 0.0005, 0.0002, Mr250).Resistance, 9);
        Assert.Equal(50, Nbr14762Connections.MinimumForce(30, 100), 12);
    }

    /// <summary>
    /// Parafusos auto-atarraxantes (10.5), d = 5,5 mm, f_u = 400 MPa, γ = 2,00. Cisalhamento com t_1 = 1,0 e
    /// t_2 = 1,2 mm (t_2/t_1 = 1,2): inclinação 4,2·√(1,2³·5,5)·400 = 5,179 kN e esmagamento 2,7·1,0·5,5·400 = 5,94 kN;
    /// interpolação entre 5,179 (t_2/t_1 = 1) e 5,94 (2,5) → 5,281/2 = 2,640 kN. Tração: arrancamento
    /// 0,85·1,2·5,5·400/2 = 1,122 kN governa. Interação (10.5.4) com t_1 = 1,0, t_2 = 2,5 e d_w = 14 mm.
    /// </summary>
    [Fact]
    public void SelfTappingScrews()
    {
        var v = Nbr14762Connections.ScrewShear(0.0055, 0.001, 400e3, 0.0012, 400e3, 8);
        var tilt = 4.2 * Math.Sqrt(Math.Pow(0.0012, 3) * 0.0055) * 400e3;
        var thick = 2.7 * 0.001 * 0.0055 * 400e3;
        Assert.Equal((tilt + (thick - tilt) * 0.2 / 1.5) / 2, v.Resistance, 9);
        Assert.Equal(2.640, v.Resistance, 3);
        Assert.Equal(0.001 * 0.006 * 400e3 / 2, Nbr14762Connections.ScrewShear(0.0055, 0.001, 400e3, 0.0012, 400e3, 8, edgeDistance: 0.006).Resistance, 9);
        Assert.Equal(1.5, Nbr14762Connections.ScrewShear(0.0055, 0.001, 400e3, 0.003, 400e3, 3).Resistance, 9);
        Assert.Throws<ArgumentOutOfRangeException>(() => Nbr14762Connections.ScrewShear(0.008, 0.001, 400e3, 0.001, 400e3, 8));

        Assert.Equal(0.0127, Nbr14762Connections.PullOverDiameter(ScrewHead.WithoutWasher, 0.014), 12);
        Assert.Equal(0.016, Nbr14762Connections.PullOverDiameter(ScrewHead.DomedWasher, 0.014, 0.003, 0.001, 0.02), 12);
        var t = Nbr14762Connections.ScrewTension(0.0055, 0.0012, 400e3, 0.001, 400e3, 0.0127, 6, 0.014);
        Assert.Equal(0.85 * 0.0012 * 0.0055 * 400e3 / 2, t.Resistance, 9);
        Assert.Throws<ArgumentException>(() => Nbr14762Connections.ScrewTension(0.0055, 0.0012, 400e3, 0.001, 400e3, 0.0127, 6, 0.007));

        var i = Nbr14762Connections.ScrewInteraction(1, 0.5, 0.0055, 0.001, 400e3, 0.0025, 0.014);
        Assert.Equal(1 / (2.7 * 0.001 * 0.0055 * 400e3 / 1.55) + 0.71 * 0.5 / (1.5 * 0.001 * 0.014 * 400e3 / 1.55), i.Value, 12);
        Assert.True(i.Verdict!.Ok);
        Assert.Throws<ArgumentException>(() => Nbr14762Connections.ScrewInteraction(1, 0.5, 0.0055, 0.002, 400e3, 0.006, 0.014));
    }

    /// <summary>
    /// SCI P460 (Joints in Steel Construction: Column Bases, 2026), exemplo resolvido 1 (p. 53–54): pilar 305 × 305 × 137
    /// UC (d = 320,5, b_f = 309,2, t_w = 13,8 mm), placa 600 × 600 mm, concreto C30, força axial equivalente 5081 kN.
    /// Pelo Eurocódigo a placa precisa de 49,9 mm (f_y = 335 MPa acima de 40 mm, área efetiva com c = 128 mm). A NBR 8800
    /// 6.7.2.2 (caso C1) pede mais (52,9 mm com AR350): o Reação não fica do lado contra a segurança. Comparação em
    /// docs/benchmarks.md ("Bases de pilar: SCI P460").
    /// </summary>
    [Fact]
    public void Base_do_exemplo_1_do_SCI_P460_pede_placa_mais_grossa_que_o_eurocodigo()
    {
        const double d = 0.3205, a1 = (0.6 - d) / 4;
        var b = new ColumnBase(d, 0.3092, 0.0138, 1, 4, 0.030, a1, 0.6 - 2 * a1, d / 2 + a1, 0.050,
            new SteelGrade(350e3, 450e3), A36, 30e3);
        Assert.Equal((0.6, 0.6), (Math.Round(b.Lx, 9), Math.Round(b.Ly, 9)));

        var r = Nbr8800ColumnBase.Check(b, 5081, 0, 321);

        Assert.Equal("C1", r.Case);
        Assert.InRange(r.MinPlateThickness, 0.0499, 0.0499 * 1.10);
    }
}
