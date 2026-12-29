using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Problemas resolvidos à mão e conferidos no Ftool em: SILVA CASTILLO, C. "Eficacia del Software Educativo en el
/// Análisis Estructural Clásico". Universidad Nacional de Piura, 2017, cap. 4. Os problemas vêm de Pytel e Singer
/// e de Hibbeler; cada teste cita a origem. Só dependem de EI relativo; os testes usam a seção plana de referência.
/// </summary>
public class CastilloBenchmarkTests
{
    /// <summary>
    /// Castillo, Problema 04, p. 124–126 (Pytel e Singer, Prob. 812): viga contínua de três vãos (4 m, 3 m, 4 m) sobre
    /// apoios simples. Vão 1: 400 N/m nos primeiros 3 m. Vão 2: carga triangular de 800 N/m (no segundo apoio) a zero.
    /// Vão 3: 600 N a 1 m e 700 N a 2 m do terceiro apoio. Resposta pela equação dos três momentos:
    /// M2 = −7560/17 = −444,71 N·m e M3 = −10365/17 = −609,71 N·m.
    /// </summary>
    [Fact]
    public void Castillo_problema_04_viga_continua_de_tres_vaos()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 4, 0);
        var n3 = model.AddPlaneNode(3, 7, 0);
        var n4 = model.AddPlaneNode(4, 11, 0);
        var s1 = model.AddMember(Frame(1, n1, n2));
        var s2 = model.AddMember(Frame(2, n2, n3));
        var s3 = model.AddMember(Frame(3, n3, n4));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        model.AddSupport(Support.RollerZ(n3));
        model.AddSupport(Support.RollerZ(n4));
        var lc = model.AddLoadCase(new LoadCase("Problema 04")
            .Add(new MemberDistributedLoad(s1, LoadDirection.GlobalZ, -400, -400, 0, 3))
            .Add(new MemberDistributedLoad(s2, LoadDirection.GlobalZ, -800, 0))
            .Add(new MemberPointLoad(s3, LoadDirection.GlobalZ, -600, 1))
            .Add(new MemberPointLoad(s3, LoadDirection.GlobalZ, -700, 2)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-7560.0 / 17, r.InternalForcesAt(2, 0).My, relative: 1e-9);
        Near(-10365.0 / 17, r.InternalForcesAt(3, 0).My, relative: 1e-9);
        Near(0, r.InternalForcesAt(1, 0).My, absolute: 1e-9);
        Near(0, r.InternalForcesAt(3, 4).My, absolute: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Castillo, Problema 09, p. 158–163 (Pytel e Singer, Prob. 873): viga contínua biengastada, vãos de 6 m e 4 m.
    /// 4500 N a 4 m do engaste esquerdo e 6000 N/m no segundo vão. Resposta (Cross e Ftool, Tabla 21):
    /// momentos de 1200, 5600 e 9200 N·m em A, B e C, tracionando a face de cima.
    /// </summary>
    [Fact]
    public void Castillo_problema_09_viga_continua_biengastada()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 6, 0);
        var c = model.AddPlaneNode(3, 10, 0);
        var ab = model.AddMember(Frame(1, a, b));
        var bc = model.AddMember(Frame(2, b, c));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerZ(b));
        model.AddSupport(Support.Fixed(c));
        var lc = model.AddLoadCase(new LoadCase("Problema 09")
            .Add(new MemberPointLoad(ab, LoadDirection.GlobalZ, -4500, 4))
            .Add(new MemberUniformLoad(bc, LoadDirection.GlobalZ, -6000)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-1200, r.InternalForcesAt(1, 0).My, relative: 1e-9);
        Near(-5600, r.InternalForcesAt(1, 6).My, relative: 1e-9);
        Near(-5600, r.InternalForcesAt(2, 0).My, relative: 1e-9);
        Near(-9200, r.InternalForcesAt(2, 4).My, relative: 1e-9);
    }

    /// <summary>
    /// Castillo, Problema 10, p. 164–167 (Hibbeler, Exemplo 12.5): pórtico sem deslocabilidade lateral. Pilar AB de
    /// 15 ft engastado em A; viga BC de 18 ft com 5 k/ft; trecho CE de 12 ft até um apoio fixo em E; pilar CD de 15 ft
    /// rotulado em D; 20 k horizontal em B. EI constante. Resposta por distribuição de momentos (Hibbeler):
    /// MA = 44,5, MB = 89,1, MC = 115 e momento no vão 101 k·ft; o Ftool dá 44,57, 89,14, 115,22 e 100,49 (Tabla 22).
    /// A distribuição de momentos é truncada: o teste aceita 0,5% contra Hibbeler e 0,05% contra o Ftool.
    /// </summary>
    [Fact]
    public void Castillo_problema_10_portico_indeslocavel()
    {
        var section = Section.Plane("EI constante", 1e4, I); // área grande: sem deformação axial, como no método manual
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 15);
        var c = model.AddPlaneNode(3, 18, 15);
        var d = model.AddPlaneNode(4, 18, 0);
        var e = model.AddPlaneNode(5, 30, 15);
        model.AddMember(new Member(1, a, b, section, Steel));
        var bc = model.AddMember(new Member(2, b, c, section, Steel));
        model.AddMember(new Member(3, c, d, section, Steel));
        model.AddMember(new Member(4, c, e, section, Steel));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Pinned(d));
        model.AddSupport(Support.Pinned(e));
        var lc = model.AddLoadCase(new LoadCase("Problema 10")
            .Add(new MemberUniformLoad(bc, LoadDirection.GlobalZ, -5))
            .Add(new NodalLoad(b, Fx: 20)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var ma = Math.Abs(r.InternalForcesAt(1, 0).My);
        var mb = Math.Abs(r.InternalForcesAt(2, 0).My);
        var mc = Math.Abs(r.InternalForcesAt(2, 18).My);
        var span = r.Diagram(2, 360).Max(s => s.My);

        Near(44.5, ma, relative: 5e-3);
        Near(89.1, mb, relative: 5e-3);
        Near(115, mc, relative: 5e-3);
        Near(101, span, relative: 6e-3);

        Near(44.57, ma, relative: 5e-4);
        Near(89.14, mb, relative: 5e-4);
        Near(115.22, mc, relative: 5e-4);
        Near(100.49, span, relative: 5e-4);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Castillo, Problema 01, p. 102–109 (Pytel e Singer, Prob. 202): duas barras com 30 kN no nó livre. 50 kN de tração,
    /// 40 kN de compressão; o nó anda 1,60 mm na horizontal e 9,08 mm para baixo.
    /// </summary>
    [Fact]
    public void Castillo_problema_01_duas_barras()
    {
        var steel = new Material("Aço", 200e6);
        var model = StructuralModel.Plane();
        var b = model.AddPlaneNode(1, 0, 0);
        var a = model.AddPlaneNode(2, 4, 3);
        var c = model.AddPlaneNode(3, 4, 0);
        model.AddMember(new Member(1, b, a, Section.Plane("AB", 300e-6, 1e-8), steel, MemberBehavior.Truss));
        model.AddMember(new Member(2, b, c, Section.Plane("BC", 500e-6, 1e-8), steel, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.Pinned(c));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -30)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(50, r.InternalForcesAt(1, 0).N, relative: 1e-9);
        Near(-40, r.InternalForcesAt(2, 0).N, relative: 1e-9);
        Near(1.60e-3, r.Displacement(1).Ux, relative: 1e-9);
        Near(-9.08e-3, r.Displacement(1).Uz, relative: 1e-3);
    }

    /// <summary>
    /// Castillo, Problema 02, p. 110–118: viga com balanço, 20 kN/m nos primeiros 5 m e 30 kN na ponta. Reações de
    /// 63 e 67 kN, momento máximo de 99,2 kN·m a 3,15 m e −120 kN·m no apoio (Tabla 5).
    /// </summary>
    [Fact]
    public void Castillo_problema_02_viga_com_balanco()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var c = model.AddPlaneNode(2, 10, 0);
        var d = model.AddPlaneNode(3, 14, 0);
        var ac = model.AddMember(Frame(1, a, c));
        model.AddMember(Frame(2, c, d));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(c));
        var lc = model.AddLoadCase(new LoadCase("Problema 02")
            .Add(new MemberDistributedLoad(ac, LoadDirection.GlobalZ, -20, -20, 0, 5))
            .Add(new NodalLoad(d, Fz: -30)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(63, r.Reaction(1).Fz, relative: 1e-9);
        Near(67, r.Reaction(2).Fz, relative: 1e-9);
        Near(99.225, r.InternalForcesAt(1, 3.15).My, relative: 1e-9);
        Near(-9, r.InternalForcesAt(1, 7).My, relative: 1e-9);
        Near(-120, r.InternalForcesAt(2, 0).My, relative: 1e-9);
    }

    /// <summary>
    /// Castillo, Problema 03, p. 118–123 (Pytel e Singer, Prob. 602): flechas da viga com balanço, seção de 10 × 15 cm e
    /// concreto de 21 MPa. A constante de integração certa é −3925/3 (o livro de origem arredonda para −1308).
    /// Flechas de 3,389 mm a 2,50 m, 2,064 mm a 4 m e 2,999 mm na ponta (Tabla 7).
    /// </summary>
    [Fact]
    public void Castillo_problema_03_flechas_da_viga_com_balanco()
    {
        var concrete = new Material("f'c 21 MPa", 4700e3 * Math.Sqrt(21));
        var section = Section.Plane("10 x 15", 0.015, 0.10 * Math.Pow(0.15, 3) / 12);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var d = model.AddPlaneNode(2, 6, 0);
        var e = model.AddPlaneNode(3, 8, 0);
        var ad = model.AddMember(new Member(1, a, d, section, concrete));
        model.AddMember(new Member(2, d, e, section, concrete));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(d));
        var lc = model.AddLoadCase(new LoadCase("Problema 03")
            .Add(new MemberDistributedLoad(ad, LoadDirection.GlobalZ, -0.4, -0.4, 1, 4))
            .Add(new NodalLoad(e, Fz: -0.6)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var ei = concrete.ElasticModulus * section.InertiaY;
        Near(-1.81666667 / ei, r.Displacement(3).Uz, relative: 1e-6);
        Near(-2.998991e-3, r.Displacement(3).Uz, relative: 1e-4);
        Near(-3.389342e-3, r.DeflectionAt(1, 2.5).Uz, relative: 1e-4);
        Near(-2.063526e-3, r.DeflectionAt(1, 4).Uz, relative: 1e-4);
    }

    /// <summary>
    /// Castillo, Problema 05, p. 128–134: pórtico isostático com barra inclinada (4 × 3 m) sob 3 t/m por metro de
    /// projeção horizontal, 10 t e 18 t·m no trecho reto. O livro alerta que o Ftool multiplica a carga pelo comprimento
    /// real; aqui a carga é lançada como projetada, sem corrigir à mão (Tabla 11).
    /// </summary>
    [Fact]
    public void Castillo_problema_05_carga_por_metro_de_projecao()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 4, 3);
        var c = model.AddPlaneNode(3, 8, 3);
        var ab = model.AddMember(Frame(1, a, b));
        var bc = model.AddMember(Frame(2, b, c));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(c));
        var lc = model.AddLoadCase(new LoadCase("Problema 05")
            .Add(new MemberUniformLoad(ab, LoadDirection.GlobalZ, -3, Projected: true))
            .Add(new MemberPointLoad(bc, LoadDirection.GlobalZ, -10, 1))
            .Add(new MemberPointMoment(bc, LoadDirection.GlobalY, -18, 3)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(15, r.Reaction(1).Fz, relative: 1e-9);
        Near(7, r.Reaction(3).Fz, relative: 1e-9);
        Near(-9, r.InternalForcesAt(1, 0).N, relative: 1e-9);
        Near(-1.8, r.InternalForcesAt(1, 5).N, relative: 1e-9);
        Near(12, Math.Abs(r.InternalForcesAt(1, 0).Vz), relative: 1e-9);
        Near(24, r.InternalForcesAt(1, 2.5).My, relative: 1e-9);
        Near(36, r.InternalForcesAt(1, 5).My, relative: 1e-9);
        Near(39, r.InternalForcesAt(2, 1).My, relative: 1e-9);
        Near(7, r.InternalForcesAt(2, 3.0001).My, relative: 2e-4);
    }

    /// <summary>
    /// Castillo, Problema 06, p. 135–143 (Darkov e Kuznetsov): arco parabólico triarticulado de 12 m e flecha de 4 m por
    /// barras retas. No nó da poligonal o cortante erra até 42% (Ftool, SAP2000 e ETABS, segundo o autor); no meio de
    /// cada barra a corda é paralela à tangente da parábola e o cortante, como a normal, é o do arco.
    /// </summary>
    [Fact]
    public void Castillo_problema_06_arco_por_barras_retas()
    {
        static double Y(double x) => x * (12 - x) / 9;
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, 13).Select(i => model.AddPlaneNode(i + 1, i, Y(i))).ToArray();
        var bars = Enumerable.Range(0, 12)
            .Select(i => model.AddMember(Frame(i + 1, nodes[i], nodes[i + 1], releaseJ: i == 5))).ToArray();
        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(Support.Pinned(nodes[12]));
        var lc = new LoadCase("Problema 06").Add(new NodalLoad(nodes[9], Fz: -4));
        foreach (var bar in bars.Take(6))
            lc.Add(new MemberUniformLoad(bar, LoadDirection.GlobalZ, -2, Projected: true));
        model.AddLoadCase(lc);

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(10, r.Reaction(1).Fz, relative: 1e-9);
        Near(6, r.Reaction(1).Fx, relative: 1e-9);
        Near(3.0, r.InternalForcesAt(4, 0).My, relative: 1e-9);
        Near(-4.0 / 3, r.InternalForcesAt(9, 0).My, relative: 1e-9);
        for (var i = 0; i < 12; i++)
        {
            var x = i + 0.5;
            var phi = Math.Atan((12 - 2 * x) / 9);
            var v = x < 6 ? 10 - 2 * x : x < 9 ? -2 : -6;
            var f = r.InternalForcesAt(i + 1, bars[i].Length / 2);
            Near(-(v * Math.Sin(phi) + 6 * Math.Cos(phi)), f.N, relative: 1e-9);
            Near(Math.Abs(v * Math.Cos(phi) - 6 * Math.Sin(phi)), Math.Abs(f.Vz), relative: 1e-9);
        }
    }

    /// <summary>
    /// Castillo, Problema 07, p. 143–151: linhas de influência da viga contínua com balanços (apoios em 1, 6 e 9 m; seção
    /// 4 a 8 m). Valores das Tablas 17 e 18.
    /// </summary>
    [Fact]
    public void Castillo_problema_07_linhas_de_influencia()
    {
        var model = StructuralModel.Plane();
        var xs = new[] { 0.0, 1, 6, 8, 9, 11 };
        var nodes = xs.Select((x, i) => model.AddPlaneNode(i + 1, x, 0)).ToArray();
        var bars = Enumerable.Range(0, 5).Select(i => model.AddMember(Frame(i + 1, nodes[i], nodes[i + 1]))).ToArray();
        model.AddSupport(Support.Pinned(nodes[1]));
        model.AddSupport(Support.RollerZ(nodes[2]));
        model.AddSupport(Support.RollerZ(nodes[4]));

        var lines = MovingLoadAnalysis.InfluenceLines(model, bars, 0.5, new Func<AnalysisResult, double>[]
        {
            r => r.InternalForcesAt(4, 0).My,
            r => r.Reaction(3).Fz,
        });

        double At(int line, double x) =>
            lines[line].Values[Enumerable.Range(0, lines[line].Stations.Count).First(i => Math.Abs(lines[line].Stations[i] - x) < 1e-6)];
        foreach (var (x, m) in new[] { (4.0, -0.2), (5, -0.15), (7, 0.2639), (8, 0.6111), (8.5, 0.3030), (10, -0.6042), (11, -1.2083) })
            Near(m, At(0, x), absolute: 6e-5);
        Near(1, At(1, 6), relative: 1e-9);
        Near(0.8125, At(1, 3.5), relative: 1e-9);
    }

    /// <summary>
    /// Castillo, Problema 08, p. 151–158: treliça em balanço de 15 m, 18 barras, isostática. Reações e esforços das
    /// Tablas 19 e 20.
    /// </summary>
    [Fact]
    public void Castillo_problema_08_trelica_em_balanco()
    {
        var model = StructuralModel.Plane();
        var p = new Dictionary<char, (double X, double Z)>
        {
            ['A'] = (0, -5), ['B'] = (3, -4), ['C'] = (6, -3), ['D'] = (9, -2), ['E'] = (12, -1), ['F'] = (15, 0),
            ['G'] = (12, 0), ['H'] = (9, 0), ['I'] = (6, 0), ['J'] = (3, 0), ['K'] = (0, 0),
        };
        var n = p.ToDictionary(e => e.Key, e => model.AddPlaneNode(e.Key - 'A' + 1, e.Value.X, e.Value.Z));
        var expected = new (string Bar, double N)[]
        {
            ("AB", -7.115), ("BC", -7.115), ("CD", -4.216), ("DE", 0), ("EF", 0), ("FG", 0), ("GH", 1.5), ("HI", 1.5),
            ("IJ", 4), ("JK", 9.6), ("AJ", -5.539), ("JC", 3.889), ("ID", 3.005), ("DG", -1.803), ("JB", 2),
            ("IC", -1.667), ("HD", 0), ("GE", 0),
        };
        for (var i = 0; i < expected.Length; i++)
            model.AddMember(Truss(i + 1, n[expected[i].Bar[0]], n[expected[i].Bar[1]]));
        model.AddSupport(Support.Pinned(n['A']));
        model.AddSupport(Support.Pinned(n['K']));
        var lc = model.AddLoadCase(new LoadCase("Problema 08")
            .Add(new NodalLoad(n['B'], Fz: -2)).Add(new NodalLoad(n['C'], Fz: -2))
            .Add(new NodalLoad(n['D'], Fz: -2)).Add(new NodalLoad(n['G'], Fz: -1)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(9.6, r.Reaction(1).Fx, relative: 1e-9);
        Near(7, r.Reaction(1).Fz, relative: 1e-9);
        Near(-9.6, r.Reaction(11).Fx, relative: 1e-9);
        for (var i = 0; i < expected.Length; i++)
            Near(expected[i].N, r.InternalForcesAt(i + 1, 0).N, absolute: 6e-4);
    }
}
