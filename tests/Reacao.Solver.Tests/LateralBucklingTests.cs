using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Flambagem lateral com torção contra as soluções clássicas de Timoshenko e Gere, Theory of Elastic Stability,
/// 2ª ed., cap. 6: momento uniforme (seção I com empenamento) e, para seção retangular estreita (Cw = 0), carga no
/// meio do vão, carga distribuída e balanço.
/// </summary>
public class LateralBucklingTests
{
    private readonly ITestOutputHelper _out;

    public LateralBucklingTests(ITestOutputHelper output) => _out = output;

    private const double E = 200e6, G = 77e6;

    private static (StructuralModel Model, Member[] Members, Node[] Nodes) Beam(double length, Section section, int members = 2)
    {
        var model = new StructuralModel();
        var mat = new Material("aço", E, 0, G);
        var nodes = Enumerable.Range(0, members + 1).Select(i => model.AddNode(i + 1, length * i / members, 0, 0)).ToArray();
        var list = Enumerable.Range(0, members).Select(i => model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, mat))).ToArray();
        return (model, list, nodes);
    }

    private static void SimpleSupports(StructuralModel model, Node[] nodes)
    {
        model.AddSupport(new Support(nodes[0], new[] { true, true, true, true, false, false }));
        model.AddSupport(new Support(nodes[^1], new[] { false, true, true, false, false, false }));
    }

    /// <summary>
    /// Momento uniforme em viga com apoios de garfo: Mcr = (π/L)·√(E·Iz·G·J)·√(1 + π²·E·Cw/(G·J·L²))
    /// (Timoshenko e Gere, eq. 6-12 a 6-14). Perfil I com Iz, J e Cw de um W360×44 aproximado.
    /// </summary>
    [Fact]
    public void Momento_uniforme_com_empenamento()
    {
        const double length = 6, iz = 8.18e-6, j = 1.6e-7, cw = 2.4e-7;
        var section = new Section("I", 5.7e-3, 1.22e-4, iz, j, WarpingConstant: cw);
        var (model, members, nodes) = Beam(length, section);
        SimpleSupports(model, nodes);
        var lc = new LoadCase("M").Add(new NodalLoad(nodes[0], My: 1)).Add(new NodalLoad(nodes[^1], My: -1));
        var r = LinearStaticAnalysis.Run(model, lc);
        var lb = LateralBucklingAnalysis.Run(members, r);
        var expected = Math.PI / length * Math.Sqrt(E * iz * G * j) * Math.Sqrt(1 + Math.PI * Math.PI * E * cw / (G * j * length * length));
        _out.WriteLine($"Mcr = {lb.CriticalMoment:F3} (teoria {expected:F3})");
        Near(expected, lb.CriticalMoment, relative: 1e-5);
        Near(expected, lb.Factor, relative: 1e-5);

        // Contenção lateral e de torção no meio do vão: o comprimento de flambagem cai à metade.
        var braced = LateralBucklingAnalysis.Run(members, r, new LateralBucklingOptions
        {
            Restraints = new[] { new LateralRestraint(0), new LateralRestraint(length / 2), new LateralRestraint(length) },
        });
        var half = length / 2;
        Near(
            Math.PI / half * Math.Sqrt(E * iz * G * j) * Math.Sqrt(1 + Math.PI * Math.PI * E * cw / (G * j * half * half)),
            braced.CriticalMoment,
            relative: 1e-5);

        // Empenamento e rotação lateral impedidos nas pontas: comprimento efetivo L/2 nos dois termos.
        var clamped = LateralBucklingAnalysis.Run(members, r, new LateralBucklingOptions
        {
            Restraints = new[]
            {
                new LateralRestraint(0, Warping: true, LateralRotation: true),
                new LateralRestraint(length, Warping: true, LateralRotation: true),
            },
        });
        Near(
            Math.PI / half * Math.Sqrt(E * iz * G * j) * Math.Sqrt(1 + Math.PI * Math.PI * E * cw / (G * j * half * half)),
            clamped.CriticalMoment,
            relative: 1e-4);
    }

    /// <summary>
    /// Seção retangular estreita (Cw = 0), cargas no centro de cisalhamento (Timoshenko e Gere, art. 6.3 a 6.5):
    /// biapoiada com carga no meio, P = 16,94·√(E·Iz·G·J)/L²; com carga distribuída, q·L = 28,3·√(E·Iz·G·J)/L²;
    /// balanço com carga na ponta, P = 4,013·√(E·Iz·G·J)/L²; balanço com carga distribuída, q·L = 12,85·√(…)/L².
    /// </summary>
    [Theory]
    [InlineData("meio", 16.94)]
    [InlineData("distribuída", 28.3)]
    [InlineData("balanço ponta", 4.013)]
    [InlineData("balanço distribuída", 12.85)]
    public void Secao_retangular_estreita(string load, double coefficient)
    {
        const double length = 4, b = 0.02, h = 0.3;
        double iz = h * b * b * b / 12, j = h * b * b * b / 3;
        var section = new Section("retangular", b * h, b * h * h * h / 12, iz, j);
        var (model, members, nodes) = Beam(length, section);
        var cantilever = load.StartsWith("balanço");
        var lc = new LoadCase(load);
        LateralBucklingOptions? options = null;
        if (cantilever)
        {
            model.AddSupport(Support.Fixed(nodes[0]));
            options = new LateralBucklingOptions
            {
                // Engaste: deslocamento, rotação lateral e torção impedidos. Sem Cw não há empenamento a impedir.
                Restraints = new[] { new LateralRestraint(0, LateralRotation: true) },
            };
        }
        else
        {
            SimpleSupports(model, nodes);
        }

        if (load.EndsWith("distribuída"))
        {
            foreach (var m in members)
            {
                lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -1.0 / length));
            }
        }
        else
        {
            lc.Add(new NodalLoad(cantilever ? nodes[^1] : nodes[1], Fz: -1));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        var lb = LateralBucklingAnalysis.Run(members, r, options);
        var expected = coefficient * Math.Sqrt(E * iz * G * j) / (length * length);
        _out.WriteLine($"{load}: carga crítica {lb.Factor:F4} (Timoshenko e Gere {expected:F4}; coeficiente {lb.Factor * length * length / Math.Sqrt(E * iz * G * j):F3})");
        Near(expected, lb.Factor, relative: 3e-3);
    }

    /// <summary>
    /// Altura da carga: a mesma viga com a carga do meio do vão na face de cima flamba com menos carga e, na de
    /// baixo, com mais. Timoshenko e Gere, eq. 6-27: P = 16,94·√(E·Iz·G·J)/L²·(1 − 1,74·a/L·√(E·Iz/(G·J))), aproximação
    /// válida para a pequeno.
    /// </summary>
    [Fact]
    public void Carga_acima_e_abaixo_do_centro_de_cisalhamento()
    {
        const double length = 4, b = 0.02, h = 0.3;
        double iz = h * b * b * b / 12, j = h * b * b * b / 3;
        var section = new Section("retangular", b * h, b * h * h * h / 12, iz, j);
        var (model, members, nodes) = Beam(length, section);
        SimpleSupports(model, nodes);
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(nodes[1], Fz: -1)));
        var centre = LateralBucklingAnalysis.Run(members, r).Factor;
        foreach (var a in new[] { 0.05, -0.05 })
        {
            var lb = LateralBucklingAnalysis.Run(members, r, new LateralBucklingOptions { LoadHeight = a });
            var expected = centre * (1 - 1.74 * a / length * Math.Sqrt(E * iz / (G * j)));
            _out.WriteLine($"a = {a}: {lb.Factor:F4} (aproximação de Timoshenko e Gere {expected:F4}; no centro {centre:F4})");
            Near(expected, lb.Factor, relative: 0.01);
            Assert.True(a > 0 ? lb.Factor < centre : lb.Factor > centre);
        }
    }

    /// <summary>
    /// Viga-coluna com apoios de garfo. Só compressão: a menor entre a carga de Euler em torno de z, Pz = π²·E·Iz/L²,
    /// e a de flambagem por torção, Pφ = (G·J + π²·E·Cw/L²)/r0². Compressão P e momento uniforme M juntos:
    /// M² = r0²·(Pz − P)·(Pφ − P) (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 5 e 6; Trahair,
    /// Flexural-Torsional Buckling of Structures, cap. 11). A tração aumenta o momento crítico.
    /// </summary>
    [Fact]
    public void Viga_coluna_compressao_e_momento()
    {
        const double length = 6, area = 5.7e-3, iy = 1.22e-4, iz = 8.18e-6, j = 1.6e-7, cw = 2.4e-7;
        var section = new Section("I", area, iy, iz, j, WarpingConstant: cw);
        var (model, members, nodes) = Beam(length, section);
        SimpleSupports(model, nodes);
        var r0 = (iy + iz) / area;
        var pz = Math.PI * Math.PI * E * iz / (length * length);
        var pt = (G * j + Math.PI * Math.PI * E * cw / (length * length)) / r0;

        var column = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(nodes[^1], Fx: -1)));
        var axial = LateralBucklingAnalysis.Run(members, column);
        _out.WriteLine($"Pz = {pz:F2}; Pφ = {pt:F2}; crítico {axial.Factor:F2}");
        Near(Math.Min(pz, pt), axial.Factor, relative: 1e-5);

        // P = 0,3·Pz com momento crescente: o fator multiplica os dois.
        const double p0 = 100, m0 = 40;
        var both = LinearStaticAnalysis.Run(model, new LoadCase("P + M")
            .Add(new NodalLoad(nodes[^1], Fx: -p0)).Add(new NodalLoad(nodes[0], My: m0)).Add(new NodalLoad(nodes[^1], My: -m0)));
        var combined = LateralBucklingAnalysis.Run(members, both).Factor;
        // (λ·m0)² = r0·(Pz − λ·p0)·(Pφ − λ·p0): menor raiz positiva.
        double a = m0 * m0 - r0 * p0 * p0, b = r0 * p0 * (pz + pt), c = -r0 * pz * pt;
        var expected = (-b + Math.Sqrt(b * b - 4 * a * c)) / (2 * a);
        Near(expected, combined, relative: 1e-5);
        var alone = LateralBucklingAnalysis.Run(members, both, new LateralBucklingOptions { IncludeAxialForce = false }).Factor;
        Assert.True(combined < alone);

        var tension = LinearStaticAnalysis.Run(model, new LoadCase("T + M")
            .Add(new NodalLoad(nodes[^1], Fx: p0)).Add(new NodalLoad(nodes[0], My: m0)).Add(new NodalLoad(nodes[^1], My: -m0)));
        Assert.True(LateralBucklingAnalysis.Run(members, tension).Factor > alone);
    }

    /// <summary>
    /// Seção monossimétrica com momento uniforme: Mcr = (π²·E·Iz/L²)·[βx/2 ± √((βx/2)² + Cw/Iz + G·J·L²/(π²·E·Iz))]
    /// (Trahair, Flexural-Torsional Buckling of Structures, cap. 5; Galambos, Guide to Stability Design Criteria for
    /// Metal Structures). Com a mesa maior comprimida o momento crítico sobe; com a menor, desce.
    /// </summary>
    [Fact]
    public void Secao_monossimetrica_com_momento_uniforme()
    {
        const double length = 6, iz = 8.18e-6, j = 1.6e-7, cw = 2.4e-7, beta = 0.12;
        var section = new Section("T", 5.7e-3, 1.22e-4, iz, j, WarpingConstant: cw);
        var (model, members, nodes) = Beam(length, section);
        SimpleSupports(model, nodes);
        var pz = Math.PI * Math.PI * E * iz / (length * length);
        var root = Math.Sqrt(beta * beta / 4 + cw / iz + G * j * length * length / (Math.PI * Math.PI * E * iz));
        var options = new LateralBucklingOptions { Monosymmetry = beta };
        // My positivo (traciona a face de baixo) comprime a mesa de cima, a maior.
        var sagging = LinearStaticAnalysis.Run(model, new LoadCase("M+").Add(new NodalLoad(nodes[0], My: 1)).Add(new NodalLoad(nodes[^1], My: -1)));
        var hogging = LinearStaticAnalysis.Run(model, new LoadCase("M−").Add(new NodalLoad(nodes[0], My: -1)).Add(new NodalLoad(nodes[^1], My: 1)));
        var positive = sagging.InternalForcesAt(1, 1).My > 0 ? sagging : hogging;
        var negative = ReferenceEquals(positive, sagging) ? hogging : sagging;
        Near(pz * (beta / 2 + root), LateralBucklingAnalysis.Run(members, positive, options).CriticalMoment, relative: 1e-5);
        Near(pz * (-beta / 2 + root), LateralBucklingAnalysis.Run(members, negative, options).CriticalMoment, relative: 1e-5);
    }
}
