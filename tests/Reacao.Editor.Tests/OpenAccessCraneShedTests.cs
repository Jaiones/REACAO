using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Galpão de acesso aberto com duas pontes rolantes de 12 t refeito no Reação: E. C. Gomes, "Dimensionamento de um
/// edifício industrial em aço conforme NBR8800", monografia de especialização, UFMG, 2017 (repositorio.ufmg.br), figuras 14
/// a 25 e reações do anexo 10.1 (STRAP). Duas naves de 16 m, 8 eixos a cada 6 m. Diferenças aceitas e a causa de cada uma:
/// seção "Segunda rodada de projetos de acesso aberto" de docs/validacao.md.
/// </summary>
public sealed class OpenAccessCraneShedTests
{
    // Reações publicadas, colunas A1 a A8, B1 a B8 e C1 a C8: F_z (kN), M_x (kN·m) e a maior diferença aceita de cada uma.
    private static readonly Dictionary<string, (double[] Fz, double[] Mx, double TolFz, double TolMx)> Published = new()
    {
        ["SC"] = (
            [7.2, 10.8, 12.0, 12.0, 12.0, 12.0, 10.8, 7.2, 12.6, 25.7, 25.5, 25.5, 25.5, 25.5, 25.7, 12.6, 7.2, 10.8, 12.0, 12.0, 12.0, 12.0, 10.8, 7.2],
            [28.7, 34.4, 42.1, 42.7, 42.7, 42.1, 34.4, 28.7, 0, 0, 0, 0, 0, 0, 0, 0, -28.7, -34.4, -42.1, -42.7, -42.7, -42.1, -34.4, -28.7], 0.1, 0.7),
        ["VX+"] = (
            [-15.7, -20.0, -22.5, -55.8, 10.8, -22.5, -22.2, -13.4, -34.1, -39.4, -46.4, -151.9, 59.1, -46.4, -52.9, -20.7, -15.7, -20.0, -22.5, -55.8, 10.8, -22.5, -22.2, -13.4],
            [-30.8, -10.3, -25.9, -28.4, -25.6, -25.9, -24.0, -17.1, 0, 0, 0, 0, 0, 0, 0, 0, 30.8, 10.3, 25.9, 28.4, 25.5, 25.9, 24.0, 17.1], 6, 2.9),
        ["VY+"] = (
            [-4.8, -7.5, -7.7, -7.7, -7.7, -7.7, -7.5, -4.8, -15.8, -33.1, -30.9, -30.9, -30.9, -30.9, -33.1, -15.8, -16.4, -22.0, -24.3, -24.3, -24.3, -24.3, -22.0, -16.4],
            [12.1, 15.2, 17.4, 16.9, 16.8, 17.4, 15.2, 12.1, 13.7, 10.3, 15.2, 14.6, 14.6, 15.2, 10.3, 13.7, 102.7, 127.7, 145.5, 147.0, 146.9, 145.5, 127.7, 102.7], 0.8, 1.8),
        ["G5 (CASO 1)"] = (
            [210.6, 65.0, 64.1, 208.2, 3.1, 0, -0.2, 0.2, 77.1, 23.3, 23.4, 78.7, -1.6, 0, 0.3, -0.3, -0.2, -0.7, -0.2, 0.9, -1.5, 0, 0.2, -0.2],
            [69.8, 43.9, 26.5, 88.2, 2.3, 0, -1.3, 1.3, 71.3, 57.5, 30.1, 97.1, -0.2, 0, 0.6, -0.6, 23.0, 26.8, 11.6, 37.4, 0.2, 0, -1.4, 1.4], 2.8, 3.5),
        ["G5 (CASO 5)"] = (
            [78.6, 21.0, 23.2, 86.7, -10.3, 0, 0.3, -0.3, 376.8, 117.0, 114.7, 363.9, 15.2, 0, -0.7, 0.7, 62.9, 18.7, 18.9, 67.6, -4.9, 0, 0.3, -0.3],
            [-66.1, -56.2, -28.5, -92.3, -0.8, 0, 2.2, -2.2, -83.8, -65.6, -34.9, -113.4, -0.7, 0, 0.1, -0.1, -34.3, -27.1, -14.3, -47.4, -1.1, 0, -2.0, 2.0], 2.8, 3.5),
        ["G4 (CASO 1)"] = (
            [-0.1, 0.1, 0, -28.6, 28.5, 0, -0.2, 0.2, 0.2, -0.2, 0, -28.7, 28.7, 0, -0.1, 0.1, 0, 0, 0, -0.3, 0.3, 0, 0, 0],
            [-0.2, 0.3, 0, -1.7, 1.9, 0, -0.7, 0.7, 0.9, -0.9, 0, -0.8, 0.7, 0, 1.0, -1.0, 0.5, -0.5, 0, -0.5, 0.4, 0, 0.5, -0.5], 2.2, 2.0),
    };

