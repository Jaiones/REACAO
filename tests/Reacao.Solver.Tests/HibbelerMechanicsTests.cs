using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Problemas de R. C. Hibbeler, <i>Resistência dos Materiais</i>, 7ª ed., Pearson, 2010, conferidos com a resolução
/// comentada de S. R. D. dos Santos (2016) e as respostas do livro. Capítulo 12 (deflexão e vigas hiperestáticas)
/// e capítulo 13 (flambagem de colunas). Os problemas com resposta literal são resolvidos com valores escolhidos
/// (L = 4 m, P = 10 kN, w = 10 kN/m, M0 = 10 kN·m) e comparados com a fórmula da resposta. Unidades kN e m.
/// Os dados são resumidos; o texto do livro e da resolução não está no repositório.
/// </summary>
public class HibbelerMechanicsTests
{
    private const double E = 2e8;
    private readonly ITestOutputHelper _out;

    public HibbelerMechanicsTests(ITestOutputHelper output) => _out = output;

    private void Check(string problem, string quantity, double book, double reacao, double relative = 0.002)
    {
        var error = (reacao - book) / Math.Abs(book);
        _out.WriteLine($"{problem} | {quantity} | livro {book:G6} | Reação {reacao:G6} | {error * 100:+0.00;-0.00}%");
        Assert.True(Math.Abs(error) <= relative, $"{problem}, {quantity}: livro {book}, obtido {reacao}.");
    }

    /// <summary>Viga reta de uma barra no plano XZ (x de 0 a L), inércia I e área grande.</summary>
    private sealed class Beam
    {
        public Beam(double length, double inertia = 1e-4)
        {
            Model = StructuralModel.Plane();
            A = Model.AddPlaneNode(1, 0, 0);
            B = Model.AddPlaneNode(2, length, 0);
            Member = Model.AddMember(new Member(1, A, B, Section.Plane("viga", 1, inertia), new Material("aço", E, 0, 7.7e7)));
            Length = length;
            Inertia = inertia;
        }

        public StructuralModel Model { get; }
        public Node A { get; }
        public Node B { get; }
        public Member Member { get; }
        public double Length { get; }
        public double Inertia { get; }
        public double EI => E * Inertia;
        public LoadCase Load { get; } = new("carga");

        public void Support(Node n, bool ux, bool uz, bool ry) => Model.AddSupport(new Support(n, new[] { ux, false, uz, false, ry, false }));

        public Beam P(double x, double value) { Load.Add(new MemberPointLoad(Member, LoadDirection.GlobalZ, -value, x)); return this; }

        public Beam W(double value, double from = 0, double? to = null) { Load.Add(new MemberDistributedLoad(Member, LoadDirection.GlobalZ, -value, -value, from, to)); return this; }

        public Beam Linear(double start, double end) { Load.Add(new MemberDistributedLoad(Member, LoadDirection.GlobalZ, -start, -end)); return this; }

        public Beam M(double x, double value) { Load.Add(new MemberPointMoment(Member, LoadDirection.GlobalY, value, x)); return this; }

        public AnalysisResult Run() => LinearStaticAnalysis.Run(Model, Load);
    }

    // ------------------------------------------------------------------ capítulo 12: deflexão (valores numéricos)

    /// <summary>
    /// Problemas 12.89 e 12.90 (p. 783 da resolução): balanço W200 × 71 (I = 76,6·10⁶ mm⁴, E = 200 GPa) de 4,8 m
    /// engastado em B, 6 kN na ponta livre A e binário de 3 kN·m no meio C, no sentido que aumenta a flecha.
    /// ΔA = 16,13 mm; ΔC = 5,08 mm; θA = 0,00498 rad.
    /// </summary>
    [Fact]
    public void P12_89_e_12_90_balanco_com_forca_e_binario()
    {
        const double inertia = 76.6e-6;
        // O binário entra no sentido em que soma à flecha da força (como na superposição da resolução).
        AnalysisResult Solve(double moment)
        {
            var b = new Beam(4.8, inertia);
            b.Support(b.B, true, true, true);
            b.Load.Add(new NodalLoad(b.A, Fz: -6));
            b.M(2.4, moment);
            return b.Run();
        }

        var force = Solve(0).Displacement(1).Uz;
        var unit = Solve(1).Displacement(1).Uz - force;
        var r = Solve(3 * Math.Sign(force / unit));
        var a = r.Displacement(1);
        Check("12.89", "ΔA (mm)", 16.13, -a.Uz * 1000, 0.001);
        Check("12.90", "θA (rad)", 0.00498, Math.Abs(a.Ry), 0.002);
        Check("12.90", "ΔC (mm)", 5.08, -r.DeflectionAt(1, 2.4).Uz * 1000, 0.002);
    }

