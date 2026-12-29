using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos resolvidos de Logan, A First Course in the Finite Element Method, 4. ed. (2007): treliça espacial (cap. 3),
/// grelhas (cap. 5), placa engastada (cap. 12) e variação de temperatura (cap. 15). Os demais exemplos do livro usados
/// nos testes estão em <see cref="BenchmarkTests"/> e em <see cref="StabilityAndDynamicsTests"/>. O Y vertical do livro
/// vira o Z do Reação. Tolerâncias do arredondamento das contas manuais.
/// </summary>
public class LoganExamplesTests
{
    /// <summary>Exemplo 3.9, p. 98–100: três barras, 20 kN em X (kN e m).</summary>
    [Fact]
    public void Ex_3_9_trelica_espacial()
    {
        var m = new StructuralModel();
        var mat = new Material("aço", 210e6);
        Node n1 = m.AddNode(1, 12, -3, -4);
        Node[] ends = [m.AddNode(2, 0, 0, 0), m.AddNode(3, 12, -3, -7), m.AddNode(4, 14, 6, 0)];
        foreach (Node n in ends)
        {
            m.AddMember(new Member(n.Id - 1, n1, n, Section.Plane("A", 10e-4, 1e-6), mat, MemberBehavior.Truss));
            m.AddSupport(Support.Pinned(n));
        }

        AnalysisResult r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(n1, 20)));
        NodeDisplacement d = r.Displacement(1);
        TestModels.Near(1.383e-3, d.Ux, relative: 0.001);
        TestModels.Near(-5.119e-5, d.Uy, relative: 0.01); // cossenos diretores com três algarismos no livro
        TestModels.Near(6.015e-5, d.Uz, relative: 0.01);
        double[] mpa = [20.51, 4.21, -5.29]; // p. 100
        for (int i = 0; i < 3; i++)
        {
            TestModels.Near(mpa[i], r.InternalForcesAt(i + 1, 0).N / 10e-4 / 1000, relative: 0.003);
        }
    }

    /// <summary>Exemplo 5.5, p. 244–252: grelha de três barras engastadas, 100 kip no nó comum (kip e pol.).</summary>
    [Fact]
    public void Ex_5_5_grelha_de_tres_barras()
    {
        var m = new StructuralModel();
        var mat = new Material("aço", 30000, 0, 12000);
        var s = new Section("grelha", 10, 400, 400, 110);
        Node n1 = m.AddNode(1, 240, -120, 0);
        Node[] ends = [m.AddNode(2, 0, -240, 0), m.AddNode(3, 0, 0, 0), m.AddNode(4, 240, 0, 0)];
        foreach (Node n in ends)
        {
            m.AddMember(new Member(n.Id - 1, n1, n, s, mat));
            m.AddSupport(Support.Fixed(n));
        }

        AnalysisResult r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(n1, Fz: -100)));
        // Cortante, torção e momentos nas pontas, em módulo (Figura 5-19). A soma dos cortantes do livro sobra 0,07 kip.
        (double V, double T, double Mi, double Mj)[] book =
            [(19.2, 167, 2480, 2660), (7.23, 92.5, 2240, 295), (88.1, 186, 2340, 8240)];
        for (int i = 0; i < 3; i++)
        {
            InternalForces a = r.InternalForcesAt(i + 1, 0), b = r.InternalForcesAt(i + 1, m.GetMember(i + 1).Length);
            TestModels.Near(book[i].V, Math.Abs(a.Vz), relative: 0.01);
            TestModels.Near(book[i].T, Math.Abs(a.T), relative: 0.01);
            TestModels.Near(book[i].Mi, Math.Abs(a.My), relative: 0.01);
            TestModels.Near(book[i].Mj, Math.Abs(b.My), relative: 0.01);
        }
    }

    /// <summary>Exemplo 5.6, p. 252–255: duas barras de 3 m em L, 22 kN no canto (kN e m).</summary>
    [Fact]
    public void Ex_5_6_grelha_em_L()
    {
        var m = new StructuralModel();
        var mat = new Material("aço", 210e6, 0, 84e6);
        var s = new Section("grelha", 1e-2, 16.6e-5, 16.6e-5, 4.6e-5);
        Node a = m.AddNode(1, 0, -3, 0), c = m.AddNode(2, 3, -3, 0), b = m.AddNode(3, 3, 0, 0);
        m.AddMember(new Member(1, a, c, s, mat));
        m.AddMember(new Member(2, c, b, s, mat));
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        AnalysisResult r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(c, Fz: -22)));
        TestModels.Near(-0.259e-2, r.Displacement(2).Uz, relative: 0.015); // rigidezes com três algarismos no livro; exato 0,2627
        TestModels.Near(0.126e-2, Math.Abs(r.Displacement(2).Rx), relative: 0.015);
        TestModels.Near(0.126e-2, Math.Abs(r.Displacement(2).Ry), relative: 0.015);
        InternalForces end = r.InternalForcesAt(1, 0), corner = r.InternalForcesAt(1, 3);
        TestModels.Near(11.0, Math.Abs(end.Vz), relative: 0.001);
        TestModels.Near(31.0, Math.Abs(end.My), relative: 0.02); // o equilíbrio do próprio livro dá 33 − 1,5 = 31,5
        TestModels.Near(1.50, Math.Abs(corner.My), relative: 0.1); // diferença de dois números grandes no livro
        TestModels.Near(1.50, Math.Abs(corner.T), relative: 0.1);
    }

    /// <summary>Exemplo 12.1, p. 523–525: placa de aço engastada nas quatro bordas, 100 lb no centro, w = 0,0056·P·L²/D (lb e pol.).</summary>
    [Fact]
    public void Ex_12_1_placa_engastada_com_carga_no_centro()
    {
        const int div = 16;
        const double side = 20, t = 0.1, e = 30e6, nu = 0.3;
        var m = new StructuralModel();
        var mat = new Material("aço", e, 0, e / (2 * (1 + nu)));
        var n = new Node[div + 1, div + 1];
        for (int i = 0; i <= div; i++)
        {
            for (int j = 0; j <= div; j++)
            {
                n[i, j] = m.AddNode((i * (div + 1)) + j + 1, side * i / div, side * j / div, 0);
                if (i is 0 or div || j is 0 or div)
                {
                    m.AddSupport(Support.Fixed(n[i, j]));
                }
            }
        }

        int id = 0;
        for (int i = 0; i < div; i++)
        {
            for (int j = 0; j < div; j++)
            {
                m.AddShell(new ShellElement(++id, n[i, j], n[i + 1, j], n[i + 1, j + 1], n[i, j + 1], t, mat));
            }
        }

        Node center = n[div / 2, div / 2];
        double w = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(center, Fz: -100))).Displacement(center.Id).Uz;
        TestModels.Near(-0.0056 * 100 * side * side / (e * t * t * t / (12 * (1 - (nu * nu)))), w, relative: 0.02);
    }

    /// <summary>Exemplo 15.1, p. 623–624: barra biengastada aquecida 50 °F; 10 500 psi de compressão (lb e pol.).</summary>
    [Fact]
    public void Ex_15_1_barra_impedida_de_dilatar()
    {
        var m = new StructuralModel();
        Node a = m.AddNode(1, 0, 0, 0), b = m.AddNode(2, 48, 0, 0);
        Member bar = m.AddMember(new Member(1, a, b, new Section("A", 4, 1, 1, 1), new Material("aço", 30e6, 0, 12e6, 7e-6)));
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        AnalysisResult r = LinearStaticAnalysis.Run(m, new LoadCase("T").Add(new MemberTemperatureLoad(bar, 50)));
        TestModels.Near(-42000, r.InternalForcesAt(1, 24).N);
        TestModels.Near(42000, r.Reaction(1).Fx);
    }

    /// <summary>Exemplo 15.2, p. 624–626: uma barra de alumínio resfriada 10 °C em série com duas de latão em paralelo (kN e m).</summary>
    [Fact]
    public void Ex_15_2_barras_de_materiais_diferentes()
    {
        var m = new StructuralModel();
        Node a = m.AddNode(1, 0, 0, 0), b = m.AddNode(2, 2, 0, 0), c = m.AddNode(3, 4, 0, 0);
        Section s1 = new("Al", 12e-4, 1e-6, 1e-6, 1e-6), s2 = new("latão", 6e-4, 1e-6, 1e-6, 1e-6);
        var brass = new Material("latão", 100e6, 0, 40e6, 20e-6);
        Member cooled = m.AddMember(new Member(1, a, b, s1, new Material("alumínio", 70e6, 0, 26e6, 23e-6)));
        m.AddMember(new Member(2, b, c, s2, brass));
        m.AddMember(new Member(3, b, c, s2, brass));
        foreach (Node n in new[] { a, c })
        {
            m.AddSupport(Support.Fixed(n));
        }

        AnalysisResult r = LinearStaticAnalysis.Run(m, new LoadCase("T").Add(new MemberTemperatureLoad(cooled, -10)));
        TestModels.Near(-11.38, r.Reaction(1).Fx, relative: 0.002);
        TestModels.Near(5.69, r.InternalForcesAt(2, 1).N, relative: 0.002);
        TestModels.Near(5.69, r.InternalForcesAt(3, 1).N, relative: 0.002);
    }

    /// <summary>Exemplo 15.3, p. 627–630: treliça de duas barras, a vertical aquecida 75 °F, nó 1 guiado na vertical (lb e pol.).</summary>
    [Fact]
    public void Ex_15_3_trelica_com_uma_barra_aquecida()
    {
        var m = new StructuralModel();
        var mat = new Material("aço", 30e6, ThermalExpansion: 7e-6);
        Node n1 = m.AddNode(1, 0, 0, 96), n2 = m.AddNode(2, 0, 0, 0), n3 = m.AddNode(3, 72, 0, 0);
        Section s = Section.Plane("A", 2, 1);
        Member hot = m.AddMember(new Member(1, n2, n1, s, mat, MemberBehavior.Truss));
        m.AddMember(new Member(2, n3, n1, s, mat, MemberBehavior.Truss));
        m.AddSupport(Support.Pinned(n2));
        m.AddSupport(Support.Pinned(n3));
        m.AddSupport(new Support(n1, new[] { true, true, false, false, false, false }));
        AnalysisResult r = LinearStaticAnalysis.Run(m, new LoadCase("T").Add(new MemberTemperatureLoad(hot, 75)));
        TestModels.Near(0.0333, r.Displacement(1).Uz, relative: 0.002);
        TestModels.Near(-5350, r.InternalForcesAt(1, 0).N / 2, relative: 0.01);
        TestModels.Near(6655, r.InternalForcesAt(2, 0).N / 2, relative: 0.005);
    }
}
