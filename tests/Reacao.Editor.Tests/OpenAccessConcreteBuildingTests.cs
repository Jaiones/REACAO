using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Stability;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Prédio residencial de concreto de acesso aberto refeito no Reação: R. F. Paiva, trabalho de conclusão de curso em
/// Engenharia Civil, UFRJ Macaé, 2023 (pantheon.ufrj.br, 11422/20060). Nove níveis, 25,25 m, C25 e CA-50, NBR 6118:2014,
/// contraventado por pórticos. Diferenças aceitas e a causa de cada uma: seção "Projetos completos de acesso aberto" de
/// docs/validacao.md.
/// </summary>
public sealed class OpenAccessConcreteBuildingTests
{
    private const double Ecs = 24150e3;
    private const double Eci = 28000e3;

    private static readonly double[] Levels = [2.85, 5.65, 8.45, 11.25, 14.05, 16.85, 19.65, 22.45, 25.25];
    private static readonly double[] WindX = [24.31, 28.85, 31.91, 34.27, 36.23, 37.91, 39.40, 40.73, 46.70]; // tabela 9
    private static readonly double[] WindY = [13.17, 15.63, 17.28, 18.56, 19.62, 20.53, 21.34, 22.06, 49.12]; // tabela 10
    private static readonly double[] TopUnit = [0, 0, 0, 0, 0, 0, 0, 0, 1];
    private static readonly ConcreteDesignParameters C25 = new(25);

    // Pórticos de contraventamento em fila, ligados por bielas (figuras 24 e 26). As vigas não encurtam: é assim que os
    // números da monografia fecham (o piso como diafragma rígido).
    private static AnalysisResult Frames(bool x, double beamFactor, double columnFactor, double e, IEnumerable<double> forces, double footing = 0)
    {
        var m = StructuralModel.Plane();
        var c = new Material("C25", e, 0, e / 2.4);
        static Section Plane(string name, double area, double b, double h, double k) => Section.Plane(name, area, k * b * h * h * h / 12);
        var beam = Plane("V 20x60", 1e4, 0.2, 0.6, beamFactor);
        var strong = Plane("P 20x50", 0.1, 0.2, 0.5, columnFactor);
        var weak = Plane("P 50x20", 0.1, 0.5, 0.2, columnFactor);
        double[][] frames = x ? [[4.325, 3.655], [4.715, 3.265], [4.715, 3.265], [4.325, 3.655]]
            : [[2.9, 4.16, 2.78, 4.16, 2.9], [2.9, 4.16, 2.78, 4.16, 2.9]];
        var wind = m.AddLoadCase(new LoadCase("Vento"));
        var (node, member, start) = (0, 0, 0.0);
        Node[]? last = null;
        foreach (var spans in frames)
        {
            Node[]? left = null;
            var at = start;
            for (var i = 0; i <= spans.Length; i++)
            {
                Node[] column = [m.AddPlaneNode(++node, at, -footing), .. Levels.Select(z => m.AddPlaneNode(++node, at, z))];
                m.AddSupport(Support.Fixed(column[0]));
                for (var k = 0; k < 9; k++)
                {
                    m.AddMember(new Member(++member, column[k], column[k + 1], x || i is 1 or 4 ? strong : weak, c));
                    if (left is not null)
                        m.AddMember(new Member(100 * node + k, left[k + 1], column[k + 1], beam, c));
                    else if (last is not null)
                        m.AddMember(new Member(100 * node + k, last[k + 1], column[k + 1], beam, c, MemberBehavior.Truss));
                }

                left = column;
                if (i < spans.Length) at += spans[i];
            }

            last = left;
            start = at + 1;
        }

        foreach (var (f, k) in forces.Select((f, k) => (f, k)))
            wind.Add(new NodalLoad(m.GetNode(k + 2), Fx: f));
        return LinearStaticAnalysis.Run(m, wind);
    }

    private static double[] Drift(AnalysisResult r) => [.. Enumerable.Range(2, 9).Select(n => r.Displacement(n).Ux)];

