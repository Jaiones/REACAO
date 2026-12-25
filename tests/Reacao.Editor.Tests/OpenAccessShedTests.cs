using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Galpão completo de acesso aberto refeito no Reação: J. M. Maia, "Dimensionamento da estrutura principal de um galpão
/// utilizando perfis de aço formados a frio", monografia de especialização, UFMG (repositorio.ufmg.br). Pórtico
/// biarticulado de 15 m, pilar de 6 m, cumeeira a 7,322 m, dois Ue em caixão, NBR 14762:2010. Diferenças aceitas e a
/// causa de cada uma: seção "Projetos completos de acesso aberto" de docs/validacao.md.
/// </summary>
public sealed class OpenAccessShedTests : IDisposable
{
    private static readonly (double Bw, double Bf, double D, double T)[] Sizes = [(250, 85, 25, 2.25), (300, 85, 20, 3), (375, 100, 38, 3.75)];

    public OpenAccessShedTests() => UserProfileRegistry.Shared.Set([.. Sizes.Select(q => new UserProfile(Name(q), "UE-dobrado",
        new Dictionary<string, double> { ["bw"] = q.Bw, ["bf"] = q.Bf, ["D"] = q.D, ["t"] = q.T, ["ri"] = q.T }))]);

    public void Dispose() => UserProfileRegistry.Shared.Set([]);

    private static string Name((double Bw, double Bf, double D, double T) q) => FormattableString.Invariant($"Ue {q.Bw} x {q.Bf} x {q.D} x {q.T}");

    private static Section Box(int size) => CompositeReferences.ToSection(new CompositeSection(UserProfileRegistry.Shared.Find(Name(Sizes[size]))!,
        CompositeArrangement.DoubleBox, CompositeConnection.Welded, new CompositeData()));

