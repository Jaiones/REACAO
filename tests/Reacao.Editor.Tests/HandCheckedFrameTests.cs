using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Validação com contas fechadas (docs/validacao.md), segunda parte: pórtico de concreto de 2 pavimentos com as peças
/// ligadas entre si (4 pilares 30 × 30 engastados em sapatas, vigas 20 × 50, laje de 5 × 4 m em uma direção em cada
/// pavimento). Os momentos nos nós e os deslocamentos laterais são conferidos pelo método dos deslocamentos (Sussekind,
/// Curso de Análise Estrutural, v. 3, Globo, cap. 1; Martha, Análise de Estruturas, 2. ed., Elsevier, 2017, cap. 5),
/// a carga é seguida da laje até a sapata e o γz pelas expressões da ABNT NBR 6118:2023 (itens citados em cada passo).
/// </summary>
public sealed class HandCheckedFrameTests
{
    // Pilares 301–304 (1º andar) e 311–314 (2º); vigas 211/212 e 221/222 no sentido de 5 m, 213/214 e 223/224 no de 4 m
    // (sem carga: a laje vence os 4 m). Vento de 10 kN em cada nó da face x = 0, nos dois pavimentos.
    private static (StructuralModel Model, ResultSet Set) Run(bool wind)
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var col = new RectangleSection(0.30, 0.30).ToCoreSection();
        var bm = new RectangleSection(0.20, 0.50).ToCoreSection();
        var xs = new[] { 0.0, 5.0 };
        var ys = new[] { 0.0, 4.0 };
        Node N(int lvl, int i, int j) => m.Nodes.Single(n => n.Id == 100 * lvl + 2 * j + i + 1);
        for (var l = 0; l <= 2; l++)
            for (var j = 0; j < 2; j++)
                for (var i = 0; i < 2; i++)
                    m.AddNode(100 * l + 2 * j + i + 1, xs[i], ys[j], 3 * l);
        var fid = 1;
        var foundations = new List<Foundation>();
        for (var j = 0; j < 2; j++)
            for (var i = 0; i < 2; i++)
            {
                m.AddSupport(Support.Fixed(N(0, i, j)));
                for (var l = 0; l < 2; l++)
                    m.AddMember(new Member(300 + 10 * l + 2 * j + i + 1, N(l, i, j), N(l + 1, i, j), col, c30) { Design = new MemberDesign { Role = MemberRole.Column } });
                foundations.Add(new Foundation(fid++, FoundationKind.Footing, [new FoundationColumn(2 * j + i + 1, 0.30, 0.30)], 1.2, 1.2, 0.40, 0.05, 25_000) { SoilPressure = 300 });
            }
        m.Foundations = foundations;
        var q = new LoadCase("G");
        for (var l = 1; l <= 2; l++)
        {
            for (var j = 0; j < 2; j++) m.AddMember(new Member(200 + 10 * l + j + 1, N(l, 0, j), N(l, 1, j), bm, c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
            for (var i = 0; i < 2; i++) m.AddMember(new Member(200 + 10 * l + i + 3, N(l, i, 0), N(l, i, 1), bm, c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
            m.SetLoadPanel(new LoadPanel(l, [new Vector3(0, 0, 3 * l), new Vector3(5, 0, 3 * l), new Vector3(5, 4, 3 * l), new Vector3(0, 4, 3 * l)], PanelDistribution.OneWay) { SpanDirection = new Vector3(0, 1, 0) });
            q.Add(new PanelLoad(l, -10));
        }
        m.AddLoadCase(q);
        var terms = new List<(LoadCase, double)> { (q, 1.4) };
        if (wind)
        {
            var w = new LoadCase("V");
            for (var l = 1; l <= 2; l++) for (var j = 0; j < 2; j++) w.Add(new NodalLoad(N(l, 0, j), Fx: 10));
            m.AddLoadCase(w);
            terms.Add((w, 1.4));
        }
        m.AddCombination(new LoadCombination("ELU", terms) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("SERV", [(q, 1.0)]) { Kind = CombinationKind.ServiceRare });
        var document = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        return (ModelBridge.ToModel(document), set);
    }

    private const double Fcd = 30_000 / 1.4, Fyd = 500_000 / 1.15, Sigma = 0.85 * Fcd;

    private static double BeamSteel(double md, double b, double d) => Sigma * b * d * (1 - Math.Sqrt(1 - 2 * md / (Sigma * b * d * d))) / Fyd;

    // Solução de A·x = b por eliminação de Gauss (sistemas de 2 e 4 incógnitas do método dos deslocamentos).
    private static double[] Solve(double[,] a, double[] b)
    {
        var n = b.Length;
        for (var k = 0; k < n; k++)
            for (var i = k + 1; i < n; i++)
            {
                var f = a[i, k] / a[k, k];
                for (var j = k; j < n; j++) a[i, j] -= f * a[k, j];
                b[i] -= f * b[k];
            }
        var x = new double[n];
        for (var i = n - 1; i >= 0; i--)
        {
            var s = b[i];
            for (var j = i + 1; j < n; j++) s -= a[i, j] * x[j];
            x[i] = s / a[i, i];
        }
        return x;
    }

    private static double My(ResultDesignForces f, int member, double x) => f.ForcesAt(member, "ELU", x)!.My;

    [Fact]
    public void Gravity_moments_and_the_load_path_match_the_slope_deflection_method()
    {
        var (model, set) = Run(wind: false);
        var f = new ResultDesignForces(set);
        var e = model.Members.First().Material.ElasticModulus;

        // Laje em uma direção (vão de 4 m): q = 1,4·10 = 14 kN/m² leva 14·4/2 = 28 kN/m a cada viga de 5 m (14.7.6.1).
        // Cada viga entrega 28·5/2 = 70 kN a cada pilar; o pilar de baixo leva os dois pavimentos (140 kN).
        Assert.Equal(70, f.ForcesAt(211, "ELU", 0)!.Vz, 1e-6);
        Assert.Equal(-70, f.ForcesAt(311, "ELU", 1.5)!.N, 1e-6);
        Assert.Equal(-140, f.ForcesAt(301, "ELU", 1.5)!.N, 1e-6);

        // Método dos deslocamentos sem deslocabilidade (carga e pórtico simétricos): kv = 2EIv/L, kp = 2EIp/h e
        // momento de engastamento perfeito F = q·L²/12. Nó 1: (kv + 4kp)·θ1 + kp·θ2 = F; nó 2: kp·θ1 + (kv + 2kp)·θ2 = F.
        double kv = 2 * e * (0.20 * Math.Pow(0.50, 3) / 12) / 5, kp = 2 * e * (Math.Pow(0.30, 4) / 12) / 3, fem = 28 * 25 / 12.0;
        var t = Solve(new[,] { { kv + 4 * kp, kp }, { kp, kv + 2 * kp } }, [fem, fem]);
        double m1 = fem - kv * t[0], m2 = fem - kv * t[1];
        Assert.Equal(-m1, My(f, 211, 0), 0.01 * m1);                     // 44,03 kN·m no apoio do 1º pavimento
        Assert.Equal(-m2, My(f, 221, 0), 0.01 * m2);                     // 34,00 no 2º
        Assert.Equal(28 * 25 / 8.0 - m1, My(f, 211, 2.5), 0.01 * m1);    // 43,47 no vão
        Assert.Equal(28 * 25 / 8.0 - m2, My(f, 221, 2.5), 0.01 * m2);    // 53,50
        // Pilares: as deformações axial e de cortante, que o método clássico despreza, mudam até 2 % nos pilares.
        Assert.Equal(2 * kp * t[0], Math.Abs(My(f, 301, 3)), 0.03 * 2 * kp * t[0]);              // 15,45
        Assert.Equal(kp * t[0], Math.Abs(My(f, 301, 0)), 0.03 * kp * t[0]);                      // 7,72
        Assert.Equal(kp * (2 * t[0] + t[1]), Math.Abs(My(f, 311, 0)), 0.03 * kp * (2 * t[0] + t[1])); // 28,59
        Assert.Equal(m2, Math.Abs(My(f, 311, 3)), 0.01 * m2);
        // Equilíbrio do nó do 1º pavimento: a viga entrega ao pilar de baixo e ao de cima o momento todo.
        Assert.Equal(Math.Abs(My(f, 211, 0)), Math.Abs(My(f, 301, 3)) + Math.Abs(My(f, 311, 0)), 1e-6);

        var checks = new ConcreteMemberDesigner().Check(model, f, cancellationToken: TestContext.Current.CancellationToken);
        Sym2 Of(int id, string check) => new(checks.Single(c => c.MemberId == id).Checks.First(c => c.Id == check));

        // Viga do 1º pavimento: Md = 43,99 kN·m no apoio com Nd = 12,9 kN de tração (o pilar de baixo empurra o nó para
        // fora). Flexo-tração com grande excentricidade: Ms = Md − Nd·(d − h/2) no bloco retangular e As = As(Ms) + Nd/fyd
        // (17.2.2) = 2,447 cm², contra 2,292 sem a tração. x/d = 0,071 ≤ 0,45. Com essa
        // x/d a NBR deixaria reduzir o momento do apoio até δ = 0,75 (14.6.4.3); o programa dimensiona sem redistribuir.
        var flex = Of(211, "FLEXAO");
        Assert.Equal(Math.Abs(My(f, 211, 0)), flex["Md"], 1e-6);
        var nb = flex["Nd"];
        Assert.Equal(f.ForcesAt(211, "ELU", 0)!.N, nb, 6);
        Assert.Equal((BeamSteel(flex["Md"] - nb * (flex["d"] - 0.25), 0.20, flex["d"]) + nb / Fyd) * 1e4, flex["As"], 6);
        Assert.InRange(flex["x/d"], 0, 0.45);
        Assert.Equal(0.75, MomentRedistribution.SmallestDelta(new ConcreteDesignParameters(30), flex["x/d"]), 9);

        // Pilares: λ = 34,6 < 35 ≤ λ1 (15.8.2), sem 2ª ordem local; Md,tot = MA no plano do pórtico e M1d,mín =
        // Nd·(0,015 + 0,03·h) fora dele (11.3.3.4.3).
        foreach (var (id, nd) in new[] { (301, 140.0), (311, 70.0) })
        {
            var c = Of(id, "FLEXO_COMPRESSAO");
            Assert.Equal(nd, c["Nd"], 6);
            Assert.True(c["λy"] < 35);
            Assert.Equal(Math.Max(Math.Abs(My(f, id, 0)), Math.Abs(My(f, id, 3))), c["Md,tot,y"], 6);
            Assert.Equal(nd * (0.015 + 0.03 * 0.30), c["Md,tot,z"], 6);
        }

        // Sapata 120 × 120 × 40 (C25) com momento: Mbase = M + V·h; σmáx = (N + W)/A + 6·Mbase/a³ (serviço);
        // Nd,eq = σmáx,d·A − 0,9·W para a punção e o tirante (22.6).
        var soil = new Sym2(FoundationChecks.Run(model, set)[0].Result.Checks.Single(c => c.Id == "SOLO"));
        var strut = new Sym2(FoundationChecks.Run(model, set)[0].Result.Checks.Single(c => c.Id == "BIELA_PILAR"));
        var mServ = (Math.Abs(My(f, 301, 0)) + Math.Abs(f.ForcesAt(301, "ELU", 0)!.Vz) * 0.40) / 1.4;
        Assert.Equal(100, soil["N"], 6);
        Assert.Equal(1.44 * 0.40 * 25, soil["W"], 9);
        Assert.Equal(mServ, Math.Abs(soil["Ma,base"]), 6);
        Assert.Equal((100 + 14.4) / 1.44 + 6 * mServ / Math.Pow(1.2, 3), soil["σmáx"], 6);
        var ndEq = ((140 + 0.9 * 14.4) / 1.44 + 6 * 1.4 * mServ / Math.Pow(1.2, 3)) * 1.44 - 0.9 * 14.4;
        Assert.Equal(ndEq, strut["Nd,eq"], 6);
        // Com a mínima de laje em duas direções (19.3.3.2, Tabela 19.1): 0,67·0,150 %·0,40 m·1,20 m = 4,82 cm².
        Assert.Equal(Math.Max(ndEq * 0.9 / (8 * 0.34) / Fyd, 0.67 * 0.0015 * 0.40 * 1.2) * 1e4, strut["As,a"], 6);
    }

    [Fact]
    public void Gamma_z_matches_the_sway_of_the_frame_by_hand()
    {
        var (model, set) = Run(wind: true);
        var e = model.Members.First().Material.ElasticModulus;
        var input = StoreyBuilder.Build(model, set.States.Single(s => s.Name == "ELU").State!, 0)!;

        // Sem laje rígida, cada pórtico conta o seu: 140 kN e 1,4·10 = 14 kN por pavimento.
        Assert.All(input.Storeys, s => Assert.Equal(140, s.VerticalLoad, 6));
        Assert.All(input.Storeys, s => Assert.Equal(14, s.HorizontalForce, 6));

        // Método dos deslocamentos com deslocabilidade (incógnitas θ1, θ2, ψ1 = Δ1/h, ψ2 = Δ2/h; vigas com giros iguais
        // nas duas pontas valem 6EI/L = 3kv): equilíbrio dos dois nós e dos cortantes dos dois andares.
        double kv = 2 * e * (0.20 * Math.Pow(0.50, 3) / 12) / 5, kp = 2 * e * (Math.Pow(0.30, 4) / 12) / 3, h = 3;
        var x = Solve(new[,]
        {
            { 3 * kv + 4 * kp, kp, -3 * kp, -3 * kp },
            { kp, 3 * kv + 2 * kp, 0, -3 * kp },
            { -3 * kp, 0, 6 * kp, 0 },
            { -3 * kp, -3 * kp, 0, 6 * kp },
        }, [0, 0, 28 * h / 2, 14 * h / 2]);
        double u1 = x[2] * h, u2 = u1 + x[3] * h;                                   // 2,356 e 4,109 mm
        // A deformação axial dos pilares (desprezada à mão) soma 0,5 % e 0,9 %.
        Assert.Equal(u1, input.Storeys[0].Displacement, 0.015 * u1);
        Assert.Equal(u2, input.Storeys[1].Displacement, 0.015 * u2);

        // γz = 1/(1 − ΔMtot,d/M1,tot,d) com ΔM = ΣP·u e M1 = ΣH·z (15.5.3): 1,0072 à mão.
        var gz = 1 / (1 - (140 * u1 + 140 * u2) / (14 * 3 + 14 * 6));
        Assert.Equal(gz - 1, GlobalStability.GammaZ(input.Storeys).GammaZ - 1, 0.02 * (gz - 1));
    }

    private sealed class Sym2(MemberCheck c)
    {
        public double this[string name] => c.Trail.Symbols.Single(s => s.Name == name).Value;
    }
}