    private static double GammaZ(bool x, double e, bool windLeads)
    {
        // Cargas verticais das tabelas 13 a 16: cobertura e pavimento tipo, com o vento ou a sobrecarga como principal.
        var (factor, roof, floor) = windLeads ? (1.4, 1820.5, 2465.7) : (0.84, 1877.4, 2793.6);
        double[] wind = [.. (x ? WindX : WindY).Select(w => factor * w)];
        var u = Drift(Frames(x, 0.4, 0.8, e, wind));
        return GlobalStability.GammaZ([.. Levels.Select((z, k) => new StoreyData(z, k == 8 ? roof : floor, wind[k], u[k]))]).GammaZ;
    }

    [Fact]
    public void Deslocamentos_dos_porticos_de_contraventamento()
    {
        // 1 kN no topo com a inércia bruta (item 3.5.1): 0,000079 e 0,0001166 m.
        Assert.Equal(1, Drift(Frames(true, 1, 1, Ecs, TopUnit))[8] / 0.000079, 0.005);
        Assert.Equal(1, Drift(Frames(false, 1, 1, Ecs, TopUnit))[8] / 0.0001166, 0.005);

        // Vento frequente, 0,5 nas vigas (tabelas 17 e 18), publicado em cm com duas casas.
        double[] x = [0.06, 0.16, 0.25, 0.34, 0.41, 0.48, 0.53, 0.57, 0.60];
        double[] y = [0.07, 0.15, 0.23, 0.30, 0.37, 0.43, 0.48, 0.52, 0.55];
        var gotX = Drift(Frames(true, 0.5, 1, Ecs, WindX.Select(w => 0.3 * w)));
        var gotY = Drift(Frames(false, 0.5, 1, Ecs, WindY.Select(w => 0.3 * w)));
        for (var k = 0; k < 9; k++)
        {
            Assert.Equal(x[k], 100 * gotX[k], 0.006);
            Assert.Equal(y[k], 100 * gotY[k], 0.006);
        }
    }

    [Theory]
    [InlineData(true, true, 1.06)]
    [InlineData(true, false, 1.07)]
    [InlineData(false, true, 1.09)]
    [InlineData(false, false, 1.10)]
    public void GamaZ_publicado(bool x, bool windLeads, double published) =>
        // Edição de 2014: os fatores 0,4 e 0,8 de 15.7.3 valem sobre o módulo inicial, Eci.
        Assert.Equal(published, GammaZ(x, Eci, windLeads), 0.005);

    [Fact]
    public void GamaZ_pela_edicao_de_2023_passa_de_1_10_na_direcao_y()
    {
        // Em 2023 o módulo passou a ser o secante, que pode crescer 10 % na estabilidade global (15.5.1). Mesmo com os
        // 10 % a direção y deixa de ser de nós fixos; o Reação usa Ecs sem eles, a favor da segurança.
        Assert.Equal(1.103, GammaZ(false, 1.1 * Ecs, windLeads: false), 0.001);
        Assert.Equal(1.114, GammaZ(false, Ecs, windLeads: false), 0.001);
        Assert.Equal(1.081, GammaZ(true, Ecs, windLeads: false), 0.001);
    }

    [Fact]
    public void Esforcos_do_vento_no_primeiro_pavimento()
    {
        // Figuras 48 a 50: inércia bruta e fundação 0,50 m abaixo do térreo (as cortantes publicadas só fecham assim).
        var r = Frames(true, 1, 1, Ecs, WindX, footing: 0.5);
        var column = r.InternalForcesAt(10, 0);
        Assert.Equal(1, column.My / -57.04, 0.005);
        Assert.Equal(1, r.InternalForcesAt(10, 3.35).My / 46.87, 0.005);
        Assert.Equal(1, column.Vz / 31.02, 0.005);
        Assert.Equal(17.89, column.N, 0.05);
        // V1 no apoio P2: 50,10 kN·m e 30,38 kN.
        var beam = r.InternalForcesAt(3000, 0);
        Assert.Equal(1, beam.My / 50.10, 0.005);
        Assert.Equal(1, beam.Vz / -30.38, 0.005);
    }