    /// <summary>
    /// Problemas 12.91 e 12.92 (p. 784): viga biapoiada W360 × 64 (I = 179·10⁶ mm⁴) de 6 m, 30 kN/m na metade
    /// direita e binário de 60 kN·m no apoio B. ΔC = 10,84 mm no meio; θA = 0,0049756 rad; θB = 0,007594 rad.
    /// </summary>
    [Fact]
    public void P12_91_e_12_92_biapoiada_com_carga_parcial_e_binario()
    {
        const double inertia = 179e-6;
        AnalysisResult Solve(double moment)
        {
            var b = new Beam(6, inertia);
            b.Support(b.A, true, true, false);
            b.Support(b.B, false, true, false);
            b.W(30, 3);
            b.Load.Add(new NodalLoad(b.B, My: moment));
            return b.Run();
        }

        // O binário entra no sentido em que soma à flecha da carga (como na superposição da resolução).
        var load = Solve(0).DeflectionAt(1, 3).Uz;
        var unit = Solve(1).DeflectionAt(1, 3).Uz - load;
        var r = Solve(60 * Math.Sign(load / unit));
        Check("12.91", "ΔC (mm)", 10.84, -r.DeflectionAt(1, 3).Uz * 1000, 0.002);
        Check("12.92", "θA (rad)", 0.0049756, Math.Abs(r.Displacement(1).Ry), 0.001);
        Check("12.92", "θB (rad)", 0.007594, Math.Abs(r.Displacement(2).Ry), 0.001);
    }

    // ------------------------------------------------------------------ capítulo 12: vigas hiperestáticas (respostas literais)

    private const double L = 4, Pv = 10, Wv = 10, M0 = 10;

    /// <summary>Problema 12.103 (p. 792): viga apoiada em A e engastada em B com binário M0 em A. MB = M0/2; Ay = By = 3M0/(2L).</summary>
    [Fact]
    public void P12_103_binario_na_ponta_apoiada()
    {
        var b = new Beam(L);
        b.Support(b.A, true, true, false);
        b.Support(b.B, true, true, true);
        b.Load.Add(new NodalLoad(b.A, My: M0));
        var r = b.Run();
        Check("12.103", "MB / M0", 0.5, Math.Abs(r.Reaction(2).My) / M0);
        Check("12.103", "Ay·L / M0", 1.5, Math.Abs(r.Reaction(1).Fz) * L / M0);
    }

    /// <summary>Problema 12.104 (p. 793): biengastada com P a L/3 de A. MA = 4PL/27; MB = 2PL/27; Ay = 20P/27.</summary>
    [Fact]
    public void P12_104_biengastada_com_forca_a_um_terco()
    {
        var b = new Beam(L);
        b.Support(b.A, true, true, true);
        b.Support(b.B, true, true, true);
        b.P(L / 3, Pv);
        var r = b.Run();
        Check("12.104", "MA / PL", 4.0 / 27, Math.Abs(r.Reaction(1).My) / (Pv * L));
        Check("12.104", "MB / PL", 2.0 / 27, Math.Abs(r.Reaction(2).My) / (Pv * L));
        Check("12.104", "Ay / P", 20.0 / 27, r.Reaction(1).Fz / Pv);
    }