    [Fact]
    public void Reacoes_dos_24_pilares()
    {
        // O pilar superior fica 0,12 m para fora do eixo do inferior em A e C; a monografia não cota esse desvio.
        double[] yBase = [31.76, 15.88, 0], yTop = [31.88, 15.88, -0.12];
        var m = new StructuralModel();
        var steel = new Material("Aço", 200e6, 0, 200e6 / 2.6);
        Section S(string name, double a, double iy = 0, double iz = 0, double j = 0) => new(name, a * 1e-4, iy * 1e-8, iz * 1e-8, j * 1e-8);
        var lower = new[] { S("Inferior A", 91.4, 83788, 6874, 20), S("Inferior B", 91.4, 113493, 6874, 20), S("Inferior A", 91.4, 83788, 6874, 20) };
        var upper = S("W 360 x 44", 57.7, 12258, 818, 16);
        var rigid = S("Rígida", 5000, 1e6, 1e6, 1e6);
        var (strut, x127, x102, x64) = (S("2Ue 150", 19.6), S("L 127", 23.3), S("L 102", 12.5), S("L 64", 5.8));

        var (nodes, members) = (0, 0);
        Node N(double x, double y, double z) => m.AddNode(++nodes, x, y, z);
        Member Bar(Node a, Node b, Section s, double roll = 0) => m.AddMember(new Member(++members, a, b, s, steel) { RollAngle = roll });
        void Tie(Node a, Node b, Section s) => m.AddMember(new Member(++members, a, b, s, steel, MemberBehavior.Truss));

        var (foot, step, crane) = (new Node[3, 8], new Node[3, 8], new Node[3, 8]);
        var roof = new Node[9, 8]; // 0, 4 e 8: topo dos pilares; 2 e 6: cumeeiras
        var column = new Member[3, 8][];
        var rafter = new Member[8, 8];
        for (var f = 0; f < 8; f++)
        {
            var x = 6.0 * f;
            for (var c = 0; c < 3; c++)
            {
                foot[c, f] = N(x, yBase[c], 0);
                step[c, f] = N(x, yBase[c], 7.2);
                var start = c == 1 ? step[c, f] : N(x, yTop[c], 7.2);
                crane[c, f] = N(x, yTop[c], 7.87);
                roof[4 * c, f] = N(x, yTop[c], 9.8);
                column[c, f] = [Bar(foot[c, f], step[c, f], lower[c], Math.PI / 2), Bar(start, crane[c, f], upper, Math.PI / 2), Bar(crane[c, f], roof[4 * c, f], upper, Math.PI / 2)];
                if (c != 1)
                    Bar(step[c, f], start, rigid);
                m.AddSupport(new Support(foot[c, f], [true, true, true, true, false, true]));
            }

            for (var i = 0; i < 9; i++)
                roof[i, f] ??= N(x, yTop[i / 4] + (yTop[i / 4 + 1] - yTop[i / 4]) * (i % 4) / 4, i % 4 == 2 ? 11.8 : 10.8);
            for (var i = 0; i < 8; i++)
                rafter[i, f] = Bar(roof[i, f], roof[i + 1, f], upper);
        }

        for (var f = 0; f < 7; f++)
        {
            for (var i = 0; i < 9; i++)
                Tie(roof[i, f], roof[i, f + 1], strut);
            for (var c = 0; c < 3; c++)
                Tie(step[c, f], step[c, f + 1], strut);
            for (var i = 0; i < 8 && f is 0 or 6; i++)
            {
                Tie(roof[i, f], roof[i + 1, f + 1], x64);
                Tie(roof[i + 1, f], roof[i, f + 1], x64);
            }
        }

        for (var c = 0; c < 3; c++)
        {
            Tie(foot[c, 3], step[c, 4], x127);
            Tie(foot[c, 4], step[c, 3], x127);
            Tie(step[c, 3], roof[4 * c, 4], x102);
            Tie(step[c, 4], roof[4 * c, 3], x102);
        }

        LoadCase Case(string name) => m.AddLoadCase(new LoadCase(name));
        void Column(LoadCase k, int c, int f, LoadDirection d, double q)
        {
            foreach (var part in column[c, f])
                k.Add(new MemberUniformLoad(part, d, q));
        }

        void Roof(LoadCase k, int f, params double[] q) // uma carga por água
        {
            for (var i = 0; i < 8; i++)
                k.Add(new MemberUniformLoad(rafter[i, f], LoadDirection.GlobalZ, q[i / 2]));
        }

        var (live, wx, wy) = (Case("SC"), Case("VX+"), Case("VY+"));
        for (var f = 0; f < 8; f++)
        {
            var end = f is 0 or 7;
            var q = end ? 0.75 : 1.5;
            Roof(live, f, -q, -q, -q, -q);

            q = end ? 1.62 : 2.77;
            Roof(wx, f, q, q, q, q);
            q = end ? 1.49 : 2.55;
            Column(wx, 0, f, LoadDirection.GlobalY, q);
            Column(wx, 2, f, LoadDirection.GlobalY, -q);

            Roof(wy, f, end ? [0.61, 0.81, 1.21, 1.82] : [1.04, 1.39, 2.08, 3.12]);
            Column(wy, 2, f, LoadDirection.GlobalY, end ? 1.3 : 2.23);
            Column(wy, 0, f, LoadDirection.GlobalY, end ? 0.74 : 1.27);
            foreach (var ridge in new[] { 2, 6 })
                wy.Add(new NodalLoad(roof[ridge, f], Fy: end ? 1.1 : 1.9));
            if (!end)
                continue;

            // Oitões: nos pilares e nos nós da tesoura.
            var (side, middle, node, top) = f == 0 ? (0.93, 1.49, 8.2, 8.9) : (0.53, 0.85, 4.7, 5.1);
            var s = f == 0 ? -1 : 1;
            for (var c = 0; c < 3; c++)
            {
                Column(wx, c, f, LoadDirection.GlobalX, c == 1 ? middle : side);
                Column(wy, c, f, LoadDirection.GlobalX, s * (c == 1 ? 1.7 : 1.06));
            }

            foreach (var i in new[] { 1, 2, 3, 5, 6, 7 })
            {
                wx.Add(new NodalLoad(roof[i, f], Fx: i % 4 == 2 ? top : node));
                wy.Add(new NodalLoad(roof[i, f], Fx: s * (i % 4 == 2 ? 10.2 : 9.3)));
            }
        }

        // Pontes: vertical no eixo do trilho (y), horizontal na mesa superior da viga de rolamento.
        void Wheel(LoadCase k, int c, int f, double p, double y) => k.Add(new NodalLoad(step[c, f], Fz: -p, Mx: -(y - yBase[c]) * p));
        double[] max = [211, 64, 64, 211], min = [76.8, 23.3, 23.3, 76.8], lateral = [18.4, 5.6, 5.6, 18.4], second = [169, 51, 51, 169], secondMin = [61.5, 18.5, 18.5, 61.5];
        var (one, both, braking) = (Case("G5 (CASO 1)"), Case("G5 (CASO 5)"), Case("G4 (CASO 1)"));
        for (var f = 0; f < 4; f++)
        {
            Wheel(one, 0, f, max[f], 31.40);
            Wheel(one, 1, f, min[f], 16.23);
            Wheel(both, 0, f, min[f], 31.40);
            Wheel(both, 1, f, max[f], 16.23);
            Wheel(both, 1, f, second[f], 15.53);
            Wheel(both, 2, f, secondMin[f], 0.36);
            foreach (var c in new[] { 0, 1 })
            {
                one.Add(new NodalLoad(crane[c, f], Fy: lateral[f]));
                both.Add(new NodalLoad(crane[c, f], Fy: -lateral[f]));
            }
        }

        foreach (var c in new[] { 0, 1 })
            braking.Add(new NodalLoad(crane[c, 0], Fx: 22, Mz: -22 * (c == 0 ? 31.40 - yTop[0] : 0.35)));

        m.AddCombination(new LoadCombination("SC", [(live, 1.0)]));
        foreach (var k in m.LoadCases)
        {
            var (fz, mx, tolFz, tolMx) = Published[k.Name];
            var r = LinearStaticAnalysis.Run(m, k);
            for (var i = 0; i < 24; i++)
            {
                var a = r.Reaction(foot[i / 8, i % 8].Id);
                Assert.True(Math.Abs(a.Fz - fz[i]) < tolFz && Math.Abs(a.Mx - mx[i]) < tolMx,
                    $"{k.Name}, pilar {"ABC"[i / 8]}{i % 8 + 1}: Fz {a.Fz:0.0} e Mx {a.Mx:0.0}, publicado {fz[i]:0.0} e {mx[i]:0.0}");
            }
        }
    }