    // Barras 1-2 pilar AB, 3 viga BC, 4 viga CD, 5-6 pilar DE; nós 3 = B, 4 = C, 5 = D. "nt" = topo D travado na horizontal;
    // sway = só essa força em D. FD1 a FD3 são as combinações últimas da monografia; 4 e 5, as de serviço (item 14).
    private static StructuralModel Frame(int column, int beam, double e, int load, bool nt = false, double? sway = null)
    {
        var m = new StructuralModel();
        var steel = new Material("Aço fy 350", e, 78.5, e / 2.6) { Fy = 350_000, Fu = 500_000, Kind = MaterialKind.Steel };
        double[][] at = [[0, 0], [0, 3], [0, 6], [7.5, 7.322], [15, 6], [15, 3], [15, 0]];
        var n = at.Select((p, i) => m.AddNode(i + 1, p[0], 0, p[1])).ToArray();
        for (var i = 0; i < 7; i++)
            m.AddSupport(new Support(n[i], [i is 0 or 6 || (nt && i == 4), true, i is 0 or 6, true, false, true]));
        var b = Enumerable.Range(0, 6).Select(i => new Member(i + 1, n[i], n[i + 1], Box(i is 2 or 3 ? beam : column), steel)
            { Design = new MemberDesign { Role = i is 2 or 3 ? MemberRole.Beam : MemberRole.Column } }).ToArray();
        foreach (var q in b)
            m.AddMember(q);
        m.SetPiece(new MemberPiece("Pilar A-B", [1, 2]));
        m.SetPiece(new MemberPiece("Pilar D-E", [5, 6]));
        var c = m.AddLoadCase(new LoadCase("FD"));
        void Load(double[] x, double left, double right)
        {
            for (var i = 0; i < 6; i++)
                if (x[i] != 0)
                    c.Add(new MemberUniformLoad(b[i], LoadDirection.GlobalX, x[i]));
            c.Add(new MemberUniformLoad(b[2], LoadDirection.GlobalZ, left));
            c.Add(new MemberUniformLoad(b[3], LoadDirection.GlobalZ, right));
        }

        if (sway is { } h)
            c.Add(new NodalLoad(n[4], Fx: h));
        else
        {
            if (load <= 3)
                c.Add(new NodalLoad(n[2], Fx: 0.25));
            switch (load)
            {
                case 1: Load([0, 0, 0, 0, 0, 0], -5.63, -5.63); break;
                case 2: Load([4.41, 5.38, -0.84, 0.84, 5.38, 4.41], 2.61, 2.61); break;
                case 3: Load([2.21, 2.55, -1.18, 0.50, 3.77, 3.09], 4.74, 0.48); break;
                case 4: Load([0, 0, 0, 0, 0, 0], -3.6, -3.6); break;
                case 5: Load([0.48, 0.55, -0.28, 0.12, 0.81, 0.67], 1.59, 0.68); break;
            }
        }

        m.AddCombination(new LoadCombination("ELU", [(c, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        return m;
    }

    private static AnalysisResult Linear(StructuralModel m) => LinearStaticAnalysis.Run(m, m.LoadCases[0]);

    [Fact]
    public void Propriedades_do_caixao_batem_com_a_monografia()
    {
        // Iy total e A (Anexos II a V): a monografia usa cantos vivos; o Reação arredonda (NBR 6355), daí até 0,25 %.
        double[][] expected = [[20.48, 1947.19, 951.94], [29.42, 3817.32, double.NaN], [46.98, 9471.42, 3117.72]];
        for (var i = 0; i < 3; i++)
        {
            var s = Box(i);
            Assert.Equal(1, s.Area * 1e4 / expected[i][0], 3e-4);
            Assert.Equal(1, s.InertiaY * 1e8 / expected[i][1], 2.5e-3);
            if (!double.IsNaN(expected[i][2]))
                Assert.Equal(1, s.InertiaZ * 1e8 / expected[i][2], 5e-4);
        }
    }

    [Theory]
    // Combinação; reação do travamento em D; momentos nt em B, C e D (kN·m, 1ª iteração, Anexo I).
    [InlineData(1, 2.56, -75.92, 74.71, -62.10)]
    [InlineData(2, 34.25, 29.29, -45.74, 48.35)]
    [InlineData(3, 12.82, 35.49, -35.04, 32.78)]
    public void Primeira_ordem_da_primeira_iteracao(int load, double reaction, double mb, double mc, double md)
    {
        var r = Linear(Frame(0, 1, 160e6, load, nt: true));
        Assert.Equal(reaction, -r.Reaction(5).Fx, 0.01);
        Assert.Equal(mb, r.InternalForcesAt(3, 0).My, 0.05);
        Assert.Equal(mc, r.InternalForcesAt(4, 0).My, 0.05);
        Assert.Equal(md, r.InternalForcesAt(5, 0).My, 0.05);
    }

    [Fact]
    public void Segunda_iteracao_a_monografia_reaproveita_a_reacao_da_primeira()
    {
        // Perfil novo nas cinco barras: a estrutura nt confere com a Tabela do Anexo II (87,90; 60,52; 73,22 em FD1).
        var nt = Linear(Frame(2, 2, 160e6, 1, nt: true));
        Assert.Equal(-87.90, nt.InternalForcesAt(3, 0).My, 0.05);
        Assert.Equal(60.52, nt.InternalForcesAt(4, 0).My, 0.05);
        Assert.Equal(-73.22, nt.InternalForcesAt(5, 0).My, 0.05);
        // Em FD2 a reação do perfil novo é 32,93 kN; a monografia aplica na estrutura lt os 34,25 kN do perfil anterior e
        // chega a 94,06 e -111,44 kN·m. Com a mesma força o Reação dá os mesmos momentos (4 % a mais que o certo).
        Assert.Equal(32.93, -Linear(Frame(2, 2, 160e6, 2, nt: true)).Reaction(5).Fx, 0.01);
        var lt = Linear(Frame(2, 2, 160e6, 2, sway: 34.25));
        Assert.Equal(94.06, lt.InternalForcesAt(3, 0).My, 0.05);
        Assert.Equal(-111.44, lt.InternalForcesAt(5, 0).My, 0.05);
    }

    [Fact]
    public void Segunda_ordem_com_succao_alivia_o_momento()
    {
        // FD2 é sucção: os pilares ficam tracionados. O MAES da monografia amplifica (B2 = 1,046, 138,33 kN·m em B) tomando
        // a tração como compressão; o P-Delta reduz o momento abaixo do linear, então a diferença é a favor da segurança.
        var m = Frame(2, 2, 160e6, 2);
        var linear = Linear(m).InternalForcesAt(3, 0).My;
        var second = PDeltaAnalysis.Run(m, m.LoadCases[0]);
        Assert.True(second.InternalForcesAt(1, 0).N > 0);
        Assert.Equal(125.99, second.InternalForcesAt(3, 0).My, 0.1);
        Assert.InRange(linear, 129.5, 130.5);
        var g = Frame(2, 2, 160e6, 1);
        // FD1 (gravidade): 81,97 e 83,90 kN·m em B e D na monografia, 81,0 e 82,6 aqui.
        var gravity = PDeltaAnalysis.Run(g, g.LoadCases[0]);
        Assert.Equal(1, gravity.InternalForcesAt(3, 0).My / -81.97, 0.02);
        Assert.Equal(1, gravity.InternalForcesAt(5, 0).My / -83.90, 0.02);
    }

    [Fact]
    public void Deslocamentos_de_servico()
    {
        // Item 14: 39,46 mm na cumeeira e 12,83 mm no topo do pilar.
        Assert.Equal(39.46, -Linear(Frame(2, 2, 200e6, 4)).Displacement(4).Uz * 1000, 0.12);
        Assert.Equal(12.83, Linear(Frame(2, 2, 200e6, 5)).Displacement(3).Ux * 1000, 0.05);
    }

    [Fact]
    public void Resistencias_do_caixao_soldado()
    {
        var m = Frame(2, 2, 200e6, 1);
        var forces = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(m), 0, TestContext.Current.CancellationToken));
        var checks = new SteelMemberDesigner().Check(m, forces, cancellationToken: TestContext.Current.CancellationToken).Single(r => r.MemberId == 2);
        MemberCheck Of(string id) => checks.Checks.Single(c => c.Id == id);
        // Caixão com solda contínua: sem modo distorcional (os enrijecedores se prendem um no outro).
        Assert.DoesNotContain(checks.Checks, c => c.Id == "nbr14762.distorcional");
        // Os valores são de uma peça; a monografia dá os do conjunto (Anexos IV e V). M_Rd 146,26 kN·m com cantos vivos.
        Assert.Equal(1, 2 * Of("nbr14762.flexao.x").Trail.Value / 146.26, 0.003);
        // Cortante: a monografia conta uma alma das duas (120,52 kN); por alma o valor é o mesmo.
        Assert.Equal(120.52, Of("nbr14762.cortante").Trail.Value, 0.01);
        var compression = Of("nbr14762.compressao").Trail;
        double Symbol(string step, string name) => compression.Steps.Single(s => s.Id == step).Symbols.Single(s => s.Name == name).Value;
        Assert.Equal(0.669, compression.Symbols.Single(s => s.Name == "χ").Value, 5e-4);
        Assert.Equal(5.79, Symbol("nbr14762.compressao.aef", "k_ℓ"), 5e-3);
        // A planilha da monografia tem N_ℓ = 78,30 kN por perfil: 245,99 / π, isto é, π no lugar de π² na fórmula de
        // 9.7.2. Por isso o N_c,Rd dela é 391,25 kN e o do Reação 592 kN (33 % a favor da segurança na monografia).
        Assert.Equal(78.30, Symbol("nbr14762.compressao.aef", "N_ℓ") / Math.PI, 0.01);
        Assert.Equal(592.0, 2 * compression.Value, 0.5);
    }
}