    // V1 com os meios pilares de cima e de baixo (figuras 43 a 47). x é o lado do pilar no plano do pórtico.
    private static AnalysisResult BeamV1(double load, double columnWidth, double columnDepth, double e = Ecs)
    {
        var m = StructuralModel.Plane();
        var c = new Material("C25", e, 0, e / 2.4);
        var column = Section.Plane("P", 1e4, columnWidth * Math.Pow(columnDepth, 3) / 12);
        double[] at = [0, 4.325, 7.98];
        var n = at.Select((x, i) => m.AddPlaneNode(i + 1, x, 0)).ToArray();
        for (var i = 0; i < 3; i++)
        {
            var (bottom, top) = (m.AddPlaneNode(11 + i, at[i], -1.4), m.AddPlaneNode(21 + i, at[i], 1.4));
            m.AddSupport(Support.Pinned(bottom));
            m.AddSupport(new Support(top, [true, true, false, true, false, true]));
            m.AddMember(new Member(11 + i, bottom, n[i], column, c));
            m.AddMember(new Member(21 + i, n[i], top, column, c));
        }

        var beam = Section.Plane("V1", 0.12, 0.2 * 0.216 / 12);
        var lc = m.AddLoadCase(new LoadCase("g"));
        foreach (var i in new[] { 1, 2 })
        {
            m.AddMember(new Member(i, n[i - 1], n[i], beam, c));
            lc.Add(new MemberUniformLoad(m.GetMember(i), LoadDirection.GlobalZ, -load));
        }

        return LinearStaticAnalysis.Run(m, lc);
    }

    private static double[] Fractions(double length) => [.. Enumerable.Range(0, 101).Select(i => length * i / 100)];

    [Theory]
    // Carga e, das figuras 44 a 47: M na ponta, no vão e dos dois lados do apoio; V no apoio; reação.
    [InlineData(20.43, 10.37, 24.34, 38.57, 36.27, 50.70, 45.83, 96.53)]
    [InlineData(2.98, 1.51, 3.55, 5.63, 5.29, 7.40, 6.69, 14.08)]
    public void Viga_V1_com_os_pilares_da_monografia(double load, double end, double span, double left, double right, double vLeft, double vRight, double reaction)
    {
        // A monografia pôs nos pilares a inércia fraca (20 cm no plano); a planta e o cálculo do vento têm 50 cm.
        var r = BeamV1(load, 0.5, 0.2);
        Assert.Equal(-end, r.InternalForcesAt(1, 0).My, 0.01);
        Assert.Equal(-left, r.InternalForcesAt(1, 4.325).My, 0.01);
        Assert.Equal(-right, r.InternalForcesAt(2, 0).My, 0.01);
        Assert.Equal(-vLeft, r.InternalForcesAt(1, 4.325).Vz, 0.01);
        Assert.Equal(vRight, r.InternalForcesAt(2, 0).Vz, 0.01);
        Assert.Equal(span, Fractions(4.325).Max(x => r.InternalForcesAt(1, x).My), 0.01);
        Assert.Equal(reaction, r.Reaction(12).Fz, 0.01);
    }

    [Fact]
    public void Viga_V1_com_a_inercia_certa_dos_pilares()
    {
        // Com 50 cm no plano o momento da ponta mais que dobra (24,0 contra 10,4 kN·m), contra a segurança, e o do vão cai.
        var r = BeamV1(20.43, 0.2, 0.5);
        Assert.Equal(-23.97, r.InternalForcesAt(1, 0).My, 0.02);
        Assert.Equal(18.82, Fractions(4.325).Max(x => r.InternalForcesAt(1, x).My), 0.02);
    }