    [Theory]
    // Pilar superior A: L_b 2,6 m, K_x 1,3, C_b 1,43. No STRAP a mesa governa: 245,98 kN·m e interação 0,40.
    [InlineData(2.6, 1.3, 1.43, 50.03, 92.97, 1231.14, 245.98, 0.40, 223.1, 0.437)]
    // Pilar superior B, C_b 1,11.
    [InlineData(2.6, 1.3, 1.11, 22.2, 56.32, 1231.14, 238.54, 0.25, 217.1, 0.268)]
    // Tesoura, L_b 4,16 m e C_b 2,03. O STRAP usa KL/r 113, e o catálogo dá 110: 5 % na compressão.
    [InlineData(4.16, 1.0, 2.03, 30.66, 122.24, 707.47, 245.98, 0.54, 203.4, 0.622)]
    public void Perfil_W_360_x_44(double length, double kx, double cb, double axial, double moment, double nRd, double mRd2008, double interaction2008,
        double mRd2024, double interaction2024)
    {
        var r = Check(length, kx, cb, axial, moment);
        Assert.Equal(457.06, Of(r, "nbr8800.cortante.alma").Trail.Value, 0.01);
        var compression = Of(r, "nbr8800.compressao").Trail.Value;
        Assert.Equal(1, compression / nRd, 0.05);

        // Na NBR 8800:2008 o C_b multiplica o momento da FLT inteiro; na de 2024 ele entra em λ_r e em M_cr (D.2.8-a), e entre
        // λ_p e λ_r o ganho é bem menor. Com a regra de 2008 o Reação repete a fonte; com a atual o momento cai até 17 %.
        var uniform = Of(Check(length, kx, 1, axial, moment), "nbr8800.flexao.x").Trail;
        var old = Math.Min(uniform.Steps.Single(s => s.Id == "nbr8800.flexao.flm").Value, cb * uniform.Value);
        Assert.Equal(1, old / mRd2008, 0.032);
        Assert.Equal(interaction2008, axial / compression / 2 + moment / old, 0.026);
        Assert.Equal(mRd2024, Of(r, "nbr8800.flexao.x").Trail.Value, 0.1);
        Assert.Equal(interaction2024, Of(r, "nbr8800.interacao").Utilization, 0.001);
    }