    /// <summary>Problema 12.105 (p. 794): viga de dois vãos L com P no meio de cada vão. Ay = Cy = 5P/16; By = 11P/8.</summary>
    [Fact]
    public void P12_105_dois_vaos_com_forcas_no_meio()
    {
        var model = StructuralModel.Plane();
        var n = new[] { model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, L, 0), model.AddPlaneNode(3, 2 * L, 0) };
        var mat = new Material("aço", E, 0, 7.7e7);
        var m1 = model.AddMember(new Member(1, n[0], n[1], Section.Plane("viga", 1, 1e-4), mat));
        var m2 = model.AddMember(new Member(2, n[1], n[2], Section.Plane("viga", 1, 1e-4), mat));
        model.AddSupport(new Support(n[0], new[] { true, false, true, false, false, false }));
        model.AddSupport(new Support(n[1], new[] { false, false, true, false, false, false }));
        model.AddSupport(new Support(n[2], new[] { false, false, true, false, false, false }));
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P")
            .Add(new MemberPointLoad(m1, LoadDirection.GlobalZ, -Pv, L / 2))
            .Add(new MemberPointLoad(m2, LoadDirection.GlobalZ, -Pv, L / 2)));
        Check("12.105", "Ay / P", 5.0 / 16, r.Reaction(1).Fz / Pv);
        Check("12.105", "By / P", 11.0 / 8, r.Reaction(2).Fz / Pv);
        Check("12.105", "Cy / P", 5.0 / 16, r.Reaction(3).Fz / Pv);
    }

    /// <summary>Problema 12.106 (p. 795): engastada em A, apoio em B (a L) e P na ponta do balanço (2L). MA = PL/2; Ay = 3P/2 para baixo; By = 5P/2.</summary>
    [Fact]
    public void P12_106_engastada_com_balanco()
    {
        var m = StructuralModel.Plane();
        var n = new[] { m.AddPlaneNode(1, 0, 0), m.AddPlaneNode(2, L, 0), m.AddPlaneNode(3, 2 * L, 0) };
        var mat = new Material("aço", E, 0, 7.7e7);
        m.AddMember(new Member(1, n[0], n[1], Section.Plane("viga", 1, 1e-4), mat));
        m.AddMember(new Member(2, n[1], n[2], Section.Plane("viga", 1, 1e-4), mat));
        m.AddSupport(Support.Fixed(n[0]));
        m.AddSupport(new Support(n[1], new[] { false, false, true, false, false, false }));
        var r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(n[2], Fz: -Pv)));
        Check("12.106", "MA / PL", 0.5, Math.Abs(r.Reaction(1).My) / (Pv * L));
        Check("12.106", "Ay / P (para baixo)", -1.5, r.Reaction(1).Fz / Pv);
        Check("12.106", "By / P", 2.5, r.Reaction(2).Fz / Pv);
    }

    /// <summary>Problema 12.107 (p. 796): biengastada com P a a de cada apoio. MA = MB = Pa(L − a)/L (a = 1 m).</summary>
    [Fact]
    public void P12_107_biengastada_com_duas_forcas()
    {
        const double a = 1;
        var b = new Beam(L);
        b.Support(b.A, true, true, true);
        b.Support(b.B, true, true, true);
        b.P(a, Pv).P(L - a, Pv);
        var r = b.Run();
        Check("12.107", "MA (kN·m)", Pv * a * (L - a) / L, Math.Abs(r.Reaction(1).My));
        Check("12.107", "MB (kN·m)", Pv * a * (L - a) / L, Math.Abs(r.Reaction(2).My));
    }

    /// <summary>Problema 12.109 (p. 798): dois vãos L com carga triangular de 0 nas pontas a w0 no apoio central. Ay = Cy = w0L/10; By = 4w0L/5.</summary>
    [Fact]
    public void P12_109_dois_vaos_com_carga_triangular()
    {
        var m = StructuralModel.Plane();
        var n = new[] { m.AddPlaneNode(1, 0, 0), m.AddPlaneNode(2, L, 0), m.AddPlaneNode(3, 2 * L, 0) };
        var mat = new Material("aço", E, 0, 7.7e7);
        var b1 = m.AddMember(new Member(1, n[0], n[1], Section.Plane("viga", 1, 1e-4), mat));
        var b2 = m.AddMember(new Member(2, n[1], n[2], Section.Plane("viga", 1, 1e-4), mat));
        m.AddSupport(new Support(n[0], new[] { true, false, true, false, false, false }));
        m.AddSupport(new Support(n[1], new[] { false, false, true, false, false, false }));
        m.AddSupport(new Support(n[2], new[] { false, false, true, false, false, false }));
        var r = LinearStaticAnalysis.Run(m, new LoadCase("w")
            .Add(new MemberDistributedLoad(b1, LoadDirection.GlobalZ, 0, -Wv))
            .Add(new MemberDistributedLoad(b2, LoadDirection.GlobalZ, -Wv, 0)));
        Check("12.109", "Ay / w0L", 0.1, r.Reaction(1).Fz / (Wv * L));
        Check("12.109", "By / w0L", 0.8, r.Reaction(2).Fz / (Wv * L));
    }

    /// <summary>
    /// Problema 12.110 (p. 799): viga engastada em B (E1I1, L1) pendurada em A por um tirante AC (E2A2, L2), carga
    /// uniforme w. TAC = 3A2E2wL1⁴ / [8(A2E2L1³ + 3E1I1L2)]. Valores: L1 = 4 m, L2 = 2 m, I1 = 10⁻⁴ m⁴,
    /// A2 = 10⁻⁴ m², E1 = E2 = 200 GPa, w = 10 kN/m.
    /// </summary>
    [Fact]
    public void P12_110_viga_com_tirante()
    {
        const double l1 = 4, l2 = 2, i1 = 1e-4, a2 = 1e-4;
        var m = StructuralModel.Plane();
        var mat = new Material("aço", E, 0, 7.7e7);
        var a = m.AddPlaneNode(1, 0, 0);
        var b = m.AddPlaneNode(2, l1, 0);
        var c = m.AddPlaneNode(3, 0, l2);
        var beam = m.AddMember(new Member(1, a, b, Section.Plane("viga", 1, i1), mat));
        var rod = m.AddMember(new Member(2, a, c, Section.Plane("tirante", a2, 1e-8), mat, MemberBehavior.Truss));
        m.AddSupport(Support.Fixed(b));
        m.AddSupport(new Support(c, new[] { true, false, true, false, false, false }));
        var r = LinearStaticAnalysis.Run(m, new LoadCase("w").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -Wv)));
        var expected = 3 * a2 * E * Wv * Math.Pow(l1, 4) / (8 * (a2 * E * Math.Pow(l1, 3) + 3 * E * i1 * l2));
        Check("12.110", "TAC (kN)", expected, r.InternalForcesAt(rod.Id, 1).N);
    }

    /// <summary>Problemas 12.111 e 12.112 (p. 799 e 800): biengastada com carga uniforme (wL²/12) e triangular de 0 em A a w0 em B (MA = w0L²/30, MB = w0L²/20).</summary>
    [Fact]
    public void P12_111_e_12_112_biengastada_uniforme_e_triangular()
    {
        var u = new Beam(L);
        u.Support(u.A, true, true, true);
        u.Support(u.B, true, true, true);
        u.W(Wv);
        var ru = u.Run();
        Check("12.111", "MA / wL²", 1.0 / 12, Math.Abs(ru.Reaction(1).My) / (Wv * L * L));

        var t = new Beam(L);
        t.Support(t.A, true, true, true);
        t.Support(t.B, true, true, true);
        t.Linear(0, Wv);
        var rt = t.Run();
        Check("12.112", "momento no engaste do lado sem carga / w0L²", 1.0 / 30, Math.Abs(rt.Reaction(1).My) / (Wv * L * L));
        Check("12.112", "momento no engaste do lado de w0 / w0L²", 1.0 / 20, Math.Abs(rt.Reaction(2).My) / (Wv * L * L));
    }

    /// <summary>Problema 12.115 (p. 802): engastada em A, apoiada em B (3a), P em a e em 2a. By = 2P/3; MA = Pa.</summary>
    [Fact]
    public void P12_115_engastada_e_apoiada_com_duas_forcas()
    {
        const double a = L / 3;
        var b = new Beam(L);
        b.Support(b.A, true, true, true);
        b.Support(b.B, false, true, false);
        b.P(a, Pv).P(2 * a, Pv);
        var r = b.Run();
        Check("12.115", "By / P", 2.0 / 3, r.Reaction(2).Fz / Pv);
        Check("12.115", "MA / Pa", 1.0, Math.Abs(r.Reaction(1).My) / (Pv * a));
    }

    /// <summary>Problema 12.117 (p. 804): dois vãos L, P no meio do segundo vão. Ay = 3P/32 para baixo; By = 11P/16; Cy = 13P/32.</summary>
    [Fact]
    public void P12_117_dois_vaos_com_forca_num_vao()
    {
        var m = StructuralModel.Plane();
        var n = new[] { m.AddPlaneNode(1, 0, 0), m.AddPlaneNode(2, L, 0), m.AddPlaneNode(3, 2 * L, 0) };
        var mat = new Material("aço", E, 0, 7.7e7);
        m.AddMember(new Member(1, n[0], n[1], Section.Plane("viga", 1, 1e-4), mat));
        var b2 = m.AddMember(new Member(2, n[1], n[2], Section.Plane("viga", 1, 1e-4), mat));
        m.AddSupport(new Support(n[0], new[] { true, false, true, false, false, false }));
        m.AddSupport(new Support(n[1], new[] { false, false, true, false, false, false }));
        m.AddSupport(new Support(n[2], new[] { false, false, true, false, false, false }));
        var r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new MemberPointLoad(b2, LoadDirection.GlobalZ, -Pv, L / 2)));
        Check("12.117", "Ay / P (para baixo)", -3.0 / 32, r.Reaction(1).Fz / Pv);
        Check("12.117", "By / P", 11.0 / 16, r.Reaction(2).Fz / Pv);
        Check("12.117", "Cy / P", 13.0 / 32, r.Reaction(3).Fz / Pv);
    }

    /// <summary>Problema 12.121 (p. 807): engastada em A, apoiada em B, carga triangular de w0 em A a 0 em B. By = w0L/10; MA = w0L²/15.</summary>
    [Fact]
    public void P12_121_engastada_e_apoiada_com_carga_triangular()
    {
        var b = new Beam(L);
        b.Support(b.A, true, true, true);
        b.Support(b.B, false, true, false);
        b.Linear(Wv, 0);
        var r = b.Run();
        Check("12.121", "By / w0L", 0.1, r.Reaction(2).Fz / (Wv * L));
        Check("12.121", "MA / w0L²", 1.0 / 15, Math.Abs(r.Reaction(1).My) / (Wv * L * L));
    }

    /// <summary>
    /// Problemas 12.126 e 12.127 (p. 811). 12.126: apoio em A que só exerce momento (desliza na vertical), engaste em
    /// B, P no meio: MA = PL/8; MB = 3PL/8; By = P. 12.127: engastada em A, apoiada em B, carga uniforme na metade
    /// junto a A: By = 7wL/128; MA = 9wL²/128.
    /// </summary>
    [Fact]
    public void P12_126_e_12_127()
    {
        var s = new Beam(L);
        s.Support(s.A, true, false, true);
        s.Support(s.B, true, true, true);
        s.P(L / 2, Pv);
        var rs = s.Run();
        Check("12.126", "MA / PL", 1.0 / 8, Math.Abs(rs.Reaction(1).My) / (Pv * L));
        Check("12.126", "MB / PL", 3.0 / 8, Math.Abs(rs.Reaction(2).My) / (Pv * L));
        Check("12.126", "By / P", 1.0, rs.Reaction(2).Fz / Pv);

        var h = new Beam(L);
        h.Support(h.A, true, true, true);
        h.Support(h.B, false, true, false);
        h.W(Wv, 0, L / 2);
        var rh = h.Run();
        Check("12.127", "By / wL", 7.0 / 128, rh.Reaction(2).Fz / (Wv * L));
        Check("12.127", "MA / wL²", 9.0 / 128, Math.Abs(rh.Reaction(1).My) / (Wv * L * L));
    }

    // ------------------------------------------------------------------ capítulo 13: flambagem de colunas

    /// <summary>Carga crítica de uma coluna de barras (16 trechos) com os vínculos da base e do topo.</summary>
    private static double Critical(double length, double inertia, bool baseFixed, bool topFixed, bool topFree)
    {
        var m = StructuralModel.Plane();
        var mat = new Material("aço", E, 0, 7.7e7);
        const int count = 16;
        var nodes = Enumerable.Range(0, count + 1).Select(i => m.AddPlaneNode(i + 1, 0, length * i / count)).ToArray();
        for (var i = 0; i < count; i++)
        {
            m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], Section.Plane("coluna", 1, inertia), mat));
        }

        m.AddSupport(new Support(nodes[0], new[] { true, false, true, false, baseFixed, false }));
        if (!topFree)
        {
            m.AddSupport(new Support(nodes[^1], new[] { true, false, false, false, topFixed, false }));
        }

        return BucklingAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: -1))).Modes[0].Factor;
    }

    /// <summary>
    /// Problemas 13.3, 13.10, 13.11, 13.14, 13.15, 13.18 e 13.19 (p. 820 a 833): carga de Euler π²EI/(KL)² com
    /// E = 200 GPa. 13.3: I = 184.166,7 mm⁴, L = 4 m, biarticulada: 22,72 kN. 13.10 e 13.11: W250 × 67
    /// (Iy = 22,2·10⁶ mm⁴), L = 4,5 m, biarticulada 2164,0 kN e biengastada 8656,0 kN. 13.14 e 13.15: W200 × 100
    /// (Iy = 36,6·10⁶ mm⁴), L = 7,5 m, engastada e articulada 2621,2 kN (com K = 0,7) e engastada e livre 321,1 kN.
    /// 13.18 e 13.19: tubo de 75 mm × 6 mm, L = 3,6 m, biarticulado 118,8 kN e engastado e articulado 242,4 kN (K =
    /// 0,7). Com K = 0,7 a resolução arredonda o valor exato K = 0,6992 (0,2% abaixo da carga exata).
    /// </summary>
    [Fact]
    public void P13_cargas_de_euler()
    {
        var tube = Math.PI / 4 * (Math.Pow(0.0375, 4) - Math.Pow(0.0315, 4));
        foreach (var (name, length, inertia, baseFixed, topFixed, topFree, book, tolerance) in new[]
        {
            ("13.3", 4.0, 184166.667e-12, false, false, false, 22.72065, 0.002),
            ("13.10", 4.5, 22.2e-6, false, false, false, 2164.002, 0.002),
            ("13.11", 4.5, 22.2e-6, true, true, false, 8656.008, 0.003),
            ("13.14", 7.5, 36.6e-6, true, false, false, 2621.152, 0.004),
            ("13.15", 7.5, 36.6e-6, true, false, true, 321.0911, 0.002),
            ("13.18", 3.6, tube, false, false, false, 118.7831, 0.002),
            ("13.19", 3.6, tube, true, false, false, 242.4145, 0.004),
        })
        {
            Check(name, "carga crítica (kN)", book, Critical(length, inertia, baseFixed, topFixed, topFree), tolerance);
        }
    }
    // ------------------------------------------------------------------ capítulo 4: carga axial hiperestática e temperatura

    private static Member Bar(StructuralModel m, int id, Node a, Node b, double area, double e, double alpha = 0) =>
        m.AddMember(new Member(id, a, b, Section.Plane("barra", area, 1e-8), new Material("material", e, 0, e / 2.6, alpha), MemberBehavior.Truss));

    /// <summary>
    /// Problema 4.45 (p. 137): barra rígida de 3 m pendurada em três barras de 2 m e 450 mm² (as das pontas de
    /// alumínio, 70 GPa; a do meio de aço, 200 GPa), carga distribuída w. TCD = 1,7647w e TAB = TEF = 0,6176w.
    /// </summary>
    [Fact]
    public void P4_45_tres_barras_de_suspensao()
    {
        var m = StructuralModel.Plane();
        var bottom = new[] { m.AddPlaneNode(1, 0, 0), m.AddPlaneNode(2, 1.5, 0), m.AddPlaneNode(3, 3, 0) };
        var top = new[] { m.AddPlaneNode(4, 0, 2), m.AddPlaneNode(5, 1.5, 2), m.AddPlaneNode(6, 3, 2) };
        var rigid = Section.Plane("rígida", 10, 10);
        var steel = new Material("aço", 200e6, 0, 77e6);
        var b1 = m.AddMember(new Member(1, bottom[0], bottom[1], rigid, steel));
        var b2 = m.AddMember(new Member(2, bottom[1], bottom[2], rigid, steel));
        var ab = Bar(m, 3, bottom[0], top[0], 450e-6, 70e6);
        var cd = Bar(m, 4, bottom[1], top[1], 450e-6, 200e6);
        foreach (var t in top)
        {
            m.AddSupport(new Support(t, new[] { true, false, true, false, false, false }));
        }

        m.AddSupport(new Support(bottom[1], new[] { true, false, false, false, false, false }));
        Bar(m, 5, bottom[2], top[2], 450e-6, 70e6);
        var r = LinearStaticAnalysis.Run(m, new LoadCase("w")
            .Add(new MemberUniformLoad(b1, LoadDirection.GlobalZ, -1)).Add(new MemberUniformLoad(b2, LoadDirection.GlobalZ, -1)));
        Check("4.45", "TCD / w", 1.7647, r.InternalForcesAt(cd.Id, 1).N, 0.001);
        Check("4.45", "TAB / w", 0.617645, r.InternalForcesAt(ab.Id, 1).N, 0.001);
    }

    /// <summary>Problema 4.65 (p. 147): roda de aro rígido com três raios iguais de 0,4 m a 120° e 18 kN no cubo: FAB = 12 kN (tração) e FAC = FAD = 6 kN (compressão).</summary>
    [Fact]
    public void P4_65_raios_de_roda()
    {
        var m = StructuralModel.Plane();
        var hub = m.AddPlaneNode(1, 0, 0);
        var b = m.AddPlaneNode(2, 0, 0.4);
        var c = m.AddPlaneNode(3, -0.4 * Math.Cos(Math.PI / 6), -0.2);
        var d = m.AddPlaneNode(4, 0.4 * Math.Cos(Math.PI / 6), -0.2);
        var ab = Bar(m, 1, hub, b, 1e-4, 200e6);
        var ac = Bar(m, 2, hub, c, 1e-4, 200e6);
        Bar(m, 3, hub, d, 1e-4, 200e6);
        foreach (var n in new[] { b, c, d })
        {
            m.AddSupport(new Support(n, new[] { true, false, true, false, false, false }));
        }

        var r = LinearStaticAnalysis.Run(m, new LoadCase("F").Add(new NodalLoad(hub, Fz: -18)));
        Check("4.65", "FAB (kN, tração)", 12, r.InternalForcesAt(ab.Id, 0.1).N);
        Check("4.65", "FAC (kN, compressão)", -6, r.InternalForcesAt(ac.Id, 0.1).N);
    }

    /// <summary>Problema 4.66 (p. 147): poste de alumínio de 50 mm (68,9 GPa) preso em A e B, 0,25 m de cada lado de um colar em C sobre mola de 200 MN/m; P = 40 kN no colar: FA = FB = 16,9 kN.</summary>
    [Fact]
    public void P4_66_poste_com_mola()
    {
        var m = StructuralModel.Plane();
        var a = m.AddPlaneNode(1, 0, 0.5);
        var c = m.AddPlaneNode(2, 0, 0.25);
        var b = m.AddPlaneNode(3, 0, 0);
        var area = Math.PI * 0.025 * 0.025;
        var upper = Bar(m, 1, a, c, area, 68.9e6);
        Bar(m, 2, c, b, area, 68.9e6);
        m.AddSupport(new Support(a, new[] { true, false, true, false, false, false }));
        m.AddSupport(new Support(b, new[] { true, false, true, false, false, false }));
        m.AddSupport(new Support(c, new[] { true, false, false, false, false, false }, new[] { 0, 0, 200e3, 0, 0, 0.0 }));
        var r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(c, Fz: -40)));
        Check("4.66", "FA (kN)", 16.9, Math.Abs(r.InternalForcesAt(upper.Id, 0.1).N), 0.003);
        Check("4.66", "FB (kN)", 16.9, Math.Abs(r.Reaction(3).Fz), 0.003);
    }

    /// <summary>
    /// Problemas 4.76 e 4.77 (p. 153). 4.76: trilho de 12 m e 3200 mm² com as pontas encostadas a 30 °C, aquecido a
    /// 40 °C entre apoios fixos: F = αEAΔT = 76,80 kN. 4.77: hastes de alumínio (200 mm, 70 GPa, 24·10⁻⁶/°C) e cobre
    /// (100 mm, 126 GPa, 17·10⁻⁶/°C), 30 mm de diâmetro, entre paredes, com folga de 0,2 mm a 15 °C; a 95 °C:
    /// F = 61,88 kN (a resolução usa os comprimentos já alongados pela temperatura; com os comprimentos iniciais,
    /// 61,96 kN). A folga entra como falta de ajuste (encurtamento imposto de 0,2 mm).
    /// </summary>
    [Fact]
    public void P4_76_e_4_77_temperatura_entre_paredes()
    {
        var rail = StructuralModel.Plane();
        var r1 = rail.AddPlaneNode(1, 0, 0);
        var r2 = rail.AddPlaneNode(2, 12, 0);
        var bar = Bar(rail, 1, r1, r2, 3.2e-3, 200e6, 12e-6);
        rail.AddSupport(new Support(r1, new[] { true, false, true, false, false, false }));
        rail.AddSupport(new Support(r2, new[] { true, false, true, false, false, false }));
        var rr = LinearStaticAnalysis.Run(rail, new LoadCase("T").Add(new MemberTemperatureLoad(bar, 10)));
        Check("4.76", "força no trilho (kN)", 76.80, -rr.InternalForcesAt(bar.Id, 6).N);

        var m = StructuralModel.Plane();
        var a = m.AddPlaneNode(1, 0, 0);
        var j = m.AddPlaneNode(2, 0.1, 0);
        var b = m.AddPlaneNode(3, 0.3, 0);
        var area = Math.PI * 0.015 * 0.015;
        var copper = Bar(m, 1, a, j, area, 126e6, 17e-6);
        var aluminium = Bar(m, 2, j, b, area, 70e6, 24e-6);
        m.AddSupport(new Support(a, new[] { true, false, true, false, false, false }));
        m.AddSupport(new Support(b, new[] { true, false, true, false, false, false }));
        m.AddSupport(new Support(j, new[] { false, false, true, false, false, false }));
        var r = LinearStaticAnalysis.Run(m, new LoadCase("T")
            .Add(new MemberTemperatureLoad(copper, 80)).Add(new MemberTemperatureLoad(aluminium, 80))
            .Add(new MemberElongation(aluminium, -0.2e-3)));
        var force = -r.InternalForcesAt(aluminium.Id, 0.1).N;
        Check("4.77", "força nas hastes (kN), resolução", 61.88, force, 0.002);
        Check("4.77", "tensão no alumínio (MPa)", 87.54, force / area / 1000, 0.002);
    }
}