    [Fact]
    public void Flecha_da_V1()
    {
        // Figura 43: 0,4222 e 0,1581 mm. Fecham com E = 25 000 MPa, e não com os 24 150 que a monografia declara: nesta
        // conta o módulo não foi trocado. Com E_cs a flecha é 3,5 % maior (0,437 mm).
        var published = BeamV1(21.32, 0.5, 0.2, e: 25000e3);
        Assert.Equal(0.4222e-3, -published.DeflectionsAlong(1, Fractions(4.325)).Min(p => p.Uz), 0.0002e-3);
        Assert.Equal(0.1581e-3, -published.DeflectionsAlong(2, Fractions(3.655)).Min(p => p.Uz), 0.0002e-3);
        Assert.Equal(0.437e-3, -BeamV1(21.32, 0.5, 0.2).DeflectionsAlong(1, Fractions(4.325)).Min(p => p.Uz), 0.0005e-3);
    }

    [Fact]
    public void Armaduras_da_V1()
    {
        var bottom = RectangularBeamFlexure.Design(0.2, 0.6, 0.55, 0.04, 43.74, C25);
        var top = RectangularBeamFlexure.Design(0.2, 0.6, 0.55, 0.04, 124.62, C25);
        Assert.Equal(1.87e-4, bottom.As, 0.01e-4);
        Assert.Equal(1.80e-4, bottom.AsMin, 0.01e-4);
        Assert.Equal(5.62e-4, top.As, 0.01e-4);
        Assert.Equal(0.1007, top.X, 1e-4);
        var shear = BeamShear.ModelI(0.2, 0.55, 111.38, C25);
        Assert.Equal(477.32, shear.VRd2, 0.02);
        Assert.Equal(84.64, shear.Vc, 0.02);
        Assert.Equal(0.021e-2, shear.AswPerSMin, 0.001e-2);
        Assert.Equal(shear.AswPerSMin, shear.AswPerS, 1e-9); // o calculado, 0,012 cm²/cm, fica abaixo do mínimo
    }

    [Fact]
    public void Laje_nervurada_L2()
    {
        // Placa de 7,06 x 8,28 m apoiada nas bordas, com a espessura equivalente da monografia (17,3 cm): a tabela de
        // Araújo dá 19,18 e 14,95 kN·m/m e 0,705 cm.
        var m = new StructuralModel();
        var c = new Material("C25", Ecs, 0, Ecs / 2.4);
        var mesh = PanelMesher.Quadrilateral(m, new(0, 0, 0), new(7.06, 0, 0), new(7.06, 8.28, 0), new(0, 8.28, 0), 16, 16, new PanelProperties(0.173, c));
        foreach (var n in Enumerable.Range(0, 4).SelectMany(mesh.Edge).DistinctBy(n => n.Id))
            m.AddSupport(new Support(n, [n.X == 0 && n.Y == 0, n.Y == 0, true, false, false, true]));
        var total = m.AddLoadCase(new LoadCase("g + q"));
        foreach (var s in mesh.Shells)
            total.Add(new ShellPressure(s, -6.68, ShellLoadDirection.GlobalZ));
        var r = LinearStaticAnalysis.Run(m, total);
        var center = mesh.Grid[8, 8]!;
        var forces = r.ShellAverageAtNode(center.Id);
        Assert.Equal(1, forces.Mx / 19.18, 0.01);
        Assert.Equal(1, forces.My / 14.95, 0.01);
        Assert.Equal(1, -r.Displacement(center.Id).Uz * 5.63 / 6.68 / 0.00705, 0.01);

        // Nervura em T (61/9,6 x 26 cm).
        Assert.Equal(1.67e-4, TeeBeamFlexure.Design(0.61, 0.05, 0.096, 0.26, 0.23, 0.03, 16.38, C25).AsRequired, 0.01e-4);
        Assert.Equal(1.29e-4, TeeBeamFlexure.Design(0.61, 0.05, 0.096, 0.26, 0.23, 0.03, 12.77, C25).AsRequired, 0.01e-4);
        Assert.Equal(1, SlabShear.VRd1(0.096, 0.23, 2.01e-4, C25) / 15.37, 0.015); // τRd arredondado para 0,32 MPa lá

        // Inércia equivalente de Branson para a flecha: 9934 cm⁴ nos dois. Inércia bruta 28556 contra 28856 cm⁴ (1 %).
        var rib = BeamDeflection.TeeStiffness(0.61, 0.05, 0.096, 0.26, 0.23, 2.01e-4, 11.70 * 5.63 / 6.68, C25, Ecs, true);
        Assert.Equal(1, rib.Ic / 28856e-8, 0.012);
        Assert.Equal(1, rib.EI / Ecs / 9934e-8, 0.005);
    }