    private static MemberCheck Of(MemberCheckResult r, string id) => r.Checks.Single(c => c.Id == id);

    private static MemberCheckResult Check(double length, double kx, double cb, double axial, double moment)
    {
        var brace = new FlangeBracing { UnbracedLength = length };
        var design = new MemberDesign
        {
            Role = MemberRole.Column,
            BucklingY = BucklingAxis.WithLength(kx * length),
            BucklingZ = BucklingAxis.WithLength(length),
            LateralBuckling = new LateralBuckling { Top = brace, Bottom = brace, Cb = cb },
        };
        var m = StructuralModel.Plane();
        var steel = new Material("A572 Gr. 50", 200e6, 0, 200e6 / 2.6) { Fy = 345_000, Fu = 450_000, Kind = MaterialKind.Steel };
        var (a, b) = (m.AddPlaneNode(1, 0, 0), m.AddPlaneNode(2, length, 0));
        m.AddSupport(Support.Pinned(a));
        m.AddSupport(new Support(b, [false, true, true, true, false, true]));
        m.AddMember(new Member(1, a, b, ProfileCatalogs.FindAll("W 360 x 44,6").First().ToCoreSection(), steel) { Design = design });
        var c = m.AddLoadCase(new LoadCase("C"));
        c.Add(new NodalLoad(b, Fx: -axial, My: moment));
        m.AddCombination(new LoadCombination("ELU", [(c, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        var token = TestContext.Current.CancellationToken;
        return new SteelMemberDesigner().Check(m, new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(m), 0, token)), cancellationToken: token).Single();
    }
}
