using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Validação com contas fechadas (docs/validacao.md): um modelo com uma laje, uma viga, um pilar e uma sapata, cada um
/// com vínculos que deixam a conta à mão possível, calculado do modelo ao detalhamento e conferido número a número com
/// as expressões da ABNT NBR 6118:2023 (itens citados em cada passo). Laje contra Timoshenko e Woinowsky-Krieger, Theory
/// of Plates and Shells, 2. ed., McGraw-Hill, 1959, Tabela 8 (placa quadrada apoiada, 0,0368·(1 + ν)·q·a² no centro).
/// O η do pilar foi conferido por uma integração de fibras independente (0,379), fora do repositório.
/// </summary>
public sealed class HandCheckedBuildingTests
{
    private const double Fcd = 30_000 / 1.4, Fyd = 500_000 / 1.15, Sigma = 0.85 * Fcd;

    // Viga retangular com bloco retangular (17.2.2, λ = 0,8, αc = 0,85): As para Md.
    private static double BeamSteel(double md, double b, double d)
    {
        var y = d * (1 - Math.Sqrt(1 - 2 * md / (Sigma * b * d * d)));
        return Sigma * b * y / Fyd;
    }

    private static (StructuralModel Model, ResultSet Set) Run()
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        // Laje L1 4 × 4 m, h = 12 cm, apoiada nas quatro bordas (nós da malha de 0,5 m).
        var id = 1;
        for (var x = 0.0; x <= 4 + 1e-9; x += 0.5)
            for (var y = 0.0; y <= 4 + 1e-9; y += 0.5)
                if (x == 0 || y == 0 || x == 4 || y == 4)
                    m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [x == 0 && y == 0, (x == 0 && y == 0) || (x == 4 && y == 0), true, false, false, false]));
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 0), new Vector3(4, 0, 0), new Vector3(4, 4, 0), new Vector3(0, 4, 0)], 0.12, c30, 0.5)
            { Name = "L1", LocalAxisX = new Vector3(1, 0, 0) });
        // Viga V1 20 × 50, biapoiada, 5 m.
        var a = m.AddNode(201, 10, 0, 3);
        var b = m.AddNode(202, 15, 0, 3);
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, true, false, false]));
        var beam = new Member(201, a, b, new RectangleSection(0.20, 0.50).ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Beam } };
        m.AddMember(beam);
        // Pilar P1 30 × 30, 3 m, engastado na base e travado no topo, sobre a sapata S1 160 × 160 × 45 (C25).
        var p0 = m.AddNode(301, 20, 0, 0);
        var p1 = m.AddNode(302, 20, 0, 3);
        m.AddSupport(Support.Fixed(p0));
        m.AddSupport(new Support(p1, [true, true, false, false, false, false]));
        m.AddMember(new Member(301, p0, p1, new RectangleSection(0.30, 0.30).ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(301, 0.30, 0.30)], 1.6, 1.6, 0.45, 0.05, 25_000) { SoilPressure = 300 }];

        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -5));
        q.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -20));
        q.Add(new NodalLoad(p1, Fz: -500));
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [(q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("SERV", [(q, 1.0)]) { Kind = CombinationKind.ServiceRare });
        var document = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        return (ModelBridge.ToModel(document), set);
    }

    private static double Sym(MemberCheck c, string name) => c.Trail.Symbols.Single(s => s.Name == name).Value;

    [Fact]
    public void Slab_beam_column_and_footing_match_the_hand_calculation()
    {
        var (model, set) = Run();
        var checks = new ConcreteMemberDesigner().Check(model, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken);

        // Laje: q = 1,4·5 = 7 kN/m²; centro da placa apoiada com ν = 0,2: 0,0368·1,2·7·16 = 4,946 kN·m/m (o centro do
        // elemento fica a 0,125 m do centro). d = 12 − 2,5 − 0,5 = 9 cm; As pelo bloco retangular = 1,2785 cm²/m.
        var slab = Assert.Single(SlabChecks.Flexure(model, set));
        Assert.Equal(0.0368 * 1.2 * 7 * 16, slab.MdBottomX, 0.02 * 4.946);
        Assert.Equal(0.09, slab.D, 9);
        Assert.Equal(BeamSteel(slab.MdBottomX, 1, 0.09), slab.AsBottomX, 9);
        Assert.Equal(1.2785, slab.AsBottomX * 1e4, 0.0005);

        // Viga: Md = 28·5²/8 = 87,5 kN·m; d = 45,5 cm; x/d = 0,155 (domínio 2/3); As = 4,715 cm² (17.2.2).
        var flex = checks.Single(c => c.MemberId == 201).Checks.Single(c => c.Id == "FLEXAO");
        Assert.Equal(87.5, Sym(flex, "Md"), 6);
        var d = Sym(flex, "d");
        Assert.Equal(0.455, d, 9);
        Assert.Equal(BeamSteel(87.5, 0.20, d) * 1e4, Sym(flex, "As"), 6);
        Assert.Equal(4.715, Sym(flex, "As"), 0.0005);
        // Cortante (17.4.2.2, modelo I): VSd = 28·5/2 = 70 kN; VRd2 = 0,27·(1 − 30/250)·fcd·bw·d = 463,3 kN;
        // Vc = 0,6·fctd·bw·d = 79,07 kN > VSd → estribo mínimo ρw = 0,2·fct,m/fywk: 2,317 cm²/m (17.4.1.1.1).
        var shear = checks.Single(c => c.MemberId == 201).Checks.Single(c => c.Id == "CORTANTE");
        var fctm = 300 * Math.Pow(30, 2.0 / 3);
        Assert.Equal(70, Sym(shear, "VSd"), 6);
        Assert.Equal(0.27 * 0.88 * Fcd * 0.20 * d, Sym(shear, "VRd2"), 6);
        Assert.Equal(0.6 * 0.7 * fctm / 1.4 * 0.20 * d, Sym(shear, "Vc"), 6);
        Assert.Equal(0.2 * fctm / 500_000 * 0.20 * 1e4, Sym(shear, "Asw/s"), 6);

        // Pilar: Nd = 700 kN; λ = 3·√12/0,30 = 34,6 < λ1 = 35 (sem 2ª ordem, 15.8.2); M1d,mín = 700·(0,015 + 0,03·0,30)
        // = 16,8 kN·m (11.3.3.4.3); As = As,mín = máx(0,15·Nd/fyd; 0,4 % Ac) = 3,60 cm² (17.3.5.3.1).
        var column = checks.Single(c => c.MemberId == 301).Checks.Single(c => c.Id == "FLEXO_COMPRESSAO");
        Assert.Equal(700, Sym(column, "Nd"), 6);
        Assert.Equal(3 * Math.Sqrt(12) / 0.30, Sym(column, "λy"), 9);
        Assert.Equal(16.8, Sym(column, "Md,tot,y"), 9);
        Assert.Equal(16.8, Sym(column, "Md,tot,z"), 9);
        Assert.Equal(Math.Max(0.15 * 700 / Fyd, 0.004 * 0.09) * 1e4, Sym(column, "As"), 9);
        // Envoltória mínima de 15.3.2 (Figura 15.2): governa a flexão composta normal com 16,8 kN·m numa direção. O η usa as
        // barras adotadas para os 3,60 cm², 4 φ 12,5 = 4,91 cm² (18.4.2.1 e 18.4.2.2): 0,379, o de 700/(0,85·fcd·Ac + As·420 MPa), com o aço a εc2 = 2 ‰.
        Assert.Equal(4.909, Sym(column, "As,adot"), 0.001);
        Assert.InRange(Sym(column, "η"), 0.379 * 0.98, 0.379 * 1.02);

        // Sapata (C25): W = 1,6²·0,45·25 = 28,8 kN; σ = (500 + 28,8)/2,56 = 206,6 kPa ≤ 300 (serviço). ELU: d = 39 cm,
        // τSd = 700·(1 − 0,09/2,56)/(4·0,30·0,39) = 1443 kPa contra τRd2 = 0,27·(1 − 25/250)·25/1,4 = 4339 kPa
        // (22.6.2.2 e 19.5.3.1); tirante T = Nd·(a − ap)/(8·d) = 291,7 kN → As = 6,71 cm² em cada direção (22.6.3).
        var footing = Assert.Single(FoundationChecks.Run(model, set)).Result;
        Assert.Equal(CheckStatus.Ok, footing.Status);
        var soil = footing.Checks.Single(c => c.Id == "SOLO");
        Assert.Equal(28.8, Sym(soil, "W"), 9);
        Assert.Equal((500 + 28.8) / 2.56, Sym(soil, "σmáx"), 6);
        var strut = footing.Checks.Single(c => c.Id == "BIELA_PILAR");
        Assert.Equal(700 * (1 - 0.09 / 2.56) / (4 * 0.30 * 0.39), Sym(strut, "τSd"), 6);
        Assert.Equal(0.27 * 0.9 * 25_000 / 1.4, Sym(strut, "τRd2"), 6);
        // Tirante 6,71 cm² abaixo da mínima de laje em duas direções (19.3.3.2, Tabela 19.1, ρmín = 0,150 % no C25):
        // 0,67·0,0015·0,45 m·1,60 m = 7,24 cm², que governa.
        Assert.Equal(Math.Max(700 * 1.3 / (8 * 0.39) / Fyd, 0.67 * 0.0015 * 0.45 * 1.6) * 1e4, Sym(strut, "As,a"), 6);
    }
}