    [Fact]
    public void Laje_em_balanco_L3()
    {
        // Mesma conta com o momento da monografia.
        var published = RectangularBeamFlexure.Design(1, 0.10, 0.07, 0.03, 19.82, C25);
        Assert.Equal(7.74e-4, published.As, 0.01e-4);
        Assert.Equal(0.0277, published.X, 1e-4);
        Assert.Equal(1, SlabShear.VRd1(1, 0.07, 8e-4, C25) / 57.14, 0.005);

        // Ela aplicou 2,00 kN·m/m na borda (o guarda-corpo pede 1,1) e esqueceu o γn = 1,45 de balanço com 10 cm (13.2.4.1).
        // Com os dois acertos a seção de 10 cm não basta com armadura simples.
        var moment = 6.0 * 1.46 * 1.46 / 2 + 3.95 * 1.46;
        Assert.Equal(14.16, moment + 2.0, 0.01);
        var gammaN = SlabGeometry.CantileverGammaN(0.10);
        Assert.Equal(1.45, gammaN, 1e-9);
        Assert.True(RectangularBeamFlexure.Design(1, 0.10, 0.07, 0.03, 1.4 * gammaN * (moment + 1.1), C25).DoubleReinforced);
    }

    [Fact]
    public void Pilar_P2()
    {
        // Direção y (20 cm): λ 46,77 e M1d,mín 31,44 iguais. A excentricidade de 2ª ordem de lá é 0,011 m; a própria fórmula dá 0,0139.
        const double nd = 1497.10;
        var y = ColumnSecondOrder.Design(0.5, 0.2, 2.70, nd, 0, 0, C25);
        Assert.Equal(46.77, y.Lambda, 0.01);
        Assert.Equal(31.44, y.M1dMin, 0.01);
        Assert.Equal(35, y.Lambda1, 1e-9);
        Assert.Equal(51.83, y.MdTotal, 0.05); // 48,23 na monografia

        // Direção x (50 cm): ela compara o mínimo só com o momento no meio do lance e não com o da extremidade, 1,4 · 57,04.
        var x = ColumnSecondOrder.Design(0.2, 0.5, 2.70, 1418.41, 1.4 * 57.04, -1.4 * 46.87, C25);
        Assert.Equal(18.71, x.Lambda, 0.01);
        Assert.Equal(0.4, x.AlphaB, 1e-9);
        Assert.Equal(79.86, x.MdTotal, 0.01); // 44,91 na monografia

        // Os 6 φ 20 adotados cobrem os dois casos; o 16,40 cm² calculado lá não cobriria o y (aqui, 18,5 cm²).
        static RectangularColumnSection Section(double area) => new(0.2, 0.5,
            [.. new[] { -0.21, 0, 0.21 }.SelectMany(at => new[] { new ReinforcingBar(-0.06, at, area / 6), new ReinforcingBar(0.06, at, area / 6) })], C25);
        Assert.InRange(Section(18.85e-4).Utilization(nd, 0, y.MdTotal), 0.96, 1);
        Assert.True(Section(16.40e-4).Utilization(nd, 0, y.MdTotal) > 1.05);
        Assert.Equal(1, Section(16.40e-4).Utilization(nd, 0, 48.23), 0.04);
        Assert.InRange(Section(18.85e-4).Utilization(1418.41, x.MdTotal, 0), 0.5, 0.6);
    }
}
